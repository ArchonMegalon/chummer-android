using System.Globalization;
using System.Reflection;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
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
        await RunCareerAugmentationWaitFeedbackAsync(contentRoot);
        await RunCareerAugmentationEditingSummaryAsync(contentRoot);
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
                await QualifyInterruptedAugmentationPurchasesAsync(ui, sources, empty);
                await QualifyPurchasedBiowareReopenAsync(sources);
                await QualifyPurchasedBiowareGradeUpgradeAsync(sources);
                int shellLists = 0;
                await using (var runtime = new NativeRewardRuntime(sources, linkedOwners: owners,
                    retainedStateDirectory: state, retainedRuleSources: true, careerAugmentationPurchases: true,
                    beforeShellWorkspaceList: () => Interlocked.Increment(ref shellLists)))
                {
                    var authority = runtime.Services.GetRequiredService<ICharacterAugmentationPurchaseAuthority>();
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
                    int shellListsBeforeConfirmation = Volatile.Read(ref shellLists);
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked()));
                    await WaitAdapsinPageAsync(ui, page);
                    var saved = new FileWorkspaceStore(state).Get(workspace).Value!;
                    Require(saved.ContentRevision == before.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision,
                        "Normal confirmation did not produce exactly one saved revision.");
                    Require(Volatile.Read(ref shellLists) == shellListsBeforeConfirmation + 1,
                        "Saved Career implant purchase must synchronize the workspace roster exactly once.");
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
                    Require(AdapsinMetric(page, "Available nuyen") == 60400m
                        && !IssuedElements(page).OfType<Label>().Any(l => l.Text == "Essence after" || Guid.TryParse(l.Text, out _)),
                        "The saved balance must be visible without showing internal IDs or quoted Essence.");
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
                    Require(AdapsinMetric(page, "Available nuyen") == 60400m
                        && !IssuedElements(page).OfType<Label>().Any(l => l.Text == "Essence after"),
                        "Cold receipt lost the saved balance or inferred an unavailable Essence total.");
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

    // Use real controls and Core quotes, varying the preparation independently to check the source of each metric.
    internal static async Task RunCareerAugmentationEditingSummaryAsync(string contentRoot)
    {
        var priorApplication = Application.Current;
        var priorCulture = CultureInfo.CurrentUICulture;
        try
        {
            using var ui = new IssuedPageUiContext();
            await ui.RunAsync(async () =>
            {
                await using var runtime = new NativeRewardRuntime(contentRoot,
                    retainedRuleSources: true, careerAugmentationPurchases: true);
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                var authority = runtime.Services.GetRequiredService<ICharacterAugmentationPurchaseAuthority>();
                const string xml = """
                    <character><name>Owned implant shop summary fixture</name><gameedition>SR5</gameedition>
                    <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype><buildmethod>Priority</buildmethod>
                    <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion><created>True</created>
                    <excon>False</excon><karma>30</karma><nuyen>1000000000</nuyen><magenabled>False</magenabled>
                    <resenabled>False</resenabled><depenabled>False</depenabled>
                    <attributes><attribute><name>ESS</name><metatypemax>6</metatypemax></attribute></attributes>
                    <customdatadirectorynames/><improvements/><cyberwares/><contacts/><expenses/></character>
                    """;
                await runtime.LoadRunnerAsync(xml);
                var service = runtime.Services.GetRequiredService<Sr5CareerAugmentationPurchaseService>();
                var admission = runtime.Services.GetRequiredService<CareerCommerceOwnerAdmission>();
                foreach (var kind in new[] { CharacterAugmentationKind.Bioware, CharacterAugmentationKind.Cyberware })
                {
                    var preparation = authority.PrepareAugmentation(xml, 1, kind);
                    Require(preparation.Exact, string.Join("; ", preparation.Blockers));
                    Require(admission.TryEnter(runtime.Coordinator.State.DisplayOwnerContext!.Value, runtime.Id, out var lease),
                        "Initial implant choice fixture owner lease refused.");
                    using (lease)
                    {
                        var captured = service.CaptureLoad(runtime.Id, kind);
                        var available = service.PrepareLoad(captured)!;
                        var firstTwo = available.Entries.Where(row => row.Kind == kind && row.Grades.Count > 0
                                && row.MinimumRating <= row.MaximumRating)
                            .OrderBy(row => row.Name, StringComparer.Create(CultureInfo.CurrentCulture, ignoreCase: true))
                            .ThenBy(row => row.SourceId).Take(2).ToArray();
                        Require(firstTwo.Length == 2 && firstTwo[0].SourceId != firstTwo[1].SourceId,
                            "Initial implant choice fixture needs two distinct eligible sources.");
                        // Reverse real Core choices so catalog order cannot accidentally satisfy the regression.
                        var draft = service.CompleteLoad(captured, available with { Entries = [firstTwo[1], firstTwo[0]] });
                        Require(draft.Selection == Sr5CareerAugmentationSelection.ForSource(firstTwo[0]),
                            $"New {kind} should open at the first displayed choice, regardless of raw catalog order.");
                        var chosen = Sr5CareerAugmentationSelection.ForSource(firstTwo[1]) with
                            { GradeId = firstTwo[1].Grades.Last().Id };
                        Require(service.Select(draft, chosen).Selection == chosen,
                            $"Choosing another {kind} source and grade must preserve the player's selection.");
                    }
                    var unrestricted = preparation.Entries.First(row => string.IsNullOrWhiteSpace(row.ForcedGrade)
                        && row.Grades.Count(g => g.Name == "Standard") == 1 && row.Grades.Any(g => g.Name == "Alphaware"));
                    var standard = unrestricted.Grades.Single(g => g.Name == "Standard");
                    var alpha = unrestricted.Grades.First(g => g.Name == "Alphaware");
                    var ordered = unrestricted with { Grades = [alpha, standard] };
                    var initial = Sr5CareerAugmentationSelection.ForSource(ordered);
                    Require(initial.GradeId == standard.Id && ordered.Grades.First() == alpha
                        && Sr5CareerAugmentationSelection.IsAdmitted(preparation, initial with { GradeId = alpha.Id }),
                        $"New {kind} should prefer Standard without reordering or preventing another grade.");
                    Require(Sr5CareerAugmentationSelection.ForSource(ordered with { ForcedGrade = alpha.Name }).GradeId == alpha.Id
                        && Sr5CareerAugmentationSelection.ForSource(ordered with { BannedGrades = ["Standard"] }).GradeId == alpha.Id
                        && Sr5CareerAugmentationSelection.ForSource(ordered with { Grades = [alpha] }).GradeId == alpha.Id
                        && Sr5CareerAugmentationSelection.ForSource(ordered with { Grades = [alpha, standard, standard] }).GradeId == alpha.Id,
                        $"New {kind} should retain the first Core choice when Standard is restricted, absent or ambiguous.");
                    var quote = preparation.Entries.Where(row => row.Kind == kind && row.Grades.Count > 0
                            && row.MinimumRating <= row.MaximumRating)
                        .Select(row => authority.QuoteAugmentation(preparation, Sr5CareerAugmentationSelection.ForSource(row)))
                        .First(row => row.Allowed && row.ChargedCost > 0m && row.InstalledEssence > 0m);
                    var poor = authority.PrepareAugmentation(xml.Replace("<nuyen>1000000000</nuyen>", "<nuyen>0</nuyen>", StringComparison.Ordinal), 1, kind);
                    var refused = authority.QuoteAugmentation(poor, quote.Selection);
                    Require(poor.Exact && !refused.Allowed, "Summary fixture needs a blocked Core quote.");
                    var unknown = preparation with { Exact = false };
                    var command = new CharacterAugmentationPurchaseCommand(new("local", "owned-shop-summary", Guid.NewGuid()),
                        1, preparation.CharacterDigest, preparation.CatalogDigest, quote.QuoteDigest, preparation.SettingsProfileId,
                        quote.Selection, [Guid.NewGuid()], Guid.NewGuid(), new DateTimeOffset(2081, 5, 6, 7, 8, 9, TimeSpan.Zero));
                    var applied = authority.MaterializeAugmentation(xml, 1, command);
                    Require(applied.Applied && applied.Receipt is not null, "Summary fixture needs a Core receipt.");
                    foreach (string culture in new[] { "en-GB", "de-DE", "es-MX" })
                    {
                        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                        IReadOnlyList<CharacterAugmentationPurchaseExclusion> exclusions =
                        [
                            new(Guid.NewGuid(), "First option", "Requires another implant"),
                            new(Guid.NewGuid(), "Second option", "No compatible grade")
                        ];
                        // Deliberately differs from both quote values: the summary must read preparation, not infer Essence.
                        const decimal currentEssence = 4.875m;
                        Require(quote.PreviousEssence != currentEssence && quote.NewEssence != currentEssence,
                            "Controlled summary value must distinguish the preparation from the quote.");
                        var exact = preparation with { CurrentEssence = currentEssence, Exclusions = exclusions };
                        var snapshot = new Sr5CareerAugmentationPurchaseSnapshot(default, 1, 1,
                            poor with { CurrentEssence = currentEssence, Exclusions = exclusions }, quote.Selection,
                            refused, null, null, null, Sr5CareerAugmentationPurchaseStatus.Editing, string.Empty, []);
                        var page = new Sr5CareerAugmentationPurchasePage(runtime.Coordinator, kind);
                        var window = new Window(new NavigationPage(page));
                        var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
                        string prefix = kind == CharacterAugmentationKind.Bioware ? "bioware-purchase-" : "cyberware-purchase-";
                        var execute = typeof(Sr5CareerAugmentationPurchasePage).GetMethod("ExecuteAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                        int actions = 0;
                        Task Show(Sr5CareerAugmentationPurchaseSnapshot value)
                        {
                            Func<CancellationToken, Func<bool>, Task<Sr5CareerAugmentationPurchaseSnapshot>> action = (_, _) =>
                            { ++actions; return Task.FromResult(value); };
                            return (Task)execute.Invoke(page, [action])!;
                        }
                        T Control<T>(string suffix) where T : Element
                            => IssuedElements(page).OfType<T>().Single(x => x.AutomationId == prefix + suffix);
                        void Essence(decimal? expected)
                        {
                            string label = Sr5CareerFlowStrings.Text("Essence before");
                            Require(IssuedElements(page).OfType<Label>().Count(l => l.Text == label) == (expected.HasValue ? 1 : 0),
                                "Current Essence was missing, duplicated, or shown without authority.");
                            if (expected.HasValue) Require(AdapsinMetric(page, label) == expected.Value, "Summary did not use exact preparation Essence.");
                        }
                        void DisclosureCycle()
                        {
                            var toggle = Control<Button>("exclusions-toggle");
                            var details = Control<VerticalStackLayout>("exclusions");
                            string heading = Sr5CareerFlowStrings.Text("Unavailable options") + " (" + exclusions.Count.ToString(CultureInfo.InvariantCulture) + ")";
                            Require(toggle.Text == "▸ " + heading && !details.IsVisible && details.Children.Count == 0,
                                "Unavailable options must start collapsed with a localized count and no built rows.");
                            var controls = body.Children.ToArray();
                            int previousActions = actions;
                            ((IButtonController)toggle).SendClicked();
                            Require(toggle.Text == "▾ " + heading && details.IsVisible
                                && details.Children.OfType<Label>().Select(l => l.Text).SequenceEqual(
                                    exclusions.Select(row => $"{row.Name}: {row.Reason}")),
                                "Expanding unavailable options lost an exclusion or did not build rows on demand.");
                            var cachedRows = details.Children.ToArray();
                            ((IButtonController)toggle).SendClicked();
                            Require(toggle.Text == "▸ " + heading && !details.IsVisible, "Unavailable options did not visibly collapse.");
                            ((IButtonController)toggle).SendClicked();
                            ((IButtonController)toggle).SendClicked();
                            Require(actions == previousActions && body.Children.SequenceEqual(controls)
                                && details.Children.SequenceEqual(cachedRows),
                                "Disclosure toggles reran a quote, replaced editing controls, or rebuilt cached rows.");
                        }
                        try
                        {
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                            await WaitAdapsinPageAsync(ui, page);
                            var source = preparation.Entries.Single(row => row.SourceId == quote.Selection.SourceId);
                            // Presentation-only fixtures keep distinct source identities even when names differ only by case.
                            var pickerEntries = new[]
                            {
                                source with { SourceId = new Guid("00000000-0000-0000-0000-000000000001"), Name = "Cat's Eyes", SourceBook = "Fixture A" },
                                source with { SourceId = new Guid("00000000-0000-0000-0000-000000000002"), Name = "cat's eyes", SourceBook = "Fixture B" },
                                source with { SourceId = new Guid("00000000-0000-0000-0000-000000000003"), Name = "alpha" },
                                source with { SourceId = new Guid("00000000-0000-0000-0000-000000000004"), Name = "Zulu" },
                                source with { SourceId = new Guid("00000000-0000-0000-0000-000000000005"), Name = "Äther" },
                                source with { SourceId = new Guid("00000000-0000-0000-0000-000000000006"), Name = "Ineligible", Grades = [] }
                            };
                            var pickerSelection = quote.Selection with { SourceId = pickerEntries[1].SourceId, GradeId = source.Grades.Last().Id };
                            var pickerSnapshot = snapshot with { Selection = pickerSelection, Quote = null };
                            string firstName = $"Cat's Eyes (Fixture A {source.Page} · {source.Category})";
                            string selectedName = $"cat's eyes (Fixture B {source.Page} · {source.Category})";
                            var priorSortingCulture = CultureInfo.CurrentCulture;
                            try
                            {
                                foreach (string sortingCulture in new[] { "en-GB", "sv-SE" })
                                {
                                    // CurrentUICulture stays independent: sorting follows the user's CurrentCulture.
                                    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(sortingCulture);
                                    string[] expected = sortingCulture == "sv-SE"
                                        ? ["alpha", firstName, selectedName, "Zulu", "Äther"]
                                        : ["alpha", "Äther", firstName, selectedName, "Zulu"];
                                    foreach (var rows in new[] { pickerEntries.Reverse().ToArray(), pickerEntries })
                                    {
                                        await Show(pickerSnapshot with { Preparation = exact with { Entries = rows } });
                                        var picker = Control<Picker>("source");
                                        Require(picker.ItemsSource.Cast<string>().SequenceEqual(expected),
                                            "Implant names must use culture-aware case-insensitive order, source ID ties, and duplicate-only labels.");
                                        Require(picker.SelectedIndex == Array.IndexOf(expected, selectedName)
                                            && IssuedElements(page).OfType<Label>().Any(l => l.Text == $"{source.Category} · Fixture B {source.Page}"),
                                            "Sorting or rerendering selected a different source with the same visible name.");
                                        var grade = Control<Picker>("grade");
                                        Require((string)grade.ItemsSource[grade.SelectedIndex] == source.Grades.Single(g => g.Id == pickerSelection.GradeId).Name,
                                            "Sorting implant names changed the selected grade.");
                                    }
                                }
                            }
                            finally { CultureInfo.CurrentCulture = priorSortingCulture; }
                            // Presentation fixtures cover fixed nonzero ratings even if the current
                            // Core catalog only exposes fixed zero and adjustable ranges.
                            foreach (var (minimum, maximum, selectedRating) in new[] { (0, 0, 0), (3, 3, 3), (0, 6, 0), (1, 6, 4) })
                            {
                                var ratingSelection = quote.Selection with { Rating = selectedRating };
                                var ratingSnapshot = snapshot with
                                {
                                    Preparation = exact with { Entries = [source with { MinimumRating = minimum, MaximumRating = maximum }] },
                                    Selection = ratingSelection,
                                    Quote = quote with { Selection = ratingSelection },
                                    Command = command with { Selection = ratingSelection }
                                };
                                foreach (var status in new[] { Sr5CareerAugmentationPurchaseStatus.Editing,
                                    Sr5CareerAugmentationPurchaseStatus.Editing, Sr5CareerAugmentationPurchaseStatus.Reviewed })
                                {
                                    await Show(ratingSnapshot with { Status = status });
                                    Require(!IssuedElements(page).OfType<Label>().Any(l => l.Text == page.Title
                                            || l.Text == Sr5CareerFlowStrings.Text("SR5 Career")),
                                        "Implant purchase repeated the native title or internal Career eyebrow.");
                                    var ratingEntries = IssuedElements(page).OfType<Entry>()
                                        .Where(e => e.AutomationId == prefix + "rating").ToArray();
                                    bool adjustable = minimum != maximum && status == Sr5CareerAugmentationPurchaseStatus.Editing;
                                    Require(ratingEntries.Length == (adjustable ? 1 : 0),
                                        "Fixed or reviewed implant ratings must not render an editable field.");
                                    if (adjustable)
                                        Require(ratingEntries[0].IsEnabled && ratingEntries[0].Text == selectedRating.ToString(CultureInfo.InvariantCulture),
                                            "An adjustable implant rating lost its selected value or editing control.");
                                    var ratingLabels = IssuedElements(page).OfType<Label>()
                                        .Where(l => l.Text == Sr5CareerFlowStrings.Text("Rating")).ToArray();
                                    int metrics = minimum == maximum && selectedRating == 0 ? 0
                                        : minimum == maximum && status == Sr5CareerAugmentationPurchaseStatus.Editing ? 2 : 1;
                                    Require(ratingLabels.Length == metrics && ratingLabels.All(label =>
                                            ((Layout)label.Parent).Children.OfType<Label>().Any(value => !ReferenceEquals(value, label)
                                                && value.Text == selectedRating.ToString(CultureInfo.InvariantCulture))),
                                        "Fixed zero must stay implicit; nonzero selection and quote metrics must retain the exact rating.");
                                    Require(Control<Button>(status == Sr5CareerAugmentationPurchaseStatus.Editing ? "review" : "confirm").IsEnabled,
                                        "Simplifying rating presentation disabled an admitted review or confirmation path.");
                                }
                                if (minimum != maximum)
                                {
                                    await Show(ratingSnapshot);
                                    Control<Entry>("rating").Text = "5";
                                    Require(!Control<Button>("review").IsEnabled,
                                        "An adjustable rating edit retained a review action for the obsolete quote.");
                                }
                            }
                            await Show(snapshot);
                            Essence(currentEssence);
                            var nuyen = IssuedElements(page).OfType<Label>().Single(l => l.Text == Sr5CareerFlowStrings.Text("Available nuyen"));
                            var essence = IssuedElements(page).OfType<Label>().Single(l => l.Text == Sr5CareerFlowStrings.Text("Essence before"));
                            Require(body.Children.IndexOf((Grid)essence.Parent) == body.Children.IndexOf((Grid)nuyen.Parent) + 1
                                && !Control<Button>("review").IsEnabled,
                                "Blocked quote hid the adjacent Essence metric or eagerly read exclusions.");
                            DisclosureCycle();
                            var staleToggle = Control<Button>("exclusions-toggle");
                            var staleDetails = Control<VerticalStackLayout>("exclusions");
                            snapshot = snapshot with { Preparation = exact, Quote = quote };
                            await Show(snapshot);
                            Essence(currentEssence);
                            Require(Control<Button>("review").IsEnabled, "Allowed quote changed summary authority or eagerly built exclusions.");
                            ((IButtonController)staleToggle).SendClicked();
                            Require(!staleDetails.IsVisible && Control<Button>("exclusions-toggle").Text.StartsWith("▸ ", StringComparison.Ordinal),
                                "A stale disclosure callback changed old or current controls.");
                            DisclosureCycle();
                            var detachedToggle = Control<Button>("exclusions-toggle");
                            var detachedDetails = Control<VerticalStackLayout>("exclusions");
                            var pageType = typeof(Sr5CareerAugmentationPurchasePage);
                            pageType.GetMethod("Render", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page,
                                [snapshot, pageType.GetField("_generation", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page),
                                    typeof(NativePageBase).GetMethod("CaptureAppearanceGeneration", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null)]);
                            ((IButtonController)detachedToggle).SendClicked();
                            Require(!detachedDetails.IsVisible, "A same-generation render left a detached disclosure active.");
                            Essence(currentEssence);
                            DisclosureCycle();
                            Control<Entry>("quantity").Text = "2";
                            Essence(currentEssence);
                            Require(!Control<Button>("review").IsEnabled
                                && !IssuedElements(page).OfType<Label>().Any(l => l.Text == Sr5CareerFlowStrings.Text("Essence after")),
                                "Editing options cleared current Essence or kept the obsolete quote.");
                            var withoutTotal = exact with { CurrentEssence = null };
                            await Show(snapshot with { Preparation = withoutTotal, Quote = refused });
                            Essence(null);
                            await Show(snapshot with { Preparation = withoutTotal, Quote = quote with { PreviousEssence = null, NewEssence = null } });
                            Require(AdapsinMetricText(page, Sr5CareerFlowStrings.Text("Essence before")) == Sr5CareerFlowStrings.Text("Unavailable"),
                                "A missing total must remain unavailable on the quote.");
                            await Show(snapshot with { Preparation = exact with { CurrentEssence = 0m }, Quote = refused });
                            Essence(0m);
                            const string blocker = "Owned summary fixture blocker.";
                            await Show(snapshot with { Preparation = unknown with { CurrentEssence = currentEssence, Exclusions = exclusions }, Blockers = [blocker] });
                            Essence(null);
                            Require(IssuedElements(page).OfType<Label>().Any(l => l.Text == blocker), "Complete blocker lost its useful reason.");
                            DisclosureCycle();
                            await Show(snapshot with { Preparation = exact with { Entries = [] }, Selection = null, Quote = null });
                            Essence(currentEssence);
                            Require(!IssuedElements(page).Any(e => e.AutomationId == prefix + "source"), "No-entry fixture unexpectedly rendered a picker.");
                            DisclosureCycle();
                            await Show(snapshot with { Preparation = exact with { Exclusions = [] } });
                            Require(!IssuedElements(page).Any(e => e.AutomationId == prefix + "exclusions-toggle"), "Empty exclusions rendered a disclosure.");
                            await Show(snapshot with { Status = Sr5CareerAugmentationPurchaseStatus.Reviewed, Command = command });
                            if (quote.PreviousEssence is null)
                                Require(AdapsinMetricText(page, Sr5CareerFlowStrings.Text("Essence before")) == Sr5CareerFlowStrings.Text("Unavailable"),
                                    "Review invented a total for ordinary cyberware.");
                            else
                                Essence(quote.PreviousEssence);
                            foreach (var status in new[] { Sr5CareerAugmentationPurchaseStatus.Pending,
                                Sr5CareerAugmentationPurchaseStatus.NotApplied, Sr5CareerAugmentationPurchaseStatus.Applied })
                            {
                                // Keep the old preparation/quote and even a candidate receipt on uncertain
                                // outcomes: only the verified result may display saved receipt details.
                                await Show(snapshot with { Status = status, Command = command,
                                    Pending = new Sr5CareerAugmentationPending(command, true), Receipt = applied.Receipt });
                                Essence(null);
                                Require(!IssuedElements(page).OfType<Label>().Any(l => l.Text == Sr5CareerFlowStrings.Text("Essence after")
                                    || l.Text == Sr5CareerFlowStrings.Text("Available nuyen") || Guid.TryParse(l.Text, out _)),
                                    "An old quote or an internal identifier leaked into the result.");
                                if (status == Sr5CareerAugmentationPurchaseStatus.Applied)
                                    Require(AdapsinMetric(page, Sr5CareerFlowStrings.Text("Nuyen change")) == applied.Receipt!.NuyenDelta
                                        && AdapsinMetric(page, Sr5CareerFlowStrings.Text("Saved revision")) == applied.Receipt!.NewContentRevision
                                        && AdapsinMetric(page, Sr5CareerFlowStrings.Text("Purchased instances")) == applied.Receipt!.InstanceIds.Count,
                                        "Receipt lost the saved purchase details.");
                                else
                                    Require(!IssuedElements(page).OfType<Label>().Any(l => l.Text == Sr5CareerFlowStrings.Text("Nuyen change")),
                                        "Unverified purchase displayed a receipt.");
                                Require(Control<Button>(status == Sr5CareerAugmentationPurchaseStatus.Pending ? "recover" : "acknowledge").IsEnabled,
                                    "Receipt details changed recovery or acknowledgement controls.");
                            }
                            await Show(snapshot);
                            var departedToggle = Control<Button>("exclusions-toggle");
                            var departedDetails = Control<VerticalStackLayout>("exclusions");
                            IssuedPageLifecycle(page, "OnDisappearing");
                            ((IButtonController)departedToggle).SendClicked();
                            Require(!departedDetails.IsVisible && departedDetails.Children.Count == 0, "Departed disclosure callback built exclusions.");
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                            await WaitAdapsinPageAsync(ui, page);
                            await Show(snapshot);
                            ((IButtonController)departedToggle).SendClicked();
                            Essence(currentEssence);
                            DisclosureCycle();
                        }
                        finally { IssuedPageLifecycle(page, "OnDisappearing"); window.Page = null; }
                    }
                }
            });
            Console.WriteLine("PASS augmentation editing summary: fixed/adjustable ratings, exact/unknown/zero Essence, blocked/allowed/review/receipt states, lazy complete exclusions, repeated renders and stale callbacks in bioware and typed cyberware.");
        }
        finally { CultureInfo.CurrentUICulture = priorCulture; Application.Current = priorApplication; }
    }

    // Hold the original task at the page boundary without issuing a Core purchase.
    internal static async Task RunCareerAugmentationWaitFeedbackAsync(string contentRoot)
    {
        var priorApplication = Application.Current;
        var priorCulture = CultureInfo.CurrentUICulture;
        try
        {
            using var ui = new IssuedPageUiContext();
            await ui.RunAsync(async () =>
            {
                await using var runtime = new NativeRewardRuntime(contentRoot,
                    retainedRuleSources: true, careerAugmentationPurchases: true);
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                foreach (string culture in new[] { "en-GB", "de-DE", "es-MX" })
                foreach (var kind in new[] { CharacterAugmentationKind.Bioware, CharacterAugmentationKind.Cyberware })
                foreach (var completion in Enum.GetValues<AugmentationWaitCompletion>())
                {
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                    await QualifyAugmentationWaitFeedbackAsync(ui, runtime, kind, completion);
                }
            });
            Console.WriteLine("PASS augmentation Stop waiting: immediate localized feedback, held-operation gate, safe completion reload, Back, and stale callbacks for bioware and typed cyberware.");
        }
        finally
        {
            CultureInfo.CurrentUICulture = priorCulture;
            Application.Current = priorApplication;
        }
    }

    private enum AugmentationWaitCompletion { Completed, Canceled, Faulted, Departed, Returned }

    private static async Task QualifyAugmentationWaitFeedbackAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, CharacterAugmentationKind kind, AugmentationWaitCompletion completion)
    {
        var page = new Sr5CareerAugmentationPurchasePage(runtime.Coordinator, kind);
        var root = new ContentPage();
        var navigation = new NavigationPage(root);
        await navigation.PushAsync(page, false);
        var window = new Window(navigation);
        var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
        string prefix = kind == CharacterAugmentationKind.Bioware ? "bioware-purchase-" : "cyberware-purchase-";
        var pageType = typeof(Sr5CareerAugmentationPurchasePage);
        var execute = pageType.GetMethod("ExecuteAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var busy = pageType.GetField("_busy", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var work = pageType.GetField("_work", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Task Execute(Func<CancellationToken, Func<bool>, Task<Sr5CareerAugmentationPurchaseSnapshot>> action)
            => (Task)execute.Invoke(page, [action])!;
        Button Control(string suffix) => body.Children.OfType<Button>().Single(b => b.AutomationId == prefix + suffix);
        var result = Sr5CareerAugmentationPurchaseSnapshot.Blocked(default, "Held purchase result.");
        var release = new TaskCompletionSource<Sr5CareerAugmentationPurchaseSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var nextRelease = new TaskCompletionSource<Sr5CareerAugmentationPurchaseSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? waiting = null;
        Task? nextWaiting = null;
        try
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            await WaitAdapsinPageAsync(ui, page);
            CancellationToken token = default;
            Func<bool> current = null!;
            int calls = 0;
            waiting = Execute((cancellation, isCurrent) =>
            {
                ++calls;
                token = cancellation;
                current = isCurrent;
                return release.Task; // Ignore cancellation until explicitly released, like a dispatched Core operation.
            });
            object originalWork = work.GetValue(page)!;
            var progress = body.Children.OfType<ActivityIndicator>().Single();
            var stop = Control("cancel-wait");
            Require(!waiting.IsCompleted && current() && progress.IsRunning && stop.IsEnabled
                && stop.Text == Sr5CareerFlowStrings.Text("Stop waiting"), "Held purchase did not expose the real busy controls.");

            ((IButtonController)stop).SendClicked();
            string stoppedMessage = Sr5CareerFlowStrings.Text("Waiting stopped. Check the saved result before starting another purchase.");
            Require(!waiting.IsCompleted && token.IsCancellationRequested && !current()
                && (bool)busy.GetValue(page)! && ReferenceEquals(work.GetValue(page), originalWork),
                "Stop waiting released the original operation's gate or lost cancellation/current-page admission.");
            Require(!stop.IsEnabled && !progress.IsRunning && body.Children.Count == 1
                && body.Children[0] is Label message && message.Text == stoppedMessage,
                "Stop waiting must immediately replace the spinner with localized recovery guidance, without a new action.");
            var stoppedBody = body.Children.ToArray();
            // Deliver even a queued callback from the removed control.
            stop.IsEnabled = true;
            ((IButtonController)stop).SendClicked();
            await Execute((_, _) => { ++calls; return Task.FromResult(result); });
            pageType.GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
            Require(calls == 1 && body.Children.SequenceEqual(stoppedBody) && !waiting.IsCompleted
                && (bool)busy.GetValue(page)! && ReferenceEquals(work.GetValue(page), originalWork),
                "A repeated Stop, refresh or mutation started work while the original operation was held.");

            bool departed = completion is AugmentationWaitCompletion.Departed or AugmentationWaitCompletion.Returned;
            if (departed)
            {
                Require(ReferenceEquals(await navigation.PopAsync(false), page) && navigation.CurrentPage == root,
                    "Existing Back navigation could not leave the stopped purchase.");
                IssuedPageLifecycle(page, "OnDisappearing");
            }
            CancellationToken nextToken = default;
            Button? nextStop = null;
            object? nextWork = null;
            if (completion == AugmentationWaitCompletion.Returned)
            {
                await navigation.PushAsync(page, false);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                await WaitAdapsinPageAsync(ui, page);
                nextWaiting = Execute((cancellation, _) => { nextToken = cancellation; return nextRelease.Task; });
                nextWork = work.GetValue(page);
                nextStop = Control("cancel-wait");
            }
            var beforeCompletion = body.Children.ToArray();
            ((IButtonController)stop).SendClicked();
            Require(body.Children.SequenceEqual(beforeCompletion) && !nextToken.IsCancellationRequested,
                "A stale Stop callback changed a departed or newer appearance.");
            if (completion == AugmentationWaitCompletion.Canceled) release.SetCanceled(token);
            else if (completion == AugmentationWaitCompletion.Faulted) release.SetException(new IOException("Held operation failed after Stop."));
            else release.SetResult(result);
            await JoinIssuedPageAsync(waiting);
            if (departed)
            {
                Require(body.Children.SequenceEqual(beforeCompletion), "An old completion repainted a departed or newer appearance.");
                if (nextWaiting is not null)
                {
                    Require(!nextWaiting.IsCompleted && !nextToken.IsCancellationRequested
                        && (bool)busy.GetValue(page)! && ReferenceEquals(work.GetValue(page), nextWork),
                        "An old completion released or canceled the newer operation.");
                    ((IButtonController)stop).SendClicked();
                    Require(!nextToken.IsCancellationRequested && Control("cancel-wait") == nextStop,
                        "An old Stop callback reached the newer operation after its original lifetime was disposed.");
                    nextRelease.SetResult(result);
                    await JoinIssuedPageAsync(nextWaiting);
                    var completedBody = body.Children.ToArray();
                    ((IButtonController)nextStop!).SendClicked();
                    Require(body.Children.SequenceEqual(completedBody) && !(bool)busy.GetValue(page)! && work.GetValue(page) is null,
                        "A completed operation retained an active Stop callback.");
                }
            }
            else
            {
                var reload = Control("reload");
                Require(!(bool)busy.GetValue(page)! && work.GetValue(page) is null && reload.IsEnabled
                    && reload.Text == Sr5CareerFlowStrings.Text(kind == CharacterAugmentationKind.Bioware
                        ? "Reload bioware purchases" : "Reload cyberware purchases")
                    && body.Children.Count == 2 && body.Children.OfType<Label>().Single().Text == stoppedMessage
                    && body.Children.OfType<Button>().Single() == reload,
                    "The original current page must offer only the existing safe reload after completion.");
                var completedBody = body.Children.ToArray();
                ((IButtonController)stop).SendClicked();
                Require(body.Children.SequenceEqual(completedBody), "A disposed Stop callback changed recovery controls.");
            }
        }
        finally
        {
            release.TrySetResult(result);
            nextRelease.TrySetResult(result);
            if (waiting is not null) await JoinIssuedPageAsync(waiting);
            if (nextWaiting is not null) await JoinIssuedPageAsync(nextWaiting);
            IssuedPageLifecycle(page, "OnDisappearing");
            window.Page = null;
        }
    }

    private static async Task CheckColdImplantAcknowledgementAsync(NativeRewardRuntime runtime,
        CareerSocialEntry entry, WorkspaceStoredDocument saved, CharacterCareerImplantCommerceReceipt receipt)
    {
        var coordinator = runtime.Coordinator;
        var workspace = receipt.Command.Request.WorkspaceId;
        var journal = new CareerImplantCommerceJournal(Path.Combine(runtime.StateDirectory, "career-implant-commerce"));
        var intent = new CareerImplantCommercePending(receipt.Command, receipt.CommandDigest);
        void CheckUnchanged() => RequireSameRewardDocument(saved, new FileWorkspaceStore(runtime.StateDirectory).Get(workspace).Value!);

        var screen = await coordinator.LoadCareerImplantCommerceAsync(entry, () => true, CancellationToken.None);
        Require(screen?.Pending == intent && journal.Read(entry.Owner, workspace) == intent,
            "Cold load lost the original implant action.");
        CheckUnchanged();
        var recovered = await coordinator.RecoverCareerImplantCommerceAsync(screen!, () => true, CancellationToken.None);
        Require(recovered is { Status: CareerImplantCommerceStatus.Saved, Receipt: { NeverApplied: false } }
            && recovered.Pending == intent && journal.Read(entry.Owner, workspace) == intent
            && System.Text.Json.JsonSerializer.Serialize(recovered.Receipt) == System.Text.Json.JsonSerializer.Serialize(receipt),
            "Recovery must retain the exact original receipt until acknowledgement.");
        CheckUnchanged();
        Require(!await coordinator.AcknowledgeCareerImplantCommerceAsync(recovered! with { }, () => true, CancellationToken.None)
            && journal.Read(entry.Owner, workspace) == intent, "An unissued copy retired the implant result.");
        CheckUnchanged();
        Require(!await coordinator.AcknowledgeCareerImplantCommerceAsync(recovered!, () => false, CancellationToken.None)
            && journal.Read(entry.Owner, workspace) == intent, "A departed page retired the implant result.");
        CheckUnchanged();
        Require(await coordinator.AcknowledgeCareerImplantCommerceAsync(recovered!, () => true, CancellationToken.None)
            && journal.Read(entry.Owner, workspace) is null, "Receipt acknowledgement did not retire the intent.");
        Require(!await coordinator.AcknowledgeCareerImplantCommerceAsync(recovered!, () => true, CancellationToken.None),
            "A second acknowledgement must not be admitted.");
        CheckUnchanged();
    }

    private static async Task QualifyPurchasedBiowareReopenAsync(string sources)
    {
        // This source mirror omits the native Priority profile's pinned lifestyle package.
        // Keep this independent blank runner on the existing supported synthetic profile.
        const string xml = """
            <character><name>Owned purchased Bioware reopen fixture</name><gameedition>SR5</gameedition>
            <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype><buildmethod>Priority</buildmethod>
            <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion><created>True</created>
            <excon>False</excon><karma>30</karma><nuyen>5020</nuyen><magenabled>False</magenabled>
            <resenabled>False</resenabled><depenabled>False</depenabled>
            <attributes><attribute><name>ESS</name><metatypemax>6</metatypemax></attribute></attributes>
            <customdatadirectorynames/><improvements/><cyberwares/><contacts/><expenses/></character>
            """;
        string state = Directory.CreateTempSubdirectory("chummer-purchased-bioware-reopen-").FullName;
        try
        {
            CharacterWorkspaceId workspace = default;
            CharacterAugmentationPurchaseCommand command = null!;
            CharacterAugmentationPurchaseReceipt receipt = null!;
            WorkspaceStoredDocument saved = null!;
            WorkspaceStoredDocument sold = null!;
            CharacterCareerImplantCommerceReceipt saleReceipt = null!;
            decimal expectedSaleNuyen = 0m;
            Guid alphaware = Guid.Empty;
            await using (var runtime = new NativeRewardRuntime(sources, retainedStateDirectory: state,
                retainedRuleSources: true, careerAugmentationPurchases: true, implantCommerce: true))
            {
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                await runtime.LoadRunnerAsync(xml);
                workspace = runtime.Id;
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == workspace));
                var before = new FileWorkspaceStore(state).Get(workspace).Value!;
                var draft = await runtime.Coordinator.LoadCareerAugmentationPurchaseAsync(CancellationToken.None, () => true);
                Require(draft.Preparation is { Exact: true, AvailableNuyen: 5020m }, "Blank Bioware fixture needs exact Core purchase rules.");
                var source = draft.Preparation!.Entries.Single(e => e.Name == "Cat's Eyes");
                var selection = Sr5CareerAugmentationSelection.ForSource(source);
                Require(selection.GradeId == source.Grades.Single(g => g.Name == "Standard").Id,
                    "Cat's Eyes should start at Standard before the first quote.");
                alphaware = source.Grades.Single(g => g.Name == "Alphaware").Id;
                draft = await runtime.Coordinator.SelectCareerAugmentationPurchaseAsync(draft, selection, () => true, CancellationToken.None);
                Require(draft.CanReview && draft.Quote is { ChargedCost: 4000m, NuyenDelta: -4000m },
                    "Standard Cat's Eyes did not quote exactly 4000 Nuyen.");
                var reviewed = await runtime.Coordinator.ReviewCareerAugmentationPurchaseAsync(draft, () => true, CancellationToken.None);
                Require(reviewed.CanConfirm && reviewed.Selection is { Kind: CharacterAugmentationKind.Bioware, Quantity: 1 },
                    "Typed workflow did not review one Bioware purchase.");
                command = reviewed.Command!;
                var applied = await runtime.Coordinator.ConfirmCareerAugmentationPurchaseAsync(reviewed, () => true, CancellationToken.None);
                Require(applied.HasAppliedReceipt && applied.CanAcknowledge, "Confirmed Bioware purchase has no applied receipt.");
                receipt = applied.Receipt!;
                Require(Sr5CareerAugmentationPurchasePage.SavedNuyen(applied, runtime.Coordinator.State) == 1020m,
                    "The saved Cat's Eyes balance must agree with the runner's 5020 less the 4000 purchase.");
                saved = new FileWorkspaceStore(state).Get(workspace).Value!;
                Require(saved.ContentRevision == before.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision
                    && receipt.PreviousContentRevision == before.ContentRevision && receipt.NewContentRevision == saved.ContentRevision
                    && receipt.Binding == command.Binding && receipt.InstanceIds.Single() == command.NewInstanceIds.Single()
                    && receipt.ExpenseId == command.NewExpenseId && receipt.NuyenDelta == -4000m
                    && Sr5CareerAugmentationIdentity.Same(receipt.Command, command), "Purchase lost exact saved receipt identity or accounting.");
                var root = XElement.Parse(saved.Document.Content);
                var ware = root.Element("cyberwares")!.Elements("cyberware").Single();
                var expense = root.Element("expenses")!.Elements().Single();
                Require(Guid.Parse(ware.Element("guid")!.Value) == command.NewInstanceIds.Single()
                    && ware.Element("name")!.Value == "Cat's Eyes" && ware.Element("grade")!.Value == "Standard"
                    && ware.Element("improvementsource")!.Value == "Bioware"
                    && Guid.Parse(expense.Element("guid")!.Value) == command.NewExpenseId
                    && decimal.Parse(expense.Element("amount")!.Value, CultureInfo.InvariantCulture) == -4000m
                    && expense.Element("type")!.Value == "Nuyen"
                    && Guid.Parse(expense.Element("undo")!.Element("objectid")!.Value) == command.NewInstanceIds.Single()
                    && decimal.Parse(root.Element("nuyen")!.Value, CultureInfo.InvariantCulture) == 1020m,
                    "Purchase did not save its one instance, exact expense and single 4000 Nuyen payment.");
                Require(Guid.Parse(root.Element("augmentationpurchases")!.Elements("purchase").Single().Attribute("operation")!.Value)
                    == command.Binding.OperationId, "Purchase saved a different durable operation.");
                var purchaseJournal = runtime.Services.GetRequiredService<ISr5CareerAugmentationPurchaseJournal>();
                Require(applied.Pending is not null
                    && Sr5CareerAugmentationIdentity.Same(purchaseJournal.ReadWorkspace(workspace).Single(), applied.Pending),
                    "The unacknowledged purchase must retain its exact original intent.");
                var pendingEntry = runtime.Coordinator.CaptureCareerSocialEntry()
                    ?? throw new InvalidOperationException("Unacknowledged purchase has no saved Career entry.");
                // Use the same entry and coordinator route as the installed-implant page; opening it is not acknowledgement.
                for (int visit = 0; visit < 2; visit++)
                {
                    var pendingScreen = await runtime.Coordinator.LoadCareerImplantCommerceAsync(pendingEntry, () => true, CancellationToken.None);
                    Require(pendingScreen is { Pending: null, Catalog: not null },
                        pendingScreen?.Blocker ?? "Installed commerce unavailable before purchase acknowledgement.");
                    var pendingCatalog = pendingScreen!.Catalog!;
                    var pendingRow = pendingCatalog.Rows.Single();
                    Require(pendingScreen.AdmittedOwner == pendingEntry.Owner
                        && CareerImplantCommerceModel.Matches(pendingCatalog, pendingEntry, pendingEntry.Owner)
                        && pendingCatalog.Binding.ContentRevision == saved.ContentRevision
                        && pendingRow.InstanceId == command.NewInstanceIds.Single() && pendingRow.Name == "Cat's Eyes",
                        "Unacknowledged purchase did not reopen the exact installed instance under its saved owner and revision.");
                    Require(Sr5CareerAugmentationIdentity.Same(purchaseJournal.ReadWorkspace(workspace).Single(), applied.Pending)
                        && new CareerImplantCommerceJournal(Path.Combine(state, "career-implant-commerce")).Read(pendingEntry.Owner, workspace) is null
                        && Sr5CareerAugmentationPurchasePage.SavedNuyen(applied, runtime.Coordinator.State) == 1020m,
                        "Opening installed commerce acknowledged the purchase, created an intent or changed its saved balance.");
                    RequireSameRewardDocument(saved, new FileWorkspaceStore(state).Get(workspace).Value!);
                }
                var acknowledged = await runtime.Coordinator.AcknowledgeCareerAugmentationPurchaseAsync(applied, () => true, CancellationToken.None);
                Require(acknowledged.Status == Sr5CareerAugmentationPurchaseStatus.Editing && acknowledged.Pending is null
                    && acknowledged.Preparation is { Exact: true, CurrentEssence: 5.9m, AvailableNuyen: 1020m }
                    && acknowledged.Preparation.ContentRevision == saved.ContentRevision
                    && runtime.Services.GetRequiredService<ISr5CareerAugmentationPurchaseJournal>().ReadWorkspace(workspace).Count == 0,
                    "The acknowledged purchase did not reopen with the saved Essence and balance.");
                RequireSameRewardDocument(saved, new FileWorkspaceStore(state).Get(workspace).Value!);
            }

            await using (var cold = new NativeRewardRuntime(sources, retainedStateDirectory: state,
                retainedRuleSources: true, careerAugmentationPurchases: true, implantCommerce: true))
            {
                cold.Id = workspace;
                await cold.Coordinator.InitializeAsync();
                await AccountStartupTask(cold.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                await cold.Coordinator.SwitchWorkspaceAsync(cold.Coordinator.State.OpenWorkspaces.Single(x => x.Id == workspace));
                var store = new FileWorkspaceStore(state);
                RequireSameRewardDocument(saved, store.Get(workspace).Value!);
                var reopened = await cold.Coordinator.LoadCareerAugmentationPurchaseAsync(CancellationToken.None, () => true);
                Require(reopened is { Pending: null, Status: Sr5CareerAugmentationPurchaseStatus.Editing }
                    && reopened.Preparation is { Exact: true, CurrentEssence: 5.9m, AvailableNuyen: 1020m }
                    && reopened.Preparation.ContentRevision == saved.ContentRevision,
                    "Fresh Bioware preparation lost the committed Essence or balance after acknowledgement.");
                var lookup = cold.Services.GetRequiredService<ICharacterAugmentationPurchaseAuthority>()
                    .LookupAugmentation(saved.Document.Content, command);
                Require(lookup.AlreadyApplied && Sr5CareerAugmentationIdentity.Same(lookup.Receipt, receipt),
                    "Fresh Core lookup lost the exact acknowledged purchase receipt.");
                var entry = cold.Coordinator.CaptureCareerSocialEntry()
                    ?? throw new InvalidOperationException("Reopened purchased runner has no saved Career entry.");
                var screen = await cold.Coordinator.LoadCareerImplantCommerceAsync(entry, () => true, CancellationToken.None);
                Require(screen is { Pending: null, Catalog: not null }, screen?.Blocker ?? "Purchased implant catalog unavailable after reopen.");
                var catalog = screen!.Catalog!;
                var row = catalog.Rows.Single();
                Require(row.InstanceId == command.NewInstanceIds.Single() && row.Name == "Cat's Eyes",
                    "Installed commerce did not list the purchased instance after reopen.");
                RequireSameRewardDocument(saved, store.Get(workspace).Value!);
                var sale = row.Actions.Single(a => a.Id == "sell");
                Require(CareerImplantCommerceModel.CanReview(row, sale), sale.Blocker ?? "Purchased Bioware sale review unavailable.");
                var preview = await cold.Coordinator.PreviewCareerImplantCommerceAsync(screen!, row, sale, catalog.RefundDefault, () => true, CancellationToken.None);
                Require(preview is { Outcome: CharacterCareerImplantCommerceOutcome.Available, Review: not null },
                    preview?.Blocker ?? "Purchased Bioware sale preview unavailable.");
                var review = preview!.Review!;
                Require(review.Preview.Command.Request.InstanceId == command.NewInstanceIds.Single()
                    && review.Preview.Command.Request.ActionId == "sell" && !review.Preview.Command.ExplicitlyConfirmed
                    && review.Preview.Quote.Item.InstanceId == command.NewInstanceIds.Single()
                    && review.Preview.Quote.Canonical is { Exact: true, Action: CharacterCyberwareCommerceAction.Sell }
                    && review.Preview.Quote.NuyenBefore == 1020m, "Sale review lost purchased identity or the saved balance.");
                cold.Coordinator.CancelCareerImplantCommerce(review);
                RequireSameRewardDocument(saved, store.Get(workspace).Value!);
                var upgrade = row.Actions.Single(a => a.Id == "grade:" + alphaware.ToString("D"));
                Require(CareerImplantCommerceModel.CanReview(row, upgrade), upgrade.Blocker ?? "Fixture needs a structurally supported Alphaware upgrade.");
                var refused = await cold.Coordinator.PreviewCareerImplantCommerceAsync(screen!, row, upgrade, catalog.RefundDefault, () => true, CancellationToken.None);
                Require(refused is { Outcome: CharacterCareerImplantCommerceOutcome.Unavailable, Review: null }
                    && refused.Blocker?.Contains("Nuyen but only", StringComparison.Ordinal) == true,
                    "Installed commerce offered an unaffordable upgrade from 1020 Nuyen.");
                RequireSameRewardDocument(saved, store.Get(workspace).Value!);

                // The canceled review was consumed. Obtain a new production review and submit it exactly once.
                var salePreview = await cold.Coordinator.PreviewCareerImplantCommerceAsync(screen!, row, sale, catalog.RefundDefault, () => true, CancellationToken.None);
                Require(salePreview is { Outcome: CharacterCareerImplantCommerceOutcome.Available, Review: not null },
                    salePreview?.Blocker ?? "Purchased Bioware sale confirmation review unavailable.");
                var saleReview = salePreview!.Review!;
                var saleQuote = saleReview.Preview.Quote;
                var refund = saleQuote.Canonical.SaleCredit;
                expectedSaleNuyen = 1020m + refund;
                Require(saleReview.Preview.Command.Request.InstanceId == command.NewInstanceIds.Single()
                    && saleReview.Preview.Command.Request.ActionId == "sell" && !saleReview.Preview.Command.ExplicitlyConfirmed
                    && saleReview.Preview.Command.Request.OperationId != review.Preview.Command.Request.OperationId
                    && saleReview.Preview.Command.Binding == catalog.Binding
                    && saleQuote.Item.InstanceId == command.NewInstanceIds.Single()
                    && saleQuote.Canonical is { Exact: true, Action: CharacterCyberwareCommerceAction.Sell, CurrentTotalCost: 4000m }
                    && saleQuote.Canonical.RefundPercentage == catalog.RefundDefault
                    && refund > 0m && saleQuote.Canonical.NuyenDelta == refund
                    && saleQuote.NuyenBefore == 1020m && saleQuote.NuyenAfter == expectedSaleNuyen
                    && saleQuote.NuyenAfter == review.Preview.Quote.NuyenAfter,
                    "Fresh sale review changed the selected instance, refund or saved balance.");
                RequireSameRewardDocument(saved, store.Get(workspace).Value!);
                var saleResult = await cold.Coordinator.ConfirmCareerImplantCommerceAsync(saleReview, () => true, CancellationToken.None);
                Require(saleResult is { Status: CareerImplantCommerceStatus.Saved, Pending: not null,
                        Receipt: { NeverApplied: false, Quote: not null } },
                    $"Purchased Bioware sale did not resolve as saved: {saleResult?.Status.ToString() ?? "unavailable"}.");
                saleReceipt = saleResult!.Receipt!;
                var intent = new CareerImplantCommercePending(saleReceipt.Command, saleReceipt.CommandDigest);
                Require(saleResult.Pending == intent, "Saved sale did not retain the confirmed intent.");
                sold = new FileWorkspaceStore(state).Get(workspace).Value!;
                Require(saleReceipt.Command == (saleReview.Preview.Command with { ExplicitlyConfirmed = true })
                    && saleReceipt.CommandDigest == CharacterCareerImplantCommerceTransaction.CommandDigest(saleReceipt.Command)
                    && System.Text.Json.JsonSerializer.Serialize(saleReceipt.Quote) == System.Text.Json.JsonSerializer.Serialize(saleQuote)
                    && saleReceipt.CommittedRevision == sold.ContentRevision
                    && sold.ContentRevision == saved.ContentRevision + 1 && sold.SavedRevision == sold.ContentRevision
                    && sold.Document.AuxiliaryStateDigest != saved.Document.AuxiliaryStateDigest,
                    "Sale did not retain the exact confirmed quote and advance one saved revision with its receipt ledger.");
                var soldRoot = XElement.Parse(sold.Document.Content);
                var expenses = soldRoot.Element("expenses")!.Elements().ToArray();
                var purchaseExpense = XElement.Parse(saved.Document.Content).Element("expenses")!.Elements().Single();
                Require(expenses.Length == 2
                    && XNode.DeepEquals(purchaseExpense, expenses.Single(e => Guid.Parse(e.Element("guid")!.Value) == command.NewExpenseId)),
                    "Sale rewrote the purchase expense or added more than one refund.");
                var refundExpense = expenses.Single(e => Guid.Parse(e.Element("guid")!.Value) != command.NewExpenseId);
                Require(Guid.Parse(refundExpense.Element("guid")!.Value) != Guid.Empty
                    && refundExpense.Element("type")!.Value == "Nuyen"
                    && decimal.Parse(refundExpense.Element("amount")!.Value, CultureInfo.InvariantCulture) == refund
                    && decimal.Parse(soldRoot.Element("nuyen")!.Value, CultureInfo.InvariantCulture) == expectedSaleNuyen
                    && !soldRoot.Descendants("cyberware").Any(w => Guid.Parse(w.Element("guid")!.Value) == command.NewInstanceIds.Single())
                    && cold.Coordinator.State.Progress?.Nuyen == expectedSaleNuyen
                    && cold.Coordinator.State.ContentRevision == sold.ContentRevision
                    && cold.Coordinator.State.SavedRevision == sold.SavedRevision
                    && new CareerImplantCommerceJournal(Path.Combine(state, "career-implant-commerce")).Read(saleResult.Entry.Owner, workspace) == intent
                    && cold.Services.GetRequiredService<ISr5CareerAugmentationPurchaseJournal>().ReadWorkspace(workspace).Count == 0,
                    "Sale did not remove the purchased instance, save exactly the quoted refund or refresh the current saved funds.");
            }

            await using (var afterSale = new NativeRewardRuntime(sources, retainedStateDirectory: state,
                retainedRuleSources: true, careerAugmentationPurchases: true, implantCommerce: true))
            {
                afterSale.Id = workspace;
                await afterSale.Coordinator.InitializeAsync();
                await AccountStartupTask(afterSale.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                await afterSale.Coordinator.SwitchWorkspaceAsync(afterSale.Coordinator.State.OpenWorkspaces.Single(x => x.Id == workspace));
                RequireSameRewardDocument(sold, new FileWorkspaceStore(state).Get(workspace).Value!);
                var entry = afterSale.Coordinator.CaptureCareerSocialEntry()
                    ?? throw new InvalidOperationException("Sold implant runner has no saved Career entry after restart.");
                await CheckColdImplantAcknowledgementAsync(afterSale, entry, sold, saleReceipt);
                var saleLookup = afterSale.Services.GetRequiredService<ICharacterCareerImplantCommerceService>()
                    .Lookup(entry.Owner, workspace, saleReceipt.Command.Request.OperationId, saleReceipt.CommandDigest);
                Require(saleLookup is { Outcome: CharacterCareerImplantCommerceOutcome.Applied or CharacterCareerImplantCommerceOutcome.Replayed,
                        Receipt: { NeverApplied: false } }
                    && System.Text.Json.JsonSerializer.Serialize(saleLookup.Receipt) == System.Text.Json.JsonSerializer.Serialize(saleReceipt),
                    "Fresh provider lost the exact saved sale receipt.");
                for (int visit = 0; visit < 2; visit++)
                {
                    var screen = await afterSale.Coordinator.LoadCareerImplantCommerceAsync(entry, () => true, CancellationToken.None);
                    Require(screen is { Pending: null, Catalog: not null },
                        screen?.Blocker ?? "Installed commerce unavailable after the saved sale.");
                    Require(screen!.AdmittedOwner == entry.Owner
                        && CareerImplantCommerceModel.Matches(screen.Catalog!, entry, entry.Owner)
                        && screen.Catalog!.Binding.ContentRevision == sold.ContentRevision
                        && !screen.Catalog.Rows.Any(r => r.InstanceId == command.NewInstanceIds.Single())
                        && afterSale.Coordinator.State.Progress?.Nuyen == expectedSaleNuyen
                        && afterSale.Coordinator.State.ContentRevision == sold.ContentRevision
                        && afterSale.Coordinator.State.SavedRevision == sold.SavedRevision
                        && afterSale.Services.GetRequiredService<ISr5CareerAugmentationPurchaseJournal>().ReadWorkspace(workspace).Count == 0
                        && new CareerImplantCommerceJournal(Path.Combine(state, "career-implant-commerce")).Read(entry.Owner, workspace) is null,
                        "Revisiting installed commerce restored the sold instance, stale funds or a resolved intent.");
                    RequireSameRewardDocument(sold, new FileWorkspaceStore(state).Get(workspace).Value!);
                }
            }
            Console.WriteLine($"PASS synthetic profile: one Standard Cat's Eyes purchase, 5020 -> 1020 Nuyen, retained receipt before acknowledgement, 5.9 Essence after acknowledgement and restart, sale preview/cancel unchanged, unaffordable upgrade refused; one confirmed sale -> {expectedSaleNuyen} Nuyen, exact refund/receipt and removed instance after restart and revisit without replay.");
        }
        finally { Directory.Delete(state, true); }
    }

    private static async Task QualifyPurchasedBiowareGradeUpgradeAsync(string sources)
    {
        // Fund a separate synthetic runner; the 5020-Nuyen sale/refusal fixture stays unchanged.
        const string xml = """
            <character><name>Owned purchased Bioware grade upgrade fixture</name><gameedition>SR5</gameedition>
            <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype><buildmethod>Priority</buildmethod>
            <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion><created>True</created>
            <excon>False</excon><karma>30</karma><nuyen>20000</nuyen><magenabled>False</magenabled>
            <resenabled>False</resenabled><depenabled>False</depenabled>
            <attributes><attribute><name>ESS</name><metatypemax>6</metatypemax></attribute></attributes>
            <customdatadirectorynames/><improvements/><cyberwares/><contacts/><expenses/></character>
            """;
        string state = Directory.CreateTempSubdirectory("chummer-purchased-bioware-upgrade-").FullName;
        try
        {
            CharacterWorkspaceId workspace = default;
            CharacterAugmentationPurchaseCommand purchaseCommand = null!;
            CharacterAugmentationPurchaseReceipt purchaseReceipt = null!;
            CharacterCareerImplantCommerceReceipt upgradeReceipt = null!;
            WorkspaceStoredDocument upgraded = null!;
            ICharacterCareerImplantCommerceService originalCommerce = null!;
            decimal expectedNuyen = 0m;
            decimal? savedEssence = null;
            await using (var runtime = new NativeRewardRuntime(sources, retainedStateDirectory: state,
                retainedRuleSources: true, careerAugmentationPurchases: true, implantCommerce: true))
            {
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                await runtime.LoadRunnerAsync(xml);
                workspace = runtime.Id;
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == workspace));
                var store = new FileWorkspaceStore(state);
                var before = store.Get(workspace).Value!;
                originalCommerce = runtime.Services.GetRequiredService<ICharacterCareerImplantCommerceService>();
                var draft = await runtime.Coordinator.LoadCareerAugmentationPurchaseAsync(CancellationToken.None, () => true);
                Require(draft.Preparation is { Exact: true, AvailableNuyen: 20000m, CurrentEssence: 6m },
                    "Funded upgrade fixture needs exact Core purchase rules and an empty runner.");
                var source = draft.Preparation!.Entries.Single(e => e.Name == "Cat's Eyes");
                var selection = Sr5CareerAugmentationSelection.ForSource(source);
                Require(selection.GradeId == source.Grades.Single(g => g.Name == "Standard").Id,
                    "The upgrade fixture must first purchase Standard Cat's Eyes.");
                var alphaware = source.Grades.Single(g => g.Name == "Alphaware").Id;
                draft = await runtime.Coordinator.SelectCareerAugmentationPurchaseAsync(draft, selection, () => true, CancellationToken.None);
                Require(draft.CanReview && draft.Quote is { ChargedCost: 4000m, NuyenDelta: -4000m },
                    "Funded Standard Cat's Eyes did not quote exactly 4000 Nuyen.");
                var reviewed = await runtime.Coordinator.ReviewCareerAugmentationPurchaseAsync(draft, () => true, CancellationToken.None);
                Require(reviewed.CanConfirm && reviewed.Selection is { Kind: CharacterAugmentationKind.Bioware, Quantity: 1 },
                    "The funded fixture did not review one Bioware purchase.");
                purchaseCommand = reviewed.Command!;
                var applied = await runtime.Coordinator.ConfirmCareerAugmentationPurchaseAsync(reviewed, () => true, CancellationToken.None);
                Require(applied.HasAppliedReceipt && applied.CanAcknowledge, "The funded purchase has no applied receipt.");
                purchaseReceipt = applied.Receipt!;
                var purchased = store.Get(workspace).Value!;
                var purchasedRoot = XElement.Parse(purchased.Document.Content);
                var purchasedWare = purchasedRoot.Element("cyberwares")!.Elements("cyberware").Single();
                var purchaseExpense = purchasedRoot.Element("expenses")!.Elements().Single();
                Require(purchased.ContentRevision == before.ContentRevision + 1 && purchased.SavedRevision == purchased.ContentRevision
                    && purchaseReceipt.NewContentRevision == purchased.ContentRevision
                    && Sr5CareerAugmentationIdentity.Same(purchaseReceipt.Command, purchaseCommand)
                    && Guid.Parse(purchasedWare.Element("guid")!.Value) == purchaseCommand.NewInstanceIds.Single()
                    && purchasedWare.Element("name")!.Value == "Cat's Eyes" && purchasedWare.Element("grade")!.Value == "Standard"
                    && purchasedWare.Element("improvementsource")!.Value == "Bioware"
                    && Guid.Parse(purchaseExpense.Element("guid")!.Value) == purchaseCommand.NewExpenseId
                    && purchaseExpense.Element("type")!.Value == "Nuyen"
                    && decimal.Parse(purchaseExpense.Element("amount")!.Value, CultureInfo.InvariantCulture) == -4000m
                    && decimal.Parse(purchasedRoot.Element("nuyen")!.Value, CultureInfo.InvariantCulture) == 16000m
                    && Sr5CareerAugmentationPurchasePage.SavedNuyen(applied, runtime.Coordinator.State) == 16000m,
                    "The funded fixture did not save exactly one Standard implant and its 4000-Nuyen purchase.");
                var acknowledged = await runtime.Coordinator.AcknowledgeCareerAugmentationPurchaseAsync(applied, () => true, CancellationToken.None);
                Require(acknowledged is { Status: Sr5CareerAugmentationPurchaseStatus.Editing, Pending: null }
                    && acknowledged.Preparation is { Exact: true, CurrentEssence: 5.9m, AvailableNuyen: 16000m }
                    && runtime.Services.GetRequiredService<ISr5CareerAugmentationPurchaseJournal>().ReadWorkspace(workspace).Count == 0,
                    "Purchase acknowledgement lost the funded runner's saved Essence or balance.");
                RequireSameRewardDocument(purchased, store.Get(workspace).Value!);

                // Use the installed-implant page's coordinator entry, supported row/action and production preview.
                var entry = runtime.Coordinator.CaptureCareerSocialEntry()
                    ?? throw new InvalidOperationException("Purchased upgrade fixture has no saved Career entry.");
                var screen = await runtime.Coordinator.LoadCareerImplantCommerceAsync(entry, () => true, CancellationToken.None);
                Require(screen is { Pending: null, Catalog: not null }, screen?.Blocker ?? "Funded installed commerce unavailable.");
                var catalog = screen!.Catalog!;
                var row = catalog.Rows.Single();
                Require(screen.AdmittedOwner == entry.Owner && CareerImplantCommerceModel.Matches(catalog, entry, entry.Owner)
                    && catalog.Binding.ContentRevision == purchased.ContentRevision
                    && row.InstanceId == purchaseCommand.NewInstanceIds.Single() && row.Name == "Cat's Eyes",
                    "Installed commerce did not bind the purchased instance to its saved owner and revision.");
                var upgrade = row.Actions.Single(a => a.Id == "grade:" + alphaware.ToString("D"));
                Require(CareerImplantCommerceModel.CanReview(row, upgrade), upgrade.Blocker ?? "Funded Alphaware upgrade is unsupported.");
                var preview = await runtime.Coordinator.PreviewCareerImplantCommerceAsync(screen, row, upgrade, catalog.RefundDefault, () => true, CancellationToken.None);
                Require(preview is { Outcome: CharacterCareerImplantCommerceOutcome.Available, Review: not null },
                    preview?.Blocker ?? "Affordable purchased Bioware upgrade has no production review.");
                var review = preview!.Review!;
                var quote = review.Preview.Quote;
                var canonical = quote.Canonical;
                expectedNuyen = 16000m + canonical.NuyenDelta;
                Require(review.Preview.Command.Request.InstanceId == purchaseCommand.NewInstanceIds.Single()
                    && review.Preview.Command.Request.ActionId == upgrade.Id && !review.Preview.Command.ExplicitlyConfirmed
                    && review.Preview.Command.Binding == catalog.Binding
                    && quote.Item.InstanceId == purchaseCommand.NewInstanceIds.Single()
                    && quote.Item.Snapshot.CurrentGradeName == "Standard"
                    && canonical is { Exact: true, GradeName: "Alphaware", CurrentTotalCost: 4000m, NewTotalCost: 4800m,
                        CurrentEssence: 0.1m, NewEssence: 0.08m }
                    && canonical.Action != CharacterCyberwareCommerceAction.Sell
                    && canonical.RefundPercentage == catalog.RefundDefault
                    && canonical.NuyenDelta == canonical.SaleCredit - canonical.NewTotalCost
                    && canonical.NetNuyenCost == -canonical.NuyenDelta && canonical.NuyenDelta < 0m
                    && quote.NuyenBefore == 16000m && quote.NuyenAfter == expectedNuyen && expectedNuyen >= 0m,
                    "Affordable upgrade review lost the installed identity, grade, exact economics or implant Essence.");
                RequireSameRewardDocument(purchased, store.Get(workspace).Value!);
                Require(new CareerImplantCommerceJournal(Path.Combine(state, "career-implant-commerce")).Read(entry.Owner, workspace) is null,
                    "Upgrade review created an intent before explicit confirmation.");

                // Confirm this production review exactly once. Reopen/revisit below must only read the saved result.
                var result = await runtime.Coordinator.ConfirmCareerImplantCommerceAsync(review, () => true, CancellationToken.None);
                Require(result is { Status: CareerImplantCommerceStatus.Saved, Pending: not null,
                        Receipt: { NeverApplied: false, Quote: not null } },
                    $"Affordable purchased Bioware upgrade did not resolve as saved: {result?.Status.ToString() ?? "unavailable"}.");
                upgradeReceipt = result!.Receipt!;
                var intent = new CareerImplantCommercePending(upgradeReceipt.Command, upgradeReceipt.CommandDigest);
                Require(result.Pending == intent, "Saved upgrade did not retain the confirmed intent.");
                upgraded = store.Get(workspace).Value!;
                Require(upgradeReceipt.Command == (review.Preview.Command with { ExplicitlyConfirmed = true })
                    && upgradeReceipt.CommandDigest == CharacterCareerImplantCommerceTransaction.CommandDigest(upgradeReceipt.Command)
                    && System.Text.Json.JsonSerializer.Serialize(upgradeReceipt.Quote) == System.Text.Json.JsonSerializer.Serialize(quote)
                    && upgradeReceipt.CommittedRevision == upgraded.ContentRevision
                    && upgraded.ContentRevision == purchased.ContentRevision + 1 && upgraded.SavedRevision == upgraded.ContentRevision
                    && upgraded.Document.AuxiliaryStateDigest != purchased.Document.AuxiliaryStateDigest,
                    "Upgrade did not retain the exact confirmed quote and advance one saved revision with its receipt ledger.");
                var upgradedRoot = XElement.Parse(upgraded.Document.Content);
                var upgradedWare = upgradedRoot.Element("cyberwares")!.Elements("cyberware").Single(w => w.Element("name")?.Value == "Cat's Eyes");
                var expenses = upgradedRoot.Element("expenses")!.Elements().ToArray();
                Require(expenses.Length == 2
                    && XNode.DeepEquals(purchaseExpense, expenses.Single(e => Guid.Parse(e.Element("guid")!.Value) == purchaseCommand.NewExpenseId)),
                    "Upgrade rewrote the purchase expense or added more than one ledger entry.");
                var upgradeExpense = expenses.Single(e => Guid.Parse(e.Element("guid")!.Value) != purchaseCommand.NewExpenseId);
                Require(Guid.Parse(upgradeExpense.Element("guid")!.Value) == upgradeReceipt.Command.Request.ExpenseId
                    && upgradeExpense.Element("type")!.Value == "Nuyen"
                    && decimal.Parse(upgradeExpense.Element("amount")!.Value, CultureInfo.InvariantCulture) == canonical.NuyenDelta
                    && decimal.Parse(upgradedRoot.Element("nuyen")!.Value, CultureInfo.InvariantCulture) == expectedNuyen
                    && Guid.Parse(upgradedWare.Element("guid")!.Value) == purchaseCommand.NewInstanceIds.Single()
                    && upgradedWare.Element("grade")!.Value == "Alphaware" && upgradedWare.Element("improvementsource")!.Value == "Bioware"
                    && XNode.DeepEquals(purchasedWare.Element("sourceid"), upgradedWare.Element("sourceid"))
                    && XNode.DeepEquals(purchasedRoot.Element("augmentationpurchases"), upgradedRoot.Element("augmentationpurchases"))
                    && runtime.Coordinator.State.Progress?.Nuyen == expectedNuyen
                    && runtime.Coordinator.State.ContentRevision == upgraded.ContentRevision
                    && runtime.Coordinator.State.SavedRevision == upgraded.SavedRevision
                    && new CareerImplantCommerceJournal(Path.Combine(state, "career-implant-commerce")).Read(result.Entry.Owner, workspace) == intent,
                    "Upgrade changed the purchased identity/history, lost Alphaware, or failed to save exactly the quoted debit and current funds.");
                // The commerce quote carries implant Essence, not a runner total. Ask Core for the saved total.
                var savedPreparation = runtime.Services.GetRequiredService<ICharacterAugmentationPurchaseAuthority>()
                    .PrepareAugmentation(upgraded.Document.Content, upgraded.ContentRevision, CharacterAugmentationKind.Bioware);
                Require(savedPreparation.Exact && savedPreparation.AvailableNuyen == expectedNuyen
                    && savedPreparation.CurrentEssence.HasValue,
                    "Core could not prepare the saved upgraded runner with the quoted balance and an Essence total.");
                savedEssence = savedPreparation.CurrentEssence;
                RequireSameRewardDocument(upgraded, store.Get(workspace).Value!);
            }

            await using (var cold = new NativeRewardRuntime(sources, retainedStateDirectory: state,
                retainedRuleSources: true, careerAugmentationPurchases: true, implantCommerce: true))
            {
                cold.Id = workspace;
                await cold.Coordinator.InitializeAsync();
                await AccountStartupTask(cold.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                await cold.Coordinator.SwitchWorkspaceAsync(cold.Coordinator.State.OpenWorkspaces.Single(x => x.Id == workspace));
                var store = new FileWorkspaceStore(state);
                RequireSameRewardDocument(upgraded, store.Get(workspace).Value!);
                var entry = cold.Coordinator.CaptureCareerSocialEntry()
                    ?? throw new InvalidOperationException("Upgraded runner has no saved Career entry after restart.");
                await CheckColdImplantAcknowledgementAsync(cold, entry, upgraded, upgradeReceipt);
                var commerce = cold.Services.GetRequiredService<ICharacterCareerImplantCommerceService>();
                Require(!ReferenceEquals(commerce, originalCommerce), "Restart reused the original commerce service.");
                var lookup = commerce.Lookup(entry.Owner, workspace, upgradeReceipt.Command.Request.OperationId, upgradeReceipt.CommandDigest);
                Require(lookup is { Outcome: CharacterCareerImplantCommerceOutcome.Applied or CharacterCareerImplantCommerceOutcome.Replayed,
                        Receipt: { NeverApplied: false } }
                    && System.Text.Json.JsonSerializer.Serialize(lookup.Receipt) == System.Text.Json.JsonSerializer.Serialize(upgradeReceipt),
                    "Fresh provider lost the exact confirmed upgrade receipt.");
                var purchaseLookup = cold.Services.GetRequiredService<ICharacterAugmentationPurchaseAuthority>()
                    .LookupAugmentation(upgraded.Document.Content, purchaseCommand);
                Require(purchaseLookup.AlreadyApplied && Sr5CareerAugmentationIdentity.Same(purchaseLookup.Receipt, purchaseReceipt),
                    "Upgrade lost the original purchase receipt after restart.");
                var reopened = await cold.Coordinator.LoadCareerAugmentationPurchaseAsync(CancellationToken.None, () => true);
                Require(reopened is { Pending: null, Status: Sr5CareerAugmentationPurchaseStatus.Editing }
                    && reopened.Preparation is { Exact: true } && reopened.Preparation.AvailableNuyen == expectedNuyen
                    && reopened.Preparation.ContentRevision == upgraded.ContentRevision
                    && reopened.Preparation.CurrentEssence == savedEssence,
                    "Fresh Core preparation lost the saved upgraded runner's funds or authoritative Essence total.");
                for (int visit = 0; visit < 2; visit++)
                {
                    var screen = await cold.Coordinator.LoadCareerImplantCommerceAsync(entry, () => true, CancellationToken.None);
                    Require(screen is { Pending: null, Catalog: not null }, screen?.Blocker ?? "Upgraded installed commerce unavailable after restart.");
                    var catalog = screen!.Catalog!;
                    var row = catalog.Rows.Single(r => r.Name == "Cat's Eyes");
                    var saved = store.Get(workspace).Value!;
                    var ware = XElement.Parse(saved.Document.Content).Element("cyberwares")!.Elements("cyberware")
                        .Single(w => w.Element("name")?.Value == "Cat's Eyes");
                    Require(screen.AdmittedOwner == entry.Owner && CareerImplantCommerceModel.Matches(catalog, entry, entry.Owner)
                        && catalog.Binding.ContentRevision == upgraded.ContentRevision
                        && row.InstanceId == purchaseCommand.NewInstanceIds.Single()
                        && Guid.Parse(ware.Element("guid")!.Value) == purchaseCommand.NewInstanceIds.Single()
                        && ware.Element("grade")!.Value == "Alphaware"
                        && cold.Coordinator.State.Progress?.Nuyen == expectedNuyen
                        && cold.Coordinator.State.ContentRevision == upgraded.ContentRevision
                        && cold.Coordinator.State.SavedRevision == upgraded.SavedRevision
                        && cold.Services.GetRequiredService<ISr5CareerAugmentationPurchaseJournal>().ReadWorkspace(workspace).Count == 0
                        && new CareerImplantCommerceJournal(Path.Combine(state, "career-implant-commerce")).Read(entry.Owner, workspace) is null,
                        "Revisiting installed commerce lost the upgraded identity/grade, restored stale funds or recreated an intent.");
                    // A canceled production preview exposes Core's saved implant Essence and hole bookkeeping.
                    var sale = row.Actions.Single(a => a.Id == "sell");
                    Require(CareerImplantCommerceModel.CanReview(row, sale), sale.Blocker ?? "Upgraded implant cannot be reviewed after restart.");
                    var inspection = await cold.Coordinator.PreviewCareerImplantCommerceAsync(screen, row, sale, catalog.RefundDefault, () => true, CancellationToken.None);
                    Require(inspection is { Outcome: CharacterCareerImplantCommerceOutcome.Available, Review: not null },
                        inspection?.Blocker ?? "Fresh Core could not quote the saved upgraded implant.");
                    var inspected = inspection!.Review!.Preview.Quote;
                    Require(inspected.Item.InstanceId == purchaseCommand.NewInstanceIds.Single()
                        && inspected.Item.Snapshot.CurrentGradeName == "Alphaware" && inspected.NuyenBefore == expectedNuyen
                        && inspected.Canonical.Exact && inspected.Canonical.CurrentEssence == upgradeReceipt.Quote!.Canonical.NewEssence
                        && inspected.Canonical.CurrentTotalCost == upgradeReceipt.Quote.Canonical.NewTotalCost
                        && inspected.Item.Snapshot.EssenceHoleRating == upgradeReceipt.Quote.Canonical.NewEssenceHoleRating
                        && inspected.Item.Snapshot.EssenceAntiHoleRating == upgradeReceipt.Quote.Canonical.NewEssenceAntiHoleRating,
                        "Fresh Core lost the upgraded implant's authoritative grade, cost, Essence or hole bookkeeping.");
                    cold.Coordinator.CancelCareerImplantCommerce(inspection.Review);
                    Require(new CareerImplantCommerceJournal(Path.Combine(state, "career-implant-commerce")).Read(entry.Owner, workspace) is null,
                        "Revisiting and canceling an upgraded implant review created an intent.");
                    RequireSameRewardDocument(upgraded, store.Get(workspace).Value!);
                }
            }
            Console.WriteLine($"PASS funded synthetic profile: Standard Cat's Eyes purchase 20000 -> 16000 Nuyen; one confirmed production Alphaware upgrade -> {expectedNuyen} Nuyen, one exact debit, same installed identity, implant Essence .1 -> .08; Core saved Essence {savedEssence?.ToString(CultureInfo.InvariantCulture) ?? "unavailable"}; exact receipts, funds and grade after fresh provider and two read-only revisits.");
        }
        finally { Directory.Delete(state, true); }
    }

    private enum AugmentationInterruption { AfterIntent, AfterIntentWithoutProof, LegacyIntent, AfterCommit, RejectedBeforeWrite }

    private static async Task QualifyInterruptedAugmentationPurchasesAsync(
        IssuedPageUiContext ui, string sources, string xml)
    {
        foreach (var interruption in Enum.GetValues<AugmentationInterruption>())
        {
            string state = Directory.CreateTempSubdirectory("chummer-augmentation-interruption-").FullName;
            try
            {
                CharacterWorkspaceId workspace = default;
                Sr5CareerAugmentationPurchaseSnapshot reviewed = null!;
                CharacterAugmentationPurchaseCommand command = null!;
                decimal delta = 0;
                long originalRevision = 0;
                string originalXml = "";
                var owners = new ControlledLinkedOwner();
                bool beforeDispatch = interruption is AugmentationInterruption.AfterIntent or AugmentationInterruption.AfterIntentWithoutProof or AugmentationInterruption.LegacyIntent;
                InterruptedAugmentationStore faulted = null!;
                await using (var runtime = new NativeRewardRuntime(sources, linkedOwners: owners,
                    retainedStateDirectory: state, retainedRuleSources: true, careerAugmentationPurchases: true,
                    augmentationStoreDecorator: inner => faulted = new(inner,
                        hideCommittedWrite: interruption == AugmentationInterruption.AfterCommit,
                        beforeCommit: interruption == AugmentationInterruption.RejectedBeforeWrite ? expected =>
                        {
                            // An independent writer wins the revision before the real Core commit.
                            // Core, not a test result/MarkRejected call, must reject our stale purchase.
                            var runner = XElement.Parse(expected.Document.Content);
                            runner.SetElementValue("name", "Owned runner changed by another writer");
                            var replacement = expected.Document with
                            { State = expected.Document.State with { Payload = runner.ToString(SaveOptions.DisableFormatting) } };
                            Require(new FileWorkspaceStore(state).ReplaceWorkspaceDocumentAndCheckpoint(
                                expected.WorkspaceId, expected.ContentRevision, replacement).Success,
                                "The independent fixture writer did not win the revision.");
                        } : null),
                    augmentationJournalDecorator: inner => beforeDispatch
                        ? new InterruptedAugmentationJournal(inner, interruption == AugmentationInterruption.LegacyIntent) : inner))
                {
                    await runtime.Coordinator.InitializeAsync();
                    await runtime.LoadRunnerAsync(xml);
                    workspace = runtime.Id;
                    await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == workspace));
                    var saved = new FileWorkspaceStore(state).Get(workspace).Value!;
                    originalRevision = saved.ContentRevision;
                    originalXml = saved.Document.Content;
                    var draft = await runtime.Coordinator.LoadCareerAugmentationPurchaseAsync(
                        CancellationToken.None, () => true, CharacterAugmentationKind.Cyberware);
                    var selection = Sr5CareerAugmentationSelection.ForSource(draft.Preparation!.Entries.Single(e => e.Name == "Simrig"));
                    draft = await runtime.Coordinator.SelectCareerAugmentationPurchaseAsync(draft, selection, () => true, CancellationToken.None);
                    reviewed = await runtime.Coordinator.ReviewCareerAugmentationPurchaseAsync(draft, () => true, CancellationToken.None);
                    Require(reviewed.CanConfirm && reviewed.Quote!.NuyenDelta < 0, "Interrupted fixture purchase is not a real spend.");
                    command = reviewed.Command!;
                    delta = reviewed.Quote!.NuyenDelta;
                    if (beforeDispatch)
                    {
                        bool interrupted = false;
                        try { await runtime.Coordinator.ConfirmCareerAugmentationPurchaseAsync(reviewed, () => true, CancellationToken.None); }
                        catch (IOException) { interrupted = true; }
                        Require(interrupted && faulted.CommitCalls == 0, "Intent interruption reached the workspace commit.");
                    }
                    else
                    {
                        var result = await runtime.Coordinator.ConfirmCareerAugmentationPurchaseAsync(reviewed, () => true, CancellationToken.None);
                        var expected = interruption == AugmentationInterruption.AfterCommit
                            ? Sr5CareerAugmentationPurchaseStatus.Pending : Sr5CareerAugmentationPurchaseStatus.NotApplied;
                        Require(result.Status == expected && faulted.CommitCalls == 1,
                            "Lost reply/stale read or real pre-write rejection was misclassified.");
                    }
                    var pending = runtime.Services.GetRequiredService<ISr5CareerAugmentationPurchaseJournal>().ReadWorkspace(workspace).Single();
                    Require(pending.WorkspaceIncarnationId == (interruption == AugmentationInterruption.LegacyIntent ? null : saved.LocalHistory!.IncarnationId),
                        "Private purchase recovery changed the workspace incarnation.");
                    Require(Sr5CareerAugmentationIdentity.Same(pending.Command, command)
                        && (pending.Rejection is not null) == (interruption == AugmentationInterruption.RejectedBeforeWrite),
                        "Confirmation lost the original intent or invented a terminal rejection.");
                }

                // New coordinator, service, owner admission, journal and workspace store; no issued
                // snapshot or cached write result survives. Fault decorators never fabricate receipts.
                InterruptedAugmentationStore recoveryStore = null!;
                await using (var cold = new NativeRewardRuntime(sources, linkedOwners: new ControlledLinkedOwner(),
                    retainedStateDirectory: state, retainedRuleSources: true, careerAugmentationPurchases: true,
                    augmentationStoreDecorator: inner => recoveryStore = new(inner,
                        allowResolution: interruption != AugmentationInterruption.AfterIntentWithoutProof)))
                {
                    cold.Id = workspace;
                    await cold.Coordinator.InitializeAsync();
                    await cold.Coordinator.SwitchWorkspaceAsync(cold.Coordinator.State.OpenWorkspaces.Single(x => x.Id == workspace));
                    var beforeRecovery = new FileWorkspaceStore(state).Get(workspace).Value!;
                    var expectedStatus = interruption switch
                    {
                        AugmentationInterruption.AfterCommit => Sr5CareerAugmentationPurchaseStatus.Applied,
                        AugmentationInterruption.RejectedBeforeWrite or AugmentationInterruption.AfterIntent => Sr5CareerAugmentationPurchaseStatus.NotApplied,
                        _ => Sr5CareerAugmentationPurchaseStatus.Pending
                    };
                    Sr5CareerAugmentationPurchaseSnapshot recovered = null!;
                    foreach (var kind in new[] { CharacterAugmentationKind.Cyberware, CharacterAugmentationKind.Bioware })
                    {
                        recovered = await cold.Coordinator.LoadCareerAugmentationPurchaseAsync(CancellationToken.None, () => true, kind);
                        Require(recovered.Status == expectedStatus && !recovered.CanConfirm
                            && Sr5CareerAugmentationIdentity.Same(recovered.Pending!.Command, command),
                            "Cold recovery changed the intent or inferred an unproved outcome.");
                    }
                    bool oldConfirmRefused = false;
                    try { await cold.Coordinator.ConfirmCareerAugmentationPurchaseAsync(reviewed, () => true, CancellationToken.None); }
                    catch (InvalidOperationException) { oldConfirmRefused = true; }
                    Require(oldConfirmRefused && recoveryStore.CommitCalls == 0, "Cold recovery resubmitted an old confirmation.");
                    RequireSameRewardDocument(beforeRecovery, new FileWorkspaceStore(state).Get(workspace).Value!);
                    RequireAugmentationEconomy(beforeRecovery.Document.Content, command, delta,
                        interruption == AugmentationInterruption.AfterCommit);
                    Require(beforeRecovery.ContentRevision == originalRevision + (beforeDispatch ? 0 : 1)
                        && beforeRecovery.SavedRevision == beforeRecovery.ContentRevision, "Interruption changed the saved revision accounting.");

                    if (interruption == AugmentationInterruption.RejectedBeforeWrite)
                    {
                        // A candidate receipt with neither applied flag is a contradictory reply,
                        // not negative proof. Even an established journal rejection cannot hide it.
                        var authority = cold.Services.GetRequiredService<ICharacterAugmentationPurchaseAuthority>();
                        var candidate = authority.MaterializeAugmentation(originalXml, originalRevision, command);
                        Require(candidate.Applied && candidate.Receipt is not null, "Ambiguous candidate fixture was not materialized.");
                        var admission = cold.Services.GetRequiredService<CareerCommerceOwnerAdmission>();
                        Require(admission.TryEnter(cold.Coordinator.State.DisplayOwnerContext!.Value, workspace, out var lease),
                            "Ambiguous lookup fixture owner lease refused.");
                        using (lease)
                        {
                            var ambiguous = new Sr5CareerAugmentationPurchaseService(
                                new CandidateReceiptAugmentationLookup(authority, candidate.Receipt!),
                                cold.Services.GetRequiredService<ISr5CareerAugmentationWorkspaceStore>(),
                                cold.Services.GetRequiredService<ISr5CareerAugmentationPurchaseJournal>(),
                                cold.Services.GetRequiredService<ISr5CareerAugmentationOwnerContext>()).Load(workspace);
                            Require(ambiguous.Status == Sr5CareerAugmentationPurchaseStatus.Pending && !ambiguous.CanAcknowledge,
                                "Contradictory receipt was converted into terminal non-application.");
                        }
                        RequireSameRewardDocument(beforeRecovery, new FileWorkspaceStore(state).Get(workspace).Value!);
                    }
                    if (interruption is AugmentationInterruption.AfterIntentWithoutProof or AugmentationInterruption.LegacyIntent)
                    {
                        Require(beforeRecovery.Document.Content == originalXml && !recovered.CanAcknowledge,
                            "Matching stale state was treated as proof that no late write could occur.");
                        bool acknowledgeRefused = false;
                        try { await cold.Coordinator.AcknowledgeCareerAugmentationPurchaseAsync(recovered, () => true, CancellationToken.None); }
                        catch (InvalidOperationException) { acknowledgeRefused = true; }
                        Require(acknowledgeRefused && cold.Services.GetRequiredService<ISr5CareerAugmentationPurchaseJournal>()
                            .ReadWorkspace(workspace).Single().Rejection is null, "Ambiguous recovery cleared or rejected the intent.");

                        // Model an original dispatch delayed outside the foreground coordinator.
                        // This independent store can still commit after identical, receipt-free cold
                        // reads. Recovery must not itself issue this call or manufacture NotApplied.
                        var authority = cold.Services.GetRequiredService<ICharacterAugmentationPurchaseAuthority>();
                        var late = await Task.Run(() => new FileWorkspaceStore(state).CommitAugmentationPurchase(
                            Chummer.Contracts.Owners.OwnerScope.LocalSingleUser, workspace, command, authority));
                        Require(!late.RejectedBeforeWrite, "Late original dispatch fixture did not commit.");
                        await cold.Shell.InitializeAsync(default);
                        await cold.Presenter.LoadAsync(workspace, default);
                        await cold.Coordinator.SwitchWorkspaceAsync(cold.Coordinator.State.OpenWorkspaces.Single(x => x.Id == workspace));
                        recovered = await cold.Coordinator.LoadCareerAugmentationPurchaseAsync(
                            CancellationToken.None, () => true, CharacterAugmentationKind.Cyberware);
                        Require(recovered.HasAppliedReceipt && Sr5CareerAugmentationIdentity.Same(recovered.Receipt!.Command, command),
                            "Late original write did not recover its exact local receipt.");
                    }
                    bool charged = interruption is AugmentationInterruption.AfterCommit or AugmentationInterruption.AfterIntentWithoutProof or AugmentationInterruption.LegacyIntent;
                    if (charged)
                    {
                        Require(recovered.HasAppliedReceipt && recovered.Receipt!.NuyenDelta == delta
                            && recovered.Receipt.ExpenseId == command.NewExpenseId
                            && recovered.Receipt.InstanceIds.SequenceEqual(command.NewInstanceIds)
                            && Sr5CareerAugmentationIdentity.Same(recovered.Receipt.Command, command),
                            "Cold receipt lost command identity or accounting.");
                        var overview = cold.Coordinator.State;
                        var receipt = recovered.Receipt!;
                        var otherWorkspace = overview.ActiveWorkspace! with { Id = new CharacterWorkspaceId("other-receipt-workspace") };
                        Require(Sr5CareerAugmentationPurchasePage.SavedNuyen(recovered, overview) == 100000m + delta,
                            "Exact saved receipt did not expose its already loaded balance.");
                        Require(Sr5CareerAugmentationPurchasePage.SavedNuyen(recovered,
                            overview with { Progress = overview.Progress! with { Nuyen = 0m } }) == 0m,
                            "An authoritative zero balance was treated as missing.");
                        foreach (var unavailable in new[]
                        {
                            overview with { Progress = null },
                            overview with { DisplayOwnerContext = null },
                            overview with { WorkspaceId = otherWorkspace.Id },
                            overview with { Session = overview.Session with { ActiveWorkspaceId = otherWorkspace.Id, OpenWorkspaces = [otherWorkspace] } },
                            overview with { Session = overview.Session with { OwnerContext = null } },
                            overview with { Rules = overview.Rules! with { GameEdition = "SR6" } },
                            overview with { Profile = overview.Profile! with { Created = false } },
                            overview with { IsBusy = true },
                            overview with { Error = "Owned receipt refresh failure." }
                        })
                            Require(Sr5CareerAugmentationPurchasePage.SavedNuyen(recovered, unavailable) is null,
                                "Missing, unrelated, or failed overview supplied a saved balance.");
                        foreach (var unavailable in new[]
                        {
                            recovered with { Receipt = null },
                            recovered with { Status = Sr5CareerAugmentationPurchaseStatus.Pending },
                            recovered with { Status = Sr5CareerAugmentationPurchaseStatus.NotApplied },
                            recovered with { ContentRevision = recovered.ContentRevision + 1, SavedRevision = recovered.SavedRevision + 1 },
                            recovered with { Receipt = receipt with { NewContentRevision = receipt.NewContentRevision - 1 },
                                ContentRevision = recovered.ContentRevision - 1, SavedRevision = recovered.SavedRevision - 1 },
                            recovered with { Receipt = receipt with { NewContentRevision = receipt.NewContentRevision + 1 },
                                ContentRevision = recovered.ContentRevision + 1, SavedRevision = recovered.SavedRevision + 1 },
                            recovered with { Receipt = receipt with { Binding = receipt.Binding with { OwnerId = "other-receipt-owner" } } },
                            recovered with { Receipt = receipt with { Binding = receipt.Binding with { WorkspaceId = "other-receipt-workspace" } } },
                            recovered with { Pending = recovered.Pending! with { WasTrustedLocalSingleUser = !recovered.Pending!.WasTrustedLocalSingleUser } }
                        })
                            Require(Sr5CareerAugmentationPurchasePage.SavedNuyen(unavailable, overview) is null,
                                "Uncertain, stale, later, or foreign receipt borrowed the overview balance.");
                    }
                    var resolved = new FileWorkspaceStore(state).Get(workspace).Value!;
                    RequireAugmentationEconomy(resolved.Document.Content, command, delta, charged);
                    Require(resolved.ContentRevision == originalRevision + (interruption == AugmentationInterruption.AfterIntent ? 0 : 1) && resolved.SavedRevision == resolved.ContentRevision,
                        "Resolution saved more than the one purchase or competing edit.");

                    var (page, window) = await OpenAdapsinShopAsync(ui, cold);
                    try
                    {
                        Require(AdapsinControl<Button>(page, "acknowledge").IsEnabled,
                            "An established terminal outcome lost its native acknowledgement.");
                        if (charged)
                        {
                            Require(AdapsinMetric(page, "Available nuyen") == 100000m + delta
                                && !IssuedElements(page).OfType<Label>().Any(l => l.Text == "Essence after"),
                                "Cold receipt hid the saved balance or invented an Essence total.");
                        }
                        else
                            Require(!IssuedElements(page).OfType<Label>().Any(l => l.Text is "Available nuyen" or "Essence after"),
                                "Unapplied recovery showed saved purchase totals.");
                        await AdapsinClickAsync(ui, page, "acknowledge");
                        Require(cold.Services.GetRequiredService<ISr5CareerAugmentationPurchaseJournal>().ReadWorkspace(workspace).Count == 0,
                            "Native acknowledgement did not clear the resolved original intent.");
                        RequireSameRewardDocument(resolved, new FileWorkspaceStore(state).Get(workspace).Value!);
                        Require(recoveryStore.CommitCalls == 0, "Recovery or acknowledgement submitted another purchase.");
                        if (interruption == AugmentationInterruption.AfterIntent)
                        {
                            // Even after the acknowledgement removes the phone journal,
                            // an independent late dispatcher must never spend this command.
                            var reopened = new FileWorkspaceStore(state);
                            var authority = cold.Services.GetRequiredService<ICharacterAugmentationPurchaseAuthority>();
                            var refused = reopened.CommitAugmentationPurchase(
                                Chummer.Contracts.Owners.OwnerScope.LocalSingleUser, workspace, command, authority);
                            Require(refused.RejectedBeforeWrite, "An acknowledged cancellation lost its write exclusion.");
                            RequireSameRewardDocument(beforeRecovery, reopened.Get(workspace).Value!);
                            var next = await cold.Coordinator.LoadCareerAugmentationPurchaseAsync(
                                CancellationToken.None, () => true, CharacterAugmentationKind.Cyberware);
                            next = await cold.Coordinator.SelectCareerAugmentationPurchaseAsync(next,
                                Sr5CareerAugmentationSelection.ForSource(next.Preparation!.Entries.Single(e => e.Name == "Simrig")), () => true, CancellationToken.None);
                            Require(next.Pending is null && next.CanReview, "Cancelled purchase still blocks a new review.");
                        }
                    }
                    finally { IssuedPageLifecycle(page, "OnDisappearing"); window.Page = null; }
                }
            }
            finally { Directory.Delete(state, true); }
        }
        Console.WriteLine("PASS augmentation interruption: interrupted intent resolved without charge; old stores retain unknown intents; late writes fenced or recovered; exact saved receipt; real rejection acknowledged; no recovery commits.");
    }

    private static void RequireAugmentationEconomy(string xml, CharacterAugmentationPurchaseCommand command, decimal delta, bool applied)
    {
        var runner = XElement.Parse(xml);
        var wares = runner.Element("cyberwares")!.Elements("cyberware").ToArray();
        Require(decimal.Parse(runner.Element("nuyen")!.Value, CultureInfo.InvariantCulture) == 100000m + (applied ? delta : 0)
            && wares.Length == (applied ? command.NewInstanceIds.Count : 0)
            && runner.Element("expenses")!.Elements().Count() == (applied ? 1 : 0),
            "Interrupted purchase lost exact funds, implant count or expense count.");
        if (applied) Require(wares.Select(w => Guid.Parse(w.Element("guid")!.Value)).Order()
            .SequenceEqual(command.NewInstanceIds.Order()), "Recovered purchase changed implant identities.");
    }

    private sealed class InterruptedAugmentationJournal(ISr5CareerAugmentationPurchaseJournal inner, bool legacy) : ISr5CareerAugmentationPurchaseJournal
    {
        public Sr5CareerAugmentationPending? Read(Sr5CareerAugmentationOwner owner, CharacterWorkspaceId workspace) => inner.Read(owner, workspace);
        public IReadOnlyList<Sr5CareerAugmentationPending> ReadWorkspace(CharacterWorkspaceId workspace) => inner.ReadWorkspace(workspace);
        public void Create(Sr5CareerAugmentationPending pending)
        {
            if (legacy)
            {
                pending = pending with { WorkspaceIncarnationId = null };
                Require(!System.Text.Json.JsonSerializer.Serialize(pending).Contains("WorkspaceIncarnationId", StringComparison.Ordinal),
                    "Legacy recovery record shape changed.");
            }
            inner.Create(pending); // Real fsync/rename/readback; stop before the service can dispatch.
            throw new IOException("Fixture interruption after durable purchase intent.");
        }
        public void MarkRejected(Sr5CareerAugmentationPending expected, string reason) => inner.MarkRejected(expected, reason);
        public void ClearResolved(Sr5CareerAugmentationPending expected) => inner.ClearResolved(expected);
    }

    private sealed class CandidateReceiptAugmentationLookup(ICharacterAugmentationPurchaseAuthority inner,
        CharacterAugmentationPurchaseReceipt candidate) : ICharacterAugmentationPurchaseAuthority
    {
        public CharacterAugmentationPurchasePreparation PrepareAugmentation(string xml, long revision, CharacterAugmentationKind kind)
            => inner.PrepareAugmentation(xml, revision, kind);
        public CharacterAugmentationPurchaseQuote QuoteAugmentation(CharacterAugmentationPurchasePreparation preparation,
            CharacterAugmentationPurchaseSelection selection) => inner.QuoteAugmentation(preparation, selection);
        public CharacterAugmentationPurchaseResult MaterializeAugmentation(string xml, long revision, CharacterAugmentationPurchaseCommand command)
            => inner.MaterializeAugmentation(xml, revision, command);
        public CharacterAugmentationPurchaseResult LookupAugmentation(string xml, CharacterAugmentationPurchaseCommand command)
            => inner.LookupAugmentation(xml, command) with { Receipt = candidate };
        public CharacterAugmentationPurchaseResult LookupAugmentation(string xml, CharacterAugmentationPurchaseBinding binding)
            => inner.LookupAugmentation(xml, binding) with { Receipt = candidate };
    }

    private sealed class InterruptedAugmentationStore(ISr5CareerAugmentationWorkspaceStore inner,
        bool hideCommittedWrite = false, Action<Sr5CareerCyberwareWorkspaceSnapshot>? beforeCommit = null,
        bool allowResolution = true) : ISr5CareerAugmentationWorkspaceStore
    {
        public bool TryFinalizeUnappliedAugmentation(Sr5CareerCyberwareWorkspaceSnapshot expected,
            CharacterAugmentationPurchaseCommand command, ICharacterAugmentationPurchaseAuthority authority)
            => allowResolution && inner.TryFinalizeUnappliedAugmentation(expected, command, authority);

        private Sr5CareerCyberwareWorkspaceSnapshot? _stale;
        internal int CommitCalls { get; private set; }
        public Sr5CareerCyberwareWorkspaceSnapshot? Read(CharacterWorkspaceId workspaceId) => _stale ?? inner.Read(workspaceId);
        public CharacterAugmentationPurchaseCommitResult CommitAugmentation(Sr5CareerCyberwareWorkspaceSnapshot expected,
            CharacterAugmentationPurchaseCommand command, ICharacterAugmentationPurchaseAuthority authority, CancellationToken cancellationToken = default)
        {
            CommitCalls++;
            beforeCommit?.Invoke(expected);
            var result = inner.CommitAugmentation(expected, command, authority, cancellationToken);
            if (hideCommittedWrite)
            {
                Require(!result.RejectedBeforeWrite, "Lost-reply fixture failed to commit through Core.");
                _stale = expected;
                throw new IOException("Fixture lost the saved commit reply and retained an earlier read.");
            }
            return result;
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
        typedReview = await runtime.Coordinator.SelectCareerAugmentationPurchaseAsync(typedReview,
            Sr5CareerAugmentationSelection.ForSource(typedReview.Preparation!.Entries.Single(e => e.Name == "Simrig")), () => true, CancellationToken.None);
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
        runtime.Settings.Set(foreignKey, string.Empty);
        Require(Admitted(() => service.PurchaseBlocker(workspace, ordinary: false)) is not null
            && Admitted(() => service.PurchaseBlocker(workspace, ordinary: true)) is not null
            && runtime.Settings.Get(foreignKey, "missing") == string.Empty
            && store.Get(workspace).Value!.Document.Content == before.Document.Content,
            "An unreadable foreign purchase must block both lanes and preserve the original bytes.");
        runtime.Settings.Remove(foreignKey); // Fixture cleanup, never a recovery action.

        var draft = await runtime.Coordinator.LoadCareerAugmentationPurchaseAsync(CancellationToken.None, () => true, CharacterAugmentationKind.Cyberware);
        draft = await runtime.Coordinator.SelectCareerAugmentationPurchaseAsync(draft,
            Sr5CareerAugmentationSelection.ForSource(draft.Preparation!.Entries.Single(e => e.Name == "Simrig")), () => true, CancellationToken.None);
        var review = await runtime.Coordinator.ReviewCareerAugmentationPurchaseAsync(draft, () => true, CancellationToken.None);
        var pending = new Sr5CareerAugmentationPending(review.Command!, owner.IsLocalSingleUser)
        { WorkspaceIncarnationId = store.Get(workspace).Value!.LocalHistory!.IncarnationId };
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
                && !recovery.CanConfirm && recovery.CanAcknowledge
                && recovery.Status == Sr5CareerAugmentationPurchaseStatus.NotApplied, "Kind switch lost the sealed non-purchase.");
        }
        owners.Set(new Chummer.Contracts.Owners.OwnerScope("other-implant-owner"));
        Require(Admitted(() => service.PurchaseBlocker(workspace, ordinary: true)) is not null
            && Admitted(() => service.PurchaseBlocker(workspace, ordinary: false)) is not null, "Owner switch lost typed pending spend.");
        owners.Set(Chummer.Contracts.Owners.OwnerScope.LocalSingleUser);
        var coldJournal = new Sr5CareerAugmentationPurchaseJournal(Path.Combine(runtime.StateDirectory, "career-bioware-purchases"));
        var coldService = new Sr5CareerAugmentationPurchaseService(authority,
            runtime.Services.GetRequiredService<ISr5CareerAugmentationWorkspaceStore>(), coldJournal,
            runtime.Services.GetRequiredService<ISr5CareerAugmentationOwnerContext>());
        var cancelled = Admitted(() => coldService.Load(workspace, CharacterAugmentationKind.Bioware));
        Require(cancelled.Status == Sr5CareerAugmentationPurchaseStatus.NotApplied && cancelled.CanAcknowledge,
            "Fresh service did not recover the final decision.");
        Admitted(() => coldService.Acknowledge(cancelled, CharacterAugmentationKind.Cyberware));
        Require(journal.ReadWorkspace(workspace).Count == 0, "Resolution blocked the same runner's ordinary purchase.");
        RequireSameRewardDocument(before, store.Get(workspace).Value!);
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
        // A later save must preserve both ledger entries without arming another debit or a stale refund.
        var start = await runtime.Coordinator.LoadCareerCyberwarePurchaseAsync(CancellationToken.None, () => true);
        var simrig = start.Preparation!.Entries.Single(e => e.Name == "Simrig");
        var selectedSimrig = runtime.Coordinator.UpdateCareerCyberwarePurchaseSelection(start,
            Sr5CareerCyberwarePurchaseSelectionModel.ForSource(simrig));
        var reviewSimrig = runtime.Coordinator.ReviewCareerCyberwarePurchase(selectedSimrig);
        var purchasedSimrig = await runtime.Coordinator.RunOrdinaryCyberwarePurchaseAsync(reviewSimrig);
        Require(purchasedSimrig.CanUndo, "The original purchase was not reversible.");
        var state = runtime.Coordinator.State;
        Require(await runtime.Coordinator.ApplyCharacterNotesEditAsync(new(workspace, state.ContentRevision,
                "After the Simrig purchase", string.Empty, string.Empty) { OriginalOwner = state.DisplayOwnerContext }),
            "The later Notes save was refused.");
        var later = store.Get(workspace).Value!;
        Require(later.ContentRevision == purchasedSimrig.Checkpoint!.Receipt!.ContentRevision + 1
            && later.SavedRevision == later.ContentRevision, "The Notes save did not advance one revision.");
        var retained = await runtime.Coordinator.LoadCareerCyberwarePurchaseAsync(CancellationToken.None, () => true);
        Require(retained.IsUndoExpired && !retained.CanUndo && !retained.CanConfirm && retained.CanReopen
            && retained.Checkpoint!.Receipt == purchasedSimrig.Checkpoint.Receipt,
            "The later Notes save must retain the verified receipt with Undo expired.");
        var historyPage = new Sr5CareerCyberwarePurchasePage(runtime.Coordinator);
        var historyWindow = new Window(historyPage);
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(historyPage, "OnAppearing")));
        for (int tick = 0; tick < 3000 && !IssuedElements(historyPage).Any(e => e.AutomationId == "career-cyberware-purchase-receipt"); tick++)
        { await Task.Delay(10); await ui.DrainDispatchedAsyncVoidAsync(); }
        var buttons = IssuedElements(historyPage).OfType<Button>().ToArray();
        Require(!buttons.Single(b => b.AutomationId == "career-cyberware-purchase-undo").IsEnabled
            && buttons.Single(b => b.AutomationId == "career-cyberware-purchase-reopen").IsEnabled,
            "The historical receipt must allow a new purchase and disable Undo.");
        IssuedPageLifecycle(historyPage, "OnDisappearing");
        historyWindow.Page = null;
        var editing = await runtime.Coordinator.RunOrdinaryCyberwarePurchaseAsync(retained, reopen: true);
        Require(editing.CanEditSelection && !editing.HasAppliedReceipt && !editing.CanUndo && !editing.CanConfirm,
            "Closing the historical receipt must return to editing without a pending confirmation.");
        RequireSameRewardDocument(later, store.Get(workspace).Value!);
        Console.WriteLine("PASS ordinary cyberware after Notes: retained receipt, Undo disabled, explicit new draft, saved runner unchanged.");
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
