using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Real page handlers, production native adapter, canonical source admissions and file store.
    // Reopening below replaces the managed service graph; it is not an OS/device restart.
    internal static async Task RunCareerMagicCorePersistenceAsync(string contentRoot)
    {
        if (!Path.IsPathFullyQualified(contentRoot) || !Directory.Exists(Path.Combine(contentRoot, "data")))
            throw new ArgumentException("Supply the explicit sealed Chummer directory containing data/.", nameof(contentRoot));
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            int passed = 0;
            foreach (var (name, initiation, beforeDispatch) in new[]
            {
                ("CareerMagic.Core.PowerPurchase.Persistence", false, false),
                ("CareerMagic.Core.Initiation.Persistence", true, false),
                ("CareerMagic.Core.Initiation.IntentBeforeDispatch.Persistence", true, true)
            })
            {
                // Retain evidence on success/failure; neither graph owns deletion of this directory.
                string directory = Directory.CreateTempSubdirectory("chummer-career-magic-core-").FullName;
                Console.WriteLine($"RUN {name} state={directory}");
                try
                {
                    if (beforeDispatch)
                        await RunMagicCoreInitiationBeforeDispatchAsync(contentRoot, directory, ui);
                    else
                        await RunMagicCorePersistenceCaseAsync(contentRoot, directory, ui, initiation);
                    passed++;
                    Console.WriteLine("PASS " + name);
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine($"FAIL {name}: {error.GetType().Name}: {error.Message}; state={directory}");
                    throw;
                }
            }
            Require(passed == 3, "Career Magic Core persistence did not execute all three cases.");
            Console.WriteLine("PASS CareerMagic.Core.Persistence 3/3");
            foreach (var (adjustment, drift) in new[]
            {
                ("group", "none"), ("ordeal", "none"), ("schooling", "none"),
                ("group", "owner"), ("group", "owner-aba"), ("group", "revision"), ("group", "runner")
            })
                await RunMagicCoreBlockedAdjustmentAsync(contentRoot, ui, adjustment, drift);
            await RunMagicCoreBlockedAdjustmentAsync(contentRoot, ui, "schooling", "none", technomancer: true);
        });
    }

    internal static async Task RunCareerDeferredEchoCorePersistenceAsync(string contentRoot)
    {
        if (!Path.IsPathFullyQualified(contentRoot) || !Directory.Exists(Path.Combine(contentRoot, "data")))
            throw new ArgumentException("Supply an explicit sealed Chummer directory containing data/.", nameof(contentRoot));
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            string directory = Directory.CreateTempSubdirectory("chummer-career-deferred-echo-").FullName;
            Console.WriteLine($"RUN CareerMagic.Core.DeferredEcho.Persistence state={directory}");
            try
            {
                await RunMagicCoreDeferredEchoAsync(contentRoot, directory, ui);
                Directory.Delete(directory, recursive: true);
                Console.WriteLine("PASS CareerMagic.Core.DeferredEcho.Persistence");
            }
            catch (Exception error)
            {
                Console.Error.WriteLine($"FAIL CareerMagic.Core.DeferredEcho.Persistence: {error.Message}; state={directory}");
                throw;
            }
        });
    }

    private static async Task RunMagicCoreDeferredEchoAsync(string contentRoot, string directory, IssuedPageUiContext ui)
    {
        CharacterWorkspaceId id;
        OwnerContextStamp originalOwner;
        CharacterCareerInitiationPlan gradePlan, echoPlan;
        CharacterCareerInitiationEntry gradeReceipt, echoReceipt;
        WorkspaceStoredDocument committed;
        var owners = new ControlledLinkedOwner();
        await using (var first = new NativeRewardRuntime(contentRoot, linkedOwners: owners, retainedStateDirectory: directory))
        {
            await first.Coordinator.InitializeAsync();
            await AccountStartupTask(first.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await first.LoadRunnerAsync(MagicCoreTechnomancerRunner(contentRoot));
            id = first.Id;
            originalOwner = owners.Capture();
            using var services = MagicCoreServices(first, owners);
            var adapter = services.GetRequiredService<ICareerMagicTransactions>();
            var before = MagicCoreSaved(first, owners);
            // Earn the empty grade through the production adapter, with Core's actual price and receipt.
            var gradeQuote = adapter.QuoteInitiation(originalOwner, id, new(Guid.Empty)
                { Mode = CharacterCareerInitiationMode.GradeOnly })
                ?? throw new InvalidOperationException("SETUP: no real Submersion quote.");
            Require(gradeQuote.CanApply && gradeQuote.Family == CharacterCareerInitiationFamily.Resonance
                && gradeQuote.CurrentGrade == 0 && gradeQuote.NextGrade == 1 && gradeQuote.KarmaCost > 0
                && gradeQuote.NuyenCost == 0 && before.ContentRevision == 1 && before.SavedRevision == 1,
                "SETUP: grade-only Submersion was not admitted: " + string.Join(";", gradeQuote.Blockers));
            gradePlan = new(Guid.NewGuid(), gradeQuote, new DateTime(2026, 12, 19));
            var earned = adapter.CommitInitiation(originalOwner, gradePlan);
            Require(earned.Outcome == CharacterCareerInitiationOutcome.Applied && earned.Entry is not null,
                "SETUP: real grade-only purchase failed: " + JsonSerializer.Serialize(earned));
            gradeReceipt = earned.Entry!;
            var graded = MagicCoreSaved(first, owners);
            var gradedRoot = XElement.Parse(graded.Document.Content);
            Require(graded.ContentRevision == gradePlan.TargetWorkspaceRevision && graded.SavedRevision == graded.ContentRevision
                && MagicCoreNumber(graded, "submersiongrade") == 1
                && MagicCoreNumber(graded, "karma") == MagicCoreNumber(before, "karma") - gradeQuote.KarmaCost
                && MagicCoreNumber(graded, "nuyen") == MagicCoreNumber(before, "nuyen")
                && !gradedRoot.Element("metamagics")!.HasElements && gradeReceipt.BenefitId == Guid.Empty
                && Guid.Parse(gradedRoot.Element("initiationgrades")!.Elements().Single().Element("guid")!.Value) == gradeReceipt.GradeId
                && Guid.Parse(gradedRoot.Element("expenses")!.Elements().Single().Element("guid")!.Value) == gradeReceipt.KarmaExpenseId
                && CharacterCareerInitiationRules.Same(graded.Document.AuxiliaryState.CharacterCareerInitiationTransactions!.Single(), gradeReceipt),
                "SETUP: grade-only purchase did not save exactly one paid grade without an Echo.");
            await first.Presenter.LoadAsync(id, default);

            var navigation = new NavigationPage(new ContentPage());
            var page = new CareerMagicPage(first.Coordinator);
            await navigation.PushAsync(page, animated: false);
            using var alerts = new IssuedPageAlerts(page, new Window(navigation));
            await alerts.PreflightAsync();
            try
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                await MagicCoreClickAsync(page, ui, "career-magic-initiation");
                await MagicCorePickAsync(page, ui, "career-submersion-mode", 2);
                var deferred = MagicCoreField<CharacterCareerInitiationQuote>(page, "_initiation");
                var grades = deferred.SubmersionGrades!.ToArray();
                Require(deferred.Selection.Mode == CharacterCareerInitiationMode.DeferredBenefit
                    && deferred.Selection.TargetGradeId is null && deferred.Selection.BenefitSourceId == Guid.Empty
                    && grades.Single() is { FirstBenefitPending: true, Blockers.Count: 0 }
                    && grades[0].GradeId == gradeReceipt.GradeId && !MagicCoreHas(page, "career-magic-review-initiation"),
                    "Deferred Echo defaulted a selection or lost the eligible saved grade.");
                await MagicCorePickAsync(page, ui, "career-submersion-grade", 0);
                var choices = MagicCoreField<CharacterCareerInitiationQuote>(page, "_initiation").Benefits
                    .Where(x => x.Kind == CharacterCareerInitiationBenefitKind.Echo).OrderBy(x => x.Blockers.Count > 0).ToArray();
                var context = first.Services.GetRequiredService<ICharacterSourceDataResolver>().TryCreateContext(graded.Document.Content)
                    as ICharacterCareerInitiationSourceContext
                    ?? throw new InvalidOperationException("SETUP: no canonical Echo source context.");
                Require(context.TryResolveCareerInitiationSources(out var sources) && sources?.Echoes is not null,
                    "SETUP: complete Echo sources unavailable.");
                var sourceId = Guid.Parse("4550fe9d-e5da-4b01-8115-14f7a0dfab1c"); // SR5 Firewall Upgrade
                var source = sources!.Echoes!.Single(x => Guid.Parse(XElement.Parse(x.Xml).Element("id")!.Value) == sourceId);
                var echo = choices.Single(x => x.SourceId == sourceId);
                Require(source.Enabled && echo.Blockers.Count == 0
                    && XNode.DeepEquals(XElement.Parse(echo.SourceXml), XElement.Parse(source.Xml)),
                    "SETUP: stock Firewall Echo is not source-admitted: " + string.Join(";", echo.Blockers));
                await MagicCorePickAsync(page, ui, "career-magic-benefit", Array.IndexOf(choices, echo));
                var selected = MagicCoreField<CharacterCareerInitiationQuote>(page, "_initiation");
                Require(selected.CanApply && selected.Selection == new CharacterCareerInitiationSelection(sourceId)
                    { Mode = CharacterCareerInitiationMode.DeferredBenefit, TargetGradeId = gradeReceipt.GradeId }
                    && selected.CurrentGrade == 1 && selected.NextGrade == 1 && selected.KarmaCost == 0 && selected.NuyenCost == 0,
                    "Deferred Echo did not quote the selected grade and source without another charge: " + string.Join(";", selected.Blockers));
                await MagicCoreClickAsync(page, ui, "career-magic-review-initiation");
                echoPlan = MagicCoreField<CareerMagicReview>(page, "_review").Initiation
                    ?? throw new InvalidOperationException("Actual Echo review issued no initiation plan.");
                Require(CharacterCareerInitiationRules.Same(echoPlan.Quote, selected), "Echo review changed the selected quote.");
                MagicCoreSameSaved(graded, MagicCoreSaved(first, owners), "Echo selection/review wrote the runner");
                await MagicCoreClickAsync(page, ui, "career-magic-confirm");
                Require(MagicCoreField<CareerMagicResolution>(page, "_resolution").Status == CareerMagicStatus.Saved
                    && MagicCoreHas(page, "career-magic-forward"), "Actual deferred Echo confirmation did not save: " + MinimalVisibleText(page));
                committed = MagicCoreSaved(first, owners);
                var root = XElement.Parse(committed.Document.Content);
                var ledger = committed.Document.AuxiliaryState.CharacterCareerInitiationTransactions!;
                echoReceipt = ledger.Single(x => x.Plan.TransactionId == echoPlan.TransactionId);
                var owned = root.Element("metamagics")!.Elements().Single();
                Require(committed.ContentRevision == echoPlan.TargetWorkspaceRevision && committed.SavedRevision == committed.ContentRevision
                    && MagicCoreNumber(committed, "submersiongrade") == 1 && MagicCoreNumber(committed, "karma") == MagicCoreNumber(graded, "karma")
                    && MagicCoreNumber(committed, "nuyen") == MagicCoreNumber(graded, "nuyen")
                    && XNode.DeepEquals(root.Element("initiationgrades"), gradedRoot.Element("initiationgrades"))
                    && XNode.DeepEquals(root.Element("expenses"), gradedRoot.Element("expenses"))
                    && Guid.Parse(owned.Element("sourceid")!.Value) == sourceId && Guid.Parse(owned.Element("guid")!.Value) == echoReceipt.BenefitId
                    && owned.Element("grade")!.Value == "1" && owned.Element("improvementsource")!.Value == "Echo"
                    && echoReceipt.GradeId == gradeReceipt.GradeId && echoReceipt.KarmaExpenseId == Guid.Empty && echoReceipt.NuyenExpenseId is null
                    && ledger.Count == 2 && CharacterCareerInitiationRules.Same(ledger[0], gradeReceipt)
                    && CharacterCareerInitiationTransaction.IsValidLedger(id, committed.ContentRevision, ledger),
                    "Deferred Echo changed the paid grade/balances/expenses or failed to save exactly one chosen Echo and receipt.");
                Require(CharacterCareerInitiationRules.Same(services.GetRequiredService<CareerMagicPendingStore>()
                    .Read(originalOwner, id)?.Initiation, echoPlan) && owners.ActiveLeases == 0,
                    "Saved Echo lost its original recovery plan or retained an owner lease.");
                // Leave the saved intent for recovery after disposing this entire managed graph.
            }
            finally { IssuedPageLifecycle(page, "OnDisappearing"); }
        }

        var freshOwners = new ControlledLinkedOwner();
        await using var fresh = new NativeRewardRuntime(contentRoot, linkedOwners: freshOwners, retainedStateDirectory: directory);
        await fresh.Coordinator.InitializeAsync();
        await AccountStartupTask(fresh.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        fresh.Id = id;
        await fresh.Presenter.LoadAsync(id, default);
        using var reopened = MagicCoreServices(fresh, freshOwners);
        var freshAdapter = reopened.GetRequiredService<ICareerMagicTransactions>();
        var owner = freshOwners.Capture();
        Require(owner.AuthorityInstanceId != originalOwner.AuthorityInstanceId, "SETUP: reused the old owner authority.");
        MagicCoreSameSaved(committed, MagicCoreSaved(fresh, freshOwners), "Graph reconstruction changed the saved Echo");
        var freshNavigation = new NavigationPage(new ContentPage());
        var freshPage = new CareerMagicPage(fresh.Coordinator);
        await freshNavigation.PushAsync(freshPage, animated: false);
        using var freshAlerts = new IssuedPageAlerts(freshPage, new Window(freshNavigation));
        await freshAlerts.PreflightAsync();
        try
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(freshPage, "OnAppearing")));
            await MagicCoreClickAsync(freshPage, ui, "career-magic-recover");
            var resolution = MagicCoreField<CareerMagicResolution>(freshPage, "_resolution");
            Require(resolution.Status == CareerMagicStatus.Saved && resolution.Pending.Operation == echoPlan.TransactionId
                && CharacterCareerInitiationRules.Same(resolution.Pending.Initiation, echoPlan),
                "Fresh page did not recover the original deferred Echo operation.");
            foreach (var receipt in new[] { gradeReceipt, echoReceipt })
            {
                var found = freshAdapter.LookupInitiation(owner, receipt.Plan);
                Require(found.Outcome == CharacterCareerInitiationOutcome.Replayed && found.CurrentRevision == committed.ContentRevision
                    && CharacterCareerInitiationRules.Same(found.Entry, receipt), "Fresh adapter lost an original Submersion receipt.");
            }
            var replay = freshAdapter.CommitInitiation(owner, echoPlan);
            Require(replay.Outcome == CharacterCareerInitiationOutcome.Replayed && CharacterCareerInitiationRules.Same(replay.Entry, echoReceipt),
                "Exact deferred Echo retry did not return the original receipt.");
            await MagicCoreClickAsync(freshPage, ui, "career-magic-forward");
            var blocked = freshAdapter.QuoteInitiation(owner, id, echoPlan.Quote.Selection);
            Require(blocked is { CanApply: false } && blocked.Blockers.Contains("submersion_grade_occupied_extra_echo_unsupported")
                && blocked.SubmersionGrades?.Single() is { FirstBenefitPending: false } occupied
                && occupied.GradeId == gradeReceipt.GradeId
                && blocked.Benefits.Single(x => x.SourceId == echoPlan.Quote.Selection.BenefitSourceId).Blockers.Count == 0,
                "The occupied grade admitted another first Echo (or blocked only the repeatable Firewall source).");
            Require(reopened.GetRequiredService<CareerMagicPendingStore>().Read(owner, id) is null && freshOwners.ActiveLeases == 0,
                "Recovered Echo retained its pending intent or owner lease.");
            MagicCoreSameSaved(committed, MagicCoreSaved(fresh, freshOwners), "Recovery/replay/blocked extra Echo changed or charged the runner");
        }
        finally { IssuedPageLifecycle(freshPage, "OnDisappearing"); }
    }

    private static string MagicCoreTechnomancerRunner(string contentRoot)
    {
        var root = XElement.Parse(MagicCoreRunner(contentRoot));
        foreach (var (name, value) in new[] { ("name", "Native Core Career technomancer"), ("adept", "False"), ("magenabled", "False"),
            ("technomancer", "True"), ("resenabled", "True"), ("metatypecategory", "Metahuman"), ("submersiongrade", "0") })
            root.SetElementValue(name, value);
        var human = XDocument.Load(Path.Combine(contentRoot, "data", "metatypes.xml")).Root!.Element("metatypes")!
            .Elements("metatype").Single(x => x.Element("id")!.Value == root.Element("metatypeguid")!.Value);
        root.Element("attributes")!.Elements().Where(x => x.Element("name")!.Value is "MAG" or "MAGAdept").Remove();
        root.Element("attributes")!.Add(new XElement("attribute", new XElement("name", "RES"),
            new XElement("metatypemin", human.Element("resmin")!.Value), new XElement("metatypemax", human.Element("resmax")!.Value),
            new XElement("metatypeaugmax", human.Element("resaug")!.Value),
            new XElement("base", 6 - int.Parse(human.Element("resmin")!.Value, CultureInfo.InvariantCulture)),
            new XElement("karma", 0), new XElement("totalvalue", 6)));
        var talent = XDocument.Load(Path.Combine(contentRoot, "data", "qualities.xml")).Root!.Element("qualities")!
            .Elements("quality").Single(x => x.Element("name")?.Value == "Technomancer");
        Guid talentId = Guid.NewGuid();
        root.Element("qualities")!.Add(new XElement("quality", new XElement("guid", talentId),
            new XElement("sourceid", talent.Element("id")!.Value), new XElement(talent.Element("name")!),
            new XElement(talent.Element("source")!), new XElement(talent.Element("page")!), new XElement("extra", ""),
            new XElement(talent.Element("bonus")!)));
        // Saved stock-talent effects only; the real RES evaluator authenticates these against the supplied sources.
        var template = new XElement(root.Element("improvements")!.Elements().Single());
        template.SetElementValue("addtorating", 0); // As persisted by the SR5 creation projector.
        root.Element("improvements")!.RemoveNodes();
        foreach (var bonus in talent.Element("bonus")!.Elements())
        {
            if (bonus.Name == "addgear") continue; // No gear is needed for this isolated saved RES fixture.
            var (type, target, unique, value, rating, condition) = bonus.Name.LocalName switch
            {
                "enableattribute" => ("Attribute", bonus.Element("name")!.Value, "enableattribute", "0", 0, ""),
                "enabletab" => ("SpecialTab", "Technomancer", "enabletab", "0", 0, ""),
                "unlockskills" => ("SpecialSkills", bonus.Value, "", "0", 1, ""),
                "specificskill" => ("Skill", bonus.Element("name")!.Value, "", bonus.Element("bonus")!.Value, 1, bonus.Element("condition")!.Value),
                _ => throw new InvalidOperationException("SETUP: unsupported stock Technomancer fixture bonus: " + bonus.Name)
            };
            var effect = new XElement(template);
            foreach (var (name, text) in new[] { ("sourcename", talentId.ToString("D")), ("improvementttype", type),
                ("improvedname", target), ("unique", unique), ("val", value), ("condition", condition) })
                effect.SetElementValue(name, text);
            effect.SetElementValue("rating", rating);
            root.Element("improvements")!.Add(effect);
        }
        return root.ToString(SaveOptions.DisableFormatting);
    }

    private static async Task RunMagicCoreBlockedAdjustmentAsync(string contentRoot, IssuedPageUiContext ui,
        string adjustment, string drift, bool technomancer = false)
    {
        // Only this private source copy changes. Quotes, admission and storage use production services.
        string sources = Directory.CreateTempSubdirectory("chummer-magic-discount-sources-").FullName;
        try
        {
            const string profileId = "223a11ff-80e0-428b-89a9-6ef1c243b8b6";
            string data = Directory.CreateDirectory(Path.Combine(sources, "data")).FullName;
            foreach (string file in Directory.GetFiles(Path.Combine(contentRoot, "data"), "*.xml"))
            {
                // The packaged source can be read-only. Create writable copies only in this test's private directory.
                using var input = File.OpenRead(file);
                using var output = new FileStream(Path.Combine(data, Path.GetFileName(file)), FileMode.CreateNew, FileAccess.Write);
                input.CopyTo(output);
            }
            string settingsPath = Path.Combine(data, "settings.xml");
            void Policy(bool enabled)
            {
                var settings = XDocument.Load(settingsPath);
                var profile = settings.Descendants("setting").Single(x => x.Element("id")?.Value == profileId);
                foreach (string id in new[] { "group", "ordeal", "schooling" })
                {
                    profile.SetElementValue("karmamaginitiation" + id + "percent", "0.10");
                    profile.SetElementValue("careerinitiation" + id + "enabled", technomancer || id != adjustment || enabled ? "True" : "False");
                    profile.SetElementValue("careerinitiation" + id + "obligation", id + " fixture obligation");
                }
                profile.SetElementValue("careerinitiationschoolingnuyen", "1234");
                // Keep the generic initiation policy admitted; only the real Submersion rule changes.
                if (technomancer) profile.SetElementValue("allowtechnomancerschooling", enabled ? "True" : "False");
                settings.Save(settingsPath);
            }
            Policy(true);
            var owners = new ControlledLinkedOwner();
            await using var runtime = new NativeRewardRuntime(sources, linkedOwners: owners);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            var runner = XElement.Parse(technomancer ? MagicCoreTechnomancerRunner(sources) : MagicCoreRunner(sources));
            runner.SetElementValue("settings", profileId);
            runner.SetElementValue("groupmember", "True");
            runner.SetElementValue("groupname", "Fixture group");
            await runtime.LoadRunnerAsync(runner.ToString(SaveOptions.DisableFormatting));
            var originalId = runtime.Id;
            var originalOwner = owners.Capture();
            using var services = MagicCoreServices(runtime, owners);
            var tx = new MagicCoreQuoteProbe(services.GetRequiredService<ICareerMagicTransactions>());
            SetMagicDependency(runtime.Coordinator, "_careerMagicTransactions", tx);
            var store = services.GetRequiredService<IWorkspaceStore>();
            WorkspaceStoredDocument Saved()
            {
                var read = originalOwner.Owner.IsLocalSingleUser ? store.Get(originalId) : store.Get(originalOwner.Owner, originalId);
                Require(read.Success && read.Value is not null, "SETUP: original discount runner is unavailable.");
                return read.Value!;
            }
            var before = Saved();
            var navigation = new NavigationPage(new ContentPage());
            var page = new CareerMagicPage(runtime.Coordinator);
            await navigation.PushAsync(page, animated: false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            try
            {
                CheckBox Check(string id) => MinimalVisible(page).OfType<CheckBox>().Single(x => x.AutomationId == id);
                Task Set(CheckBox check, bool value) => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => check.IsChecked = value));
                CharacterCareerInitiationQuote Quote() => MagicCoreField<CharacterCareerInitiationQuote>(page, "_initiation");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                if (technomancer)
                {
                    await MagicCoreClickAsync(page, ui, "career-magic-initiation");
                    await MagicCorePickAsync(page, ui, "career-submersion-mode", 1);
                    Require(Quote().Family == CharacterCareerInitiationFamily.Resonance
                        && Quote().Selection == new CharacterCareerInitiationSelection(Guid.Empty)
                            { Mode = CharacterCareerInitiationMode.GradeOnly }
                        && Quote().CurrentGrade == 0 && Quote().NextGrade == 1 && Quote().KarmaCost > 0
                        && Quote().NuyenCost == 0 && Quote().Adjustments.All(x => !x.Selected),
                        "SETUP: expected an undiscounted Core grade-only Submersion quote.");
                }
                else
                {
                    await MagicCoreChooseInitiationAsync(runtime, before, page, ui);
                    await MagicCoreClickAsync(page, ui, "career-magic-cancel-review");
                }
                int undiscountedCost = Quote().KarmaCost;
                string controlId = "career-magic-adjustment-" + adjustment;
                Require(Check(controlId).IsEnabled, "SETUP: configured discount was unavailable.");
                await Set(Check(controlId), true);
                if (!technomancer || Quote().Obligations.Count > 0)
                    await Set(Check("career-magic-obligations"), true);
                var eligible = Quote();
                Require(eligible.CanApply && eligible.Adjustments.Single(x => x.Id == adjustment) is { Selected: true, Blockers.Count: 0 }
                    && eligible.KarmaCost < undiscountedCost, "SETUP: Core did not admit the selected discount.");
                await MagicCoreClickAsync(page, ui, "career-magic-review-initiation");
                var oldConfirm = MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == "career-magic-confirm");
                await MagicCoreClickAsync(page, ui, "career-magic-cancel-review");

                Policy(false);
                if (technomancer)
                {
                    // Requote through current page controls without clearing the selected Schooling choice.
                    Require(Check("career-magic-adjustment-ordeal").IsEnabled, "SETUP: Submersion task cannot refresh the quote.");
                    await Set(Check("career-magic-adjustment-ordeal"), true);
                    await Set(Check("career-magic-adjustment-ordeal"), false);
                }
                else
                {
                    await Set(Check("career-magic-obligations"), false);
                    await Set(Check("career-magic-obligations"), true);
                }
                var blocked = Quote();
                var blockedCheck = Check(controlId);
                string blocker = technomancer ? "submersion_schooling_disabled" : "initiation_" + adjustment + "_policy_not_admitted";
                var retainedSelection = technomancer ? eligible.Selection with { AcceptObligations = false } : eligible.Selection;
                Require(blocked.Selection == retainedSelection
                    && blocked.Binding == eligible.Binding && blocked.SourceAuthorityDigest != eligible.SourceAuthorityDigest
                    && blocked.Adjustments.Single(x => x.Id == adjustment).Selected
                    && blocked.Adjustments.Single(x => x.Id == adjustment).Blockers.Contains(blocker)
                    && blocked.Blockers.Contains(blocker) && !blocked.CanApply,
                    "SETUP: refreshed Core quote did not retain the now-blocked selected discount.");
                Require(blockedCheck.IsChecked && blockedCheck.IsEnabled,
                    "Selected blocked Magic discount cannot be explicitly cleared.");
                Require(!MagicCoreHas(page, "career-magic-review-initiation") && !MagicCoreHas(page, "career-magic-confirm")
                    && typeof(CareerMagicPage).GetField("_review", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page) is null,
                    "Blocked requote retained review or confirmation.");
                var screen = MagicCoreField<CareerMagicScreen>(page, "_screen");
                Require(await runtime.Coordinator.ReviewCareerInitiationAsync(screen, eligible, () => true, default) is null
                    && await runtime.Coordinator.ReviewCareerInitiationAsync(screen, blocked, () => true, default) is null,
                    "Changed or blocked quote was accepted for review.");
                int staleQuotes = tx.Quotes;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)oldConfirm).SendClicked()));
                Require(tx.Quotes == staleQuotes && tx.Commits == 0, "Stale discount confirmation dispatched a quote or commit.");

                if (drift != "none")
                {
                    if (drift.StartsWith("owner", StringComparison.Ordinal))
                    {
                        owners.Set(new Chummer.Contracts.Owners.OwnerScope("magic-discount-other-owner"));
                        if (drift == "owner-aba") owners.Set(Chummer.Contracts.Owners.OwnerScope.LocalSingleUser);
                    }
                    else if (drift == "revision")
                    {
                        var changed = before.Document with { State = before.Document.State with
                        { Payload = before.Document.Content.Replace("Retain unrelated", "Updated unrelated", StringComparison.Ordinal) } };
                        Require(store.ReplaceWorkspaceDocumentAndCheckpoint(originalId, before.ContentRevision, changed).Success,
                            "SETUP: discount revision drift failed.");
                        await runtime.Presenter.LoadAsync(originalId, default);
                    }
                    else
                    {
                        runner.SetElementValue("name", "Another Career runner");
                        await runtime.LoadRunnerAsync(runner.ToString(SaveOptions.DisableFormatting));
                        await ActivateSavedOwnedRuntimeAsync(runtime, owners, 1);
                        Require(runtime.Id != originalId && runtime.Coordinator.State.WorkspaceId == runtime.Id,
                            "SETUP: runner did not switch.");
                    }
                    Require(!runtime.Coordinator.IsCareerMagicScreenCurrent(screen), "SETUP: retained discount screen is current.");
                    before = Saved();
                }
                int quotes = tx.Quotes;
                await Set(blockedCheck, false);
                if (drift == "none")
                {
                    var cleared = Quote();
                    Require(tx.Quotes == quotes + 1 && cleared.Selection == blocked.Selection with
                        { Group = false, Ordeal = false, Schooling = false, AcceptObligations = false }
                        && cleared.Adjustments.Single(x => x.Id == adjustment) is { Selected: false }
                        && !cleared.Blockers.Contains(blocker) && cleared.KarmaCost == undiscountedCost
                        && cleared.NuyenCost == 0 && (technomancer || !cleared.CanApply),
                        "Clearing did not refresh Core cost and reset obligation acceptance.");
                    var disabled = Check(controlId);
                    Require(!disabled.IsChecked && !disabled.IsEnabled, "Blocked unselected discount remained selectable.");
                    quotes = tx.Quotes;
                    await Set(disabled, true); // Managed control can raise an event even when disabled.
                    await Set(blockedCheck, true); // Retained rendered control must also be rejected.
                    Require(tx.Quotes == quotes && ReferenceEquals(cleared, Quote()), "Blocked/stale add dispatched a quote.");
                    Require(!disabled.IsChecked && !Check(controlId).IsChecked,
                        "A refused checkbox change still displays the blocked discount.");
                    bool acceptObligations = !technomancer || Quote().Obligations.Count > 0;
                    if (acceptObligations)
                        await Set(Check("career-magic-obligations"), true);
                    Require(tx.Quotes == quotes + (acceptObligations ? 1 : 0)
                        && Quote().CanApply && Quote().KarmaCost == undiscountedCost && Quote().NuyenCost == 0
                        && !Quote().Selection.Schooling && !Check(controlId).IsChecked && !Check(controlId).IsEnabled
                        && MagicCoreHas(page, "career-magic-review-initiation"), "Fresh undiscounted quote was not reviewable.");
                }
                else Require(tx.Quotes == quotes, "Stale owner/revision/runner checkbox dispatched a quote.");
                MagicCoreSameSaved(before, Saved(), "Discount edit or stale confirmation wrote the runner");
                Require(tx.Commits == 0 && services.GetRequiredService<CareerMagicPendingStore>().Read(originalOwner, originalId) is null
                    && owners.ActiveLeases == 0, "Discount edit committed or retained pending intent/owner lease.");
                Console.WriteLine($"PASS CareerMagic.Core.BlockedAdjustment/{(technomancer ? "Submersion/" : "")}{adjustment}/{drift}");
            }
            finally { IssuedPageLifecycle(page, "OnDisappearing"); }
        }
        finally { Directory.Delete(sources, recursive: true); }
    }

    // Transparent dispatch probe: all quotes and transactions still go through the production adapter.
    private sealed class MagicCoreQuoteProbe(ICareerMagicTransactions inner) : ICareerMagicTransactions
    {
        public int Quotes;
        public int Commits;
        public int Reads;
        public Func<CharacterCareerMagicRead, CharacterCareerMagicRead?>? ReadPresentation;
        public CharacterCareerMagicRead? Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
        {
            Reads++;
            var read = inner.Read(owner, workspace);
            return read is not null && ReadPresentation is { } presentation ? presentation(read) : read;
        }
        public CharacterCareerInitiationQuote? QuoteInitiation(OwnerContextStamp owner, CharacterWorkspaceId workspace,
            CharacterCareerInitiationSelection selection) { Quotes++; return inner.QuoteInitiation(owner, workspace, selection); }
        public CharacterCareerPowerReview ReviewPower(OwnerContextStamp owner, CharacterWorkspaceId workspace,
            CharacterCareerPowerCommand command) => inner.ReviewPower(owner, workspace, command);
        public CharacterCareerPowerResult CommitPower(OwnerContextStamp owner, CharacterCareerPowerPlan plan)
        { Commits++; return inner.CommitPower(owner, plan); }
        public CharacterCareerInitiationResult CommitInitiation(OwnerContextStamp owner, CharacterCareerInitiationPlan plan)
        { Commits++; return inner.CommitInitiation(owner, plan); }
        public CharacterCareerPowerResult LookupPower(OwnerContextStamp owner, CharacterCareerPowerPlan plan) => inner.LookupPower(owner, plan);
        public CharacterCareerInitiationResult LookupInitiation(OwnerContextStamp owner, CharacterCareerInitiationPlan plan) => inner.LookupInitiation(owner, plan);
    }

    private sealed record MagicCoreExpected(CharacterCareerPowerPlan? Power,
        CharacterCareerInitiationPlan? Initiation, WorkspaceDocument Document,
        decimal RemainingPoints, int Karma, int Grade)
    {
        public Guid Operation => Power?.Command.TransactionId ?? Initiation!.TransactionId;
        public long Revision => Power?.TargetWorkspaceRevision ?? Initiation!.TargetWorkspaceRevision;
    }

    private static async Task RunMagicCoreInitiationBeforeDispatchAsync(string contentRoot, string directory,
        IssuedPageUiContext ui)
    {
        CharacterWorkspaceId id;
        OwnerContextStamp originalOwner;
        WorkspaceStoredDocument before;
        CareerMagicPending pending;
        string journalPath;
        byte[] journalBytes;
        var firstOwners = new ControlledLinkedOwner();
        firstOwners.Set(new Chummer.Contracts.Owners.OwnerScope("career-magic-pending-owner"));
        await using (var first = new NativeRewardRuntime(contentRoot, linkedOwners: firstOwners,
            retainedStateDirectory: directory))
        {
            await first.Coordinator.InitializeAsync();
            await AccountStartupTask(first.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await first.LoadRunnerAsync(MagicCoreRunner(contentRoot));
            id = first.Id;
            originalOwner = firstOwners.Capture();
            before = MagicCoreSaved(first, firstOwners);
            using var services = MagicCoreServices(first, firstOwners);
            var adapter = services.GetRequiredService<ICareerMagicTransactions>();
            var journal = services.GetRequiredService<CareerMagicPendingStore>();
            var navigation = new NavigationPage(new ContentPage());
            var page = new CareerMagicPage(first.Coordinator);
            await navigation.PushAsync(page, animated: false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            try
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                await MagicCoreChooseInitiationAsync(first, before, page, ui);
                var review = MagicCoreField<CareerMagicReview>(page, "_review");
                Require(review.Power is null && review.Initiation is not null && MagicCoreHas(page, "career-magic-confirm"),
                    "SETUP: real initiation preview did not issue a confirmable plan.");
                // Stop at ConfirmCareerMagicAsync's durable-intent boundary, before any dispatch.
                // Recreate the graph below instead of confirming or manufacturing a commit failure.
                pending = new(originalOwner, review.Power, review.Initiation);
                journal.Create(pending);
                journalPath = Path.Combine(directory, "career-magic",
                    CharacterCareerInitiationRules.Hash(originalOwner.Owner.NormalizedValue + "\0" + id.Value) + ".json");
                journalBytes = File.ReadAllBytes(journalPath);
                Require(CharacterCareerInitiationRules.Same(pending, journal.Read(originalOwner, id)),
                    "Durable intent lost the exact reviewed initiation plan before dispatch.");
                MagicCoreAssertUnsentInitiation(before, MagicCoreSaved(first, firstOwners), adapter, originalOwner, pending);
                Require(firstOwners.ActiveLeases == 0, "Pre-dispatch graph retained an owner lease.");
            }
            finally { IssuedPageLifecycle(page, "OnDisappearing"); }
        }

        var freshOwners = new ControlledLinkedOwner();
        freshOwners.Set(originalOwner.Owner);
        var freshOwner = freshOwners.Capture();
        Require(freshOwner.Owner == originalOwner.Owner && !freshOwner.Owner.IsLocalSingleUser
            && freshOwner.AuthorityInstanceId != originalOwner.AuthorityInstanceId,
            "SETUP: reopen must retain the linked owner with a new authority.");
        await using var fresh = new NativeRewardRuntime(contentRoot, linkedOwners: freshOwners,
            retainedStateDirectory: directory);
        await fresh.Coordinator.InitializeAsync();
        await AccountStartupTask(fresh.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        fresh.Id = id;
        await fresh.Presenter.LoadAsync(id, default);
        using var reopenedServices = MagicCoreServices(fresh, freshOwners);
        var reopenedAdapter = reopenedServices.GetRequiredService<ICareerMagicTransactions>();
        var reopenedJournal = reopenedServices.GetRequiredService<CareerMagicPendingStore>();
        Require(fresh.Coordinator.State.WorkspaceId == id && fresh.Coordinator.State.Profile?.Created == true
            && fresh.Coordinator.State.ContentRevision == before.ContentRevision
            && fresh.Coordinator.State.SavedRevision == before.SavedRevision
            && fresh.Coordinator.State.DisplayOwnerContext == freshOwner && fresh.Coordinator.State.Error is null,
            "Fresh graph did not reopen the unchanged saved Career runner.");
        Require(CharacterCareerInitiationRules.Same(pending, reopenedJournal.Read(freshOwner, id))
            && journalBytes.SequenceEqual(File.ReadAllBytes(journalPath)),
            "Fresh graph changed the original unsent initiation intent.");
        MagicCoreAssertUnsentInitiation(before, MagicCoreSaved(fresh, freshOwners), reopenedAdapter, freshOwner, pending);

        var freshNavigation = new NavigationPage(new ContentPage());
        var freshPage = new CareerMagicPage(fresh.Coordinator);
        await freshNavigation.PushAsync(freshPage, animated: false);
        var freshWindow = new Window(freshNavigation);
        using var freshAlerts = new IssuedPageAlerts(freshPage, freshWindow);
        await freshAlerts.PreflightAsync();
        try
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(freshPage, "OnAppearing")));
            Require(MagicCoreHas(freshPage, "career-magic-recover") && !MagicCoreHas(freshPage, "career-magic-forward")
                && !MagicCoreHas(freshPage, "career-magic-power") && !MagicCoreHas(freshPage, "career-magic-initiation")
                && !MagicCoreHas(freshPage, "career-magic-confirm"),
                "Unsent initiation did not require explicit Check result before offering new choices.");
            await MagicCoreClickAsync(freshPage, ui, "career-magic-recover");
            var resolution = MagicCoreField<CareerMagicResolution>(freshPage, "_resolution");
            Require(resolution.Status == CareerMagicStatus.NotApplied
                && CharacterCareerInitiationRules.Same(resolution.Pending, pending)
                && MagicCoreHas(freshPage, "career-magic-forward") && !MagicCoreHas(freshPage, "career-magic-confirm"),
                "Check result did not resolve the matching unsent operation as NotApplied: " + MinimalVisibleText(freshPage));
            Require(CharacterCareerInitiationRules.Same(pending, reopenedJournal.Read(freshOwner, id))
                && journalBytes.SequenceEqual(File.ReadAllBytes(journalPath)),
                "Check result cleared or rewrote the intent before the required refresh.");
            MagicCoreAssertUnsentInitiation(before, MagicCoreSaved(fresh, freshOwners), reopenedAdapter, freshOwner, pending);

            // NotApplied follows Reload choices on this page; only a saved result advances to BuildPage.
            await MagicCoreClickAsync(freshPage, ui, "career-magic-forward");
            Require(freshNavigation.Navigation.NavigationStack.Last() == freshPage
                && MagicCoreHas(freshPage, "career-magic-power") && MagicCoreHas(freshPage, "career-magic-initiation")
                && !MagicCoreHas(freshPage, "career-magic-recover") && !MagicCoreHas(freshPage, "career-magic-confirm")
                && !MagicCoreHas(freshPage, "career-magic-forward")
                && fresh.Coordinator.State.ContentRevision == before.ContentRevision
                && fresh.Coordinator.State.SavedRevision == before.SavedRevision
                && reopenedJournal.Read(freshOwner, id) is null && !File.Exists(journalPath),
                "Reload choices did not refresh in place and release the canonically resolved unsent intent.");
            MagicCoreAssertUnsentInitiation(before, MagicCoreSaved(fresh, freshOwners), reopenedAdapter, freshOwner, pending);
            Require(freshOwners.ActiveLeases == 0, "Unsent recovery graph retained an owner lease.");
        }
        finally { IssuedPageLifecycle(freshPage, "OnDisappearing"); }
    }

    private static void MagicCoreAssertUnsentInitiation(WorkspaceStoredDocument before, WorkspaceStoredDocument saved,
        ICareerMagicTransactions adapter, OwnerContextStamp owner, CareerMagicPending pending)
    {
        MagicCoreSameSaved(before, saved, "Unsent initiation changed the saved runner, revisions or auxiliary state");
        var lookup = adapter.LookupInitiation(owner, pending.Initiation!);
        Require(lookup.Outcome == CharacterCareerInitiationOutcome.NotFound && lookup.Entry is null,
            "Matching canonical lookup found a commitment for an initiation that was never dispatched: " + lookup.Outcome);
        Require(saved.ContentRevision == 1 && saved.SavedRevision == 1
            && MagicCoreNumber(saved, "initiategrade") == 0m && MagicCoreNumber(saved, "karma") == 100m
            && MagicCoreNumber(saved, "nuyen") == 20000m
            && !XElement.Parse(saved.Document.Content).Element("expenses")!.HasElements
            && (saved.Document.AuxiliaryState.CharacterCareerInitiationTransactions?.Count ?? 0) == 0
            && (saved.Document.AuxiliaryState.CharacterCareerPowerTransactions?.Count ?? 0) == 0,
            "Unsent initiation advanced a revision/grade, charged resources or saved a transaction/expense.");
        var catalog = adapter.Read(owner, saved.Id);
        Require(catalog is { Applicable: true, IsAdept: true } && catalog.RemainingPowerPoints == 6m,
            "Unsent initiation changed the canonical remaining power points.");
    }

    private static async Task RunMagicCorePersistenceCaseAsync(string contentRoot, string directory,
        IssuedPageUiContext ui, bool initiation)
    {
        MagicCoreExpected expected;
        WorkspaceStoredDocument committed;
        CharacterWorkspaceId id;
        CareerMagicPending retained;
        string journalPath;
        byte[] journalBytes;
        var firstOwners = new ControlledLinkedOwner();
        OwnerContextStamp originalOwner;

        await using (var first = new NativeRewardRuntime(contentRoot, linkedOwners: firstOwners,
            retainedStateDirectory: directory))
        {
            await first.Coordinator.InitializeAsync();
            await AccountStartupTask(first.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await first.LoadRunnerAsync(MagicCoreRunner(contentRoot));
            id = first.Id;
            originalOwner = firstOwners.Capture();
            using var services = MagicCoreServices(first, firstOwners);
            var adapter = services.GetRequiredService<ICareerMagicTransactions>();
            var journal = services.GetRequiredService<CareerMagicPendingStore>();
            var before = MagicCoreSaved(first, firstOwners);
            Require(before.ContentRevision == 1 && before.SavedRevision == 1
                && (before.Document.AuxiliaryState.CharacterCareerPowerTransactions?.Count ?? 0) == 0
                && (before.Document.AuxiliaryState.CharacterCareerInitiationTransactions?.Count ?? 0) == 0,
                "SETUP: expected an untouched, saved Career fixture with no Magic receipts.");

            var navigation = new NavigationPage(new ContentPage());
            var page = new CareerMagicPage(first.Coordinator);
            await navigation.PushAsync(page, animated: false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            try
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                var catalog = MagicCoreField<CareerMagicScreen>(page, "_screen").Catalog
                    ?? throw new InvalidOperationException("SETUP: real Core returned no awakened catalog.");
                Require(catalog.Applicable && catalog.AllowsOwnerManagedTransactions && catalog.IsAdept
                    && catalog.RemainingPowerPoints == 6m && catalog.OwnedPowers.Count == 0
                    && MagicCoreNumber(before, "karma") == 100m && MagicCoreNumber(before, "initiategrade") == 0m,
                    "SETUP: canonical awakened fixture must admit 6 PP, 100 Karma, grade 0: "
                        + string.Join(";", catalog.Blockers));
                Require(catalog.Binding.OwnerId == originalOwner.Owner.NormalizedValue
                    && catalog.Binding.WorkspaceId == id.Value
                    && catalog.Binding.OwnerAuthorityInstanceId == originalOwner.AuthorityInstanceId
                    && catalog.Binding.OwnerTransitionRevision == originalOwner.TransitionRevision
                    && catalog.Binding.WorkspaceRevision == before.ContentRevision
                    && catalog.Binding.SavedRevision == before.SavedRevision
                    && catalog.Binding.CharacterDigest == CharacterCareerPowerTransaction.Hash(before.Document.Content)
                    && catalog.Binding.AuxiliaryDigest == before.Document.AuxiliaryStateDigest,
                    "SETUP: Core catalog is not bound to this exact saved runner and live owner.");

                if (initiation)
                    await MagicCoreChooseInitiationAsync(first, before, page, ui);
                else
                    await MagicCoreChoosePowerAsync(first, before, catalog, page, ui);
                Require(MagicCoreHas(page, "career-magic-confirm"),
                    "Actual review handler did not issue confirmation: " + MinimalVisibleText(page));
                var review = MagicCoreField<CareerMagicReview>(page, "_review");
                Require(initiation ? review.Initiation is not null && review.Power is null
                    : review.Power is not null && review.Initiation is null, "Review issued the wrong transaction kind.");
                expected = MagicCoreBuildExpected(services, firstOwners, before, catalog, review);
                MagicCoreSameSaved(before, MagicCoreSaved(first, firstOwners), "Selection/review/admission wrote the runner");

                await MagicCoreClickAsync(page, ui, "career-magic-confirm");
                // A silent handler exception, denial or unknown result is a failure, never a skipped assertion.
                Require(MagicCoreHas(page, "career-magic-forward") && !MagicCoreHas(page, "career-magic-confirm"),
                    "Actual confirm handler did not resolve a saved result: " + MinimalVisibleText(page)
                        + "; canonical lookup=" + MagicCoreLookupDiagnostic(adapter, originalOwner, expected));
                Require(MagicCoreField<CareerMagicResolution>(page, "_resolution").Status == CareerMagicStatus.Saved,
                    "Confirm resolved something other than the original saved transaction.");
                committed = MagicCoreSaved(first, firstOwners);
                MagicCoreAssertCommitted(expected, committed, adapter, originalOwner);
                MagicCoreAssertUnrelated(before.Document, committed.Document, initiation);
                MagicCoreAssertLookup(adapter, originalOwner, expected);
                retained = journal.Read(originalOwner, id)
                    ?? throw new InvalidOperationException("Saved result lost its recovery intent before refresh.");
                Require(retained.Operation == expected.Operation && retained.TargetRevision == expected.Revision
                    && CharacterCareerInitiationRules.Same(retained.Power, expected.Power)
                    && CharacterCareerInitiationRules.Same(retained.Initiation, expected.Initiation),
                    "Recovery intent did not retain the exact reviewed plan and operation.");
                journalPath = Path.Combine(directory, "career-magic",
                    CharacterCareerInitiationRules.Hash(originalOwner.Owner.NormalizedValue + "\0" + id.Value) + ".json");
                journalBytes = File.ReadAllBytes(journalPath);
                Require(firstOwners.ActiveLeases == 0, "First graph retained an owner lease.");
                // Deliberately leave the normal saved-but-not-yet-forwarded intent for the next graph.
            }
            finally { IssuedPageLifecycle(page, "OnDisappearing"); }
        }

        var freshOwners = new ControlledLinkedOwner();
        Require(freshOwners.Capture().AuthorityInstanceId != originalOwner.AuthorityInstanceId,
            "SETUP: fresh graph reused the old owner authority.");
        await using var fresh = new NativeRewardRuntime(contentRoot, linkedOwners: freshOwners,
            retainedStateDirectory: directory);
        await fresh.Coordinator.InitializeAsync();
        await AccountStartupTask(fresh.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        fresh.Id = id;
        await fresh.Presenter.LoadAsync(id, default); // Reopen the original workspace; never import it again.
        using var reopenedServices = MagicCoreServices(fresh, freshOwners);
        var reopenedAdapter = reopenedServices.GetRequiredService<ICareerMagicTransactions>();
        var reopenedJournal = reopenedServices.GetRequiredService<CareerMagicPendingStore>();
        Require(fresh.Coordinator.State.WorkspaceId == id && fresh.Coordinator.State.Profile?.Created == true
            && fresh.Coordinator.State.ContentRevision == expected.Revision
            && fresh.Coordinator.State.SavedRevision == expected.Revision
            && fresh.Coordinator.State.DisplayOwnerContext == freshOwners.Capture()
            && fresh.Coordinator.State.Error is null,
            "Fresh coordinator/presenter did not reopen the same saved Career runner.");
        MagicCoreSameSaved(committed, MagicCoreSaved(fresh, freshOwners), "Fresh graph changed saved state");
        Require(CharacterCareerInitiationRules.Same(retained, reopenedJournal.Read(freshOwners.Capture(), id))
            && journalBytes.SequenceEqual(File.ReadAllBytes(journalPath)),
            "Fresh graph changed the original recovery plan or journal bytes.");

        var freshNavigation = new NavigationPage(new ContentPage());
        var freshPage = new CareerMagicPage(fresh.Coordinator);
        await freshNavigation.PushAsync(freshPage, animated: false);
        var freshWindow = new Window(freshNavigation);
        using var freshAlerts = new IssuedPageAlerts(freshPage, freshWindow);
        await freshAlerts.PreflightAsync();
        try
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(freshPage, "OnAppearing")));
            Require(MagicCoreHas(freshPage, "career-magic-recover")
                && !MagicCoreHas(freshPage, "career-magic-power") && !MagicCoreHas(freshPage, "career-magic-confirm"),
                "Fresh page did not retain exclusive recovery of the original operation.");
            await MagicCoreClickAsync(freshPage, ui, "career-magic-recover");
            var resolution = MagicCoreField<CareerMagicResolution>(freshPage, "_resolution");
            Require(resolution.Status == CareerMagicStatus.Saved && resolution.Pending.Operation == expected.Operation
                && MagicCoreHas(freshPage, "career-magic-forward"),
                "Actual recovery handler did not resolve the original canonical receipt: " + MinimalVisibleText(freshPage)
                    + "; canonical lookup=" + MagicCoreLookupDiagnostic(reopenedAdapter, freshOwners.Capture(), expected));
            MagicCoreAssertLookup(reopenedAdapter, freshOwners.Capture(), expected);
            Require(journalBytes.SequenceEqual(File.ReadAllBytes(journalPath)), "Read-only recovery rewrote the intent.");
            MagicCoreSameSaved(committed, MagicCoreSaved(fresh, freshOwners), "Recovery charged or rewrote the runner");

            // An exact commit retry through a freshly composed real adapter must only return the old receipt.
            MagicCoreAssertReplay(reopenedAdapter, freshOwners.Capture(), expected);
            MagicCoreSameSaved(committed, MagicCoreSaved(fresh, freshOwners), "Exact replay charged or rewrote the runner");
            await MagicCoreClickAsync(freshPage, ui, "career-magic-forward");
            Require(freshNavigation.Navigation.NavigationStack.Last() is BuildPage
                && !freshNavigation.Navigation.NavigationStack.Contains(freshPage)
                && reopenedJournal.Read(freshOwners.Capture(), id) is null,
                "Saved recovery did not refresh/advance and release its resolved intent.");
            var afterRefresh = MagicCoreSaved(fresh, freshOwners);
            MagicCoreSameSaved(committed, afterRefresh, "Forward refresh changed the runner or auxiliary state");
            MagicCoreAssertCommitted(expected, afterRefresh, reopenedAdapter, freshOwners.Capture());
            Require(freshOwners.ActiveLeases == 0, "Fresh graph retained an owner lease.");
        }
        finally { IssuedPageLifecycle(freshPage, "OnDisappearing"); }
    }

    private static ServiceProvider MagicCoreServices(NativeRewardRuntime runtime, ControlledLinkedOwner owners)
    {
        var services = new ServiceCollection();
        services.AddSingleton(runtime.Services.GetRequiredService<IWorkspaceStore>());
        services.AddSingleton(runtime.Services.GetRequiredService<ICharacterSourceDataResolver>());
        services.AddSingleton<IOwnerContextAccessor>(owners);
        services.AddAndroidCareerMagic(runtime.StateDirectory);
        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        Require(provider.GetRequiredService<IWorkspaceStore>() is FileWorkspaceStore
            && provider.GetRequiredService<ICharacterCareerMagicReader>() is OwnerBoundCharacterCareerMagicReader
            && provider.GetRequiredService<ICharacterCareerPowerAuthorityResolver>() is CampaignDenyingCareerPowerAuthorityResolver
            && provider.GetRequiredService<ICareerMagicTransactions>() is CareerMagicTransactions,
            "SETUP: Core persistence case requires the real store, reader, authority and native adapter.");
        SetMagicDependency(runtime.Coordinator, "_careerMagicTransactions", provider.GetRequiredService<ICareerMagicTransactions>());
        SetMagicDependency(runtime.Coordinator, "_careerMagicPendingStore", provider.GetRequiredService<CareerMagicPendingStore>());
        return provider;
    }

    private static async Task MagicCoreChoosePowerAsync(NativeRewardRuntime runtime, WorkspaceStoredDocument before,
        CharacterCareerMagicRead catalog, CareerMagicPage page, IssuedPageUiContext ui)
    {
        var context = runtime.Services.GetRequiredService<ICharacterSourceDataResolver>().TryCreateContext(before.Document.Content)
            ?? throw new InvalidOperationException("SETUP: canonical power source context unavailable.");
        Require(context.TryResolveCareerPowerCatalog(out var sources), "SETUP: complete canonical power catalog unavailable.");
        // A deterministic fixture choice from the full effective catalog, not an embedded rule/price table.
        var source = sources.Single(x => x.Name == "Combat Sense");
        Require(Guid.Parse(XElement.Parse(source.RawSourceXml).Element("id")!.Value) == source.SourceId,
            "SETUP: selected source row lost its typed identity.");
        var choices = catalog.Choices.Where(x => x.Targets.Any(t => t.Plan.Quote.HasEnoughPoints)).ToArray();
        int choiceIndex = Array.FindIndex(choices, x => x.ChoiceLabel == ""
            && x.Targets.Any(t => t.Plan.Command.Identity.SourceId == source.SourceId && !t.Plan.Command.ApplyWayDiscount));
        Require(choiceIndex >= 0, "SETUP: full source catalog did not admit Combat Sense: " + string.Join(";", catalog.Blockers));
        await MagicCorePickAsync(page, ui, "career-magic-power", choiceIndex);
        var targets = choices[choiceIndex].Targets.Where(t => t.Plan.Quote.HasEnoughPoints).ToArray();
        int targetIndex = Array.FindIndex(targets, t => t.Plan.Command.PaidRating == 1 && !t.Plan.Command.ApplyWayDiscount);
        Require(targetIndex >= 0, "SETUP: no source-admitted paid rating 1 for Combat Sense.");
        var target = targets[targetIndex].Plan;
        Require(target.Command.Identity.SourceId == source.SourceId && target.Command.Identity.InternalId != Guid.Empty
            && target.Command.Identity.Extra == "" && target.Command.ReadBinding == catalog.Binding
            && target.Quote.Current.PaidRating == 0 && target.Quote.IncrementalCost > 0,
            "SETUP: selected purchase lacks exact source/instance/read binding or a real PP debit.");
        await MagicCorePickAsync(page, ui, "career-magic-rating", targetIndex);
        await MagicCoreClickAsync(page, ui, "career-magic-review-power");
        Require(CharacterCareerInitiationRules.Same(MagicCoreField<CareerMagicReview>(page, "_review").Power, target),
            "Page review changed the admitted power command/quote.");
    }

    private static async Task MagicCoreChooseInitiationAsync(NativeRewardRuntime runtime, WorkspaceStoredDocument before,
        CareerMagicPage page, IssuedPageUiContext ui)
    {
        await MagicCoreClickAsync(page, ui, "career-magic-initiation");
        var initial = MagicCoreField<CharacterCareerInitiationQuote>(page, "_initiation");
        Require(initial.Selection == new CharacterCareerInitiationSelection(Guid.Empty)
            && !MagicCoreHas(page, "career-magic-review-initiation"), "Initiation silently selected a benefit or obligations.");
        var benefits = initial.Benefits.Where(x => x.Blockers.Count == 0).ToArray();
        var selected = benefits.Where(x => x.Kind == CharacterCareerInitiationBenefitKind.PowerPoint)
            .OrderBy(x => x.SourceId).FirstOrDefault()
            ?? throw new InvalidOperationException("SETUP: no allowed PP benefit in full source catalog: "
                + JsonSerializer.Serialize(new { initial.Blockers, Benefits = initial.Benefits
                    .Where(x => x.Kind == CharacterCareerInitiationBenefitKind.PowerPoint)
                    .Select(x => new { x.SourceId, x.Name, x.Blockers }) }));
        var context = runtime.Services.GetRequiredService<ICharacterSourceDataResolver>().TryCreateContext(before.Document.Content)
            as ICharacterCareerInitiationSourceContext
            ?? throw new InvalidOperationException("SETUP: canonical initiation source context unavailable.");
        Require(context.TryResolveCareerInitiationSources(out var sources) && sources is not null,
            "SETUP: complete initiation sources unavailable.");
        var source = sources!.Metamagics.Single(x => Guid.Parse(XElement.Parse(x.Xml).Element("id")!.Value) == selected.SourceId);
        Require(source.Enabled && selected.PowerPoints > 0
            && XNode.DeepEquals(XElement.Parse(source.Xml), XElement.Parse(selected.SourceXml))
            && initial.SourceAuthorityDigest == CharacterCareerInitiationRules.Digest(sources),
            "SETUP: benefit is not bound to the complete admitted source catalog.");
        await MagicCorePickAsync(page, ui, "career-magic-benefit", Array.IndexOf(benefits, selected));
        var unaccepted = MagicCoreField<CharacterCareerInitiationQuote>(page, "_initiation");
        Require(unaccepted.Obligations.Count > 0 && !unaccepted.Selection.AcceptObligations
            && !MagicCoreHas(page, "career-magic-review-initiation"), "Training obligations were absent or implicitly accepted.");
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => MinimalVisible(page).OfType<CheckBox>()
            .Single(x => x.AutomationId == "career-magic-obligations").IsChecked = true));
        var accepted = MagicCoreField<CharacterCareerInitiationQuote>(page, "_initiation");
        Require(accepted.Selection == new CharacterCareerInitiationSelection(selected.SourceId, AcceptObligations: true)
            && accepted.CanApply && accepted.KarmaCost > 0 && accepted.KarmaBefore >= accepted.KarmaCost
            && accepted.Adjustments.All(x => !x.Selected),
            "Explicit benefit/obligations were not admitted: " + string.Join(";", accepted.Blockers));
        await MagicCoreClickAsync(page, ui, "career-magic-review-initiation");
        Require(CharacterCareerInitiationRules.Same(MagicCoreField<CareerMagicReview>(page, "_review").Initiation?.Quote, accepted),
            "Page review changed the admitted initiation quote.");
    }

    private static MagicCoreExpected MagicCoreBuildExpected(ServiceProvider services, ControlledLinkedOwner owners,
        WorkspaceStoredDocument before, CharacterCareerMagicRead catalog, CareerMagicReview review)
    {
        var owner = owners.Capture();
        Require(owners.TryAcquire(owner, out var lease), "SETUP: cannot acquire live owner for canonical expectation.");
        using (lease)
        using (var scope = services.CreateScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<IWorkspaceStore>();
            if (review.Power is { } power)
            {
                var atomic = (ICharacterCareerPowerAtomicCommitCapability)store;
                using var admission = scope.ServiceProvider.GetRequiredService<ICharacterCareerPowerAuthorityResolver>()
                    .OpenDetailed(owner.Owner, before, power.Command, atomic.CareerPowerRuntimeFingerprint, out var blocker);
                Require(admission is not null && admission.IsCurrent()
                    && CharacterCareerInitiationRules.Same(admission.Plan, power), "SETUP: canonical power admission failed: " + blocker);
                Require(CharacterCareerPowerTransaction.TryBuild(owner.Owner, before, power, admission!,
                    atomic.CareerPowerRuntimeFingerprint, out var replacement, out var entry) && replacement is not null && entry is not null,
                    "SETUP: canonical power transaction could not build the admitted expected state.");
                Require(power.Quote.CurrentRemainingPoints == catalog.RemainingPowerPoints
                    && power.Quote.ProposedRemainingPoints == power.Quote.CurrentRemainingPoints - power.Quote.IncrementalCost,
                    "Admitted PP quote does not agree with the before-state.");
                return new(power, null, replacement!, power.Quote.ProposedRemainingPoints,
                    decimal.ToInt32(MagicCoreNumber(before, "karma")), decimal.ToInt32(MagicCoreNumber(before, "initiategrade")));
            }
            var initiation = review.Initiation ?? throw new InvalidOperationException("Missing typed initiation review.");
            var initiationAtomic = (ICharacterCareerInitiationAtomicCommitCapability)store;
            Require(scope.ServiceProvider.GetRequiredService<ICharacterCareerInitiationAuthorityResolver>() is CharacterCareerInitiationAuthorityResolver,
                "SETUP: initiation expectation requires canonical source authority.");
            using var initiationAdmission = scope.ServiceProvider.GetRequiredService<ICharacterCareerInitiationAuthorityResolver>()
                .Open(owner, before, initiation.Quote.Selection, initiationAtomic.CareerInitiationRuntimeFingerprint);
            Require(initiationAdmission is not null && initiationAdmission.IsCurrent()
                && CharacterCareerInitiationRules.Same(initiationAdmission.Quote, initiation.Quote),
                "SETUP: canonical initiation admission differs from the page review.");
            Require(CharacterCareerInitiationTransaction.TryBuild(owner, before, initiation, initiationAdmission!,
                initiationAtomic.CareerInitiationRuntimeFingerprint, out var initiated, out var receipt) && initiated is not null && receipt is not null,
                "SETUP: canonical initiation transaction could not build the admitted expected state.");
            var quote = initiation.Quote;
            Require(quote.KarmaBefore == MagicCoreNumber(before, "karma") && quote.CurrentGrade == MagicCoreNumber(before, "initiategrade")
                && quote.NextGrade == quote.CurrentGrade + 1, "Initiation quote does not agree with the before-state.");
            var benefit = quote.Benefits.Single(x => x.SourceId == quote.Selection.BenefitSourceId);
            return new(null, initiation, initiated!, catalog.RemainingPowerPoints!.Value + benefit.PowerPoints,
                quote.KarmaBefore - quote.KarmaCost, quote.NextGrade);
        }
    }

    private static void MagicCoreAssertCommitted(MagicCoreExpected expected, WorkspaceStoredDocument saved,
        ICareerMagicTransactions adapter, OwnerContextStamp owner)
    {
        Require(saved.ContentRevision == expected.Revision && saved.SavedRevision == expected.Revision
            && saved.Document.Content == expected.Document.Content
            && saved.Document.AuxiliaryStateDigest == expected.Document.AuxiliaryStateDigest
            && CharacterCareerInitiationRules.Same(saved.Document.AuxiliaryState, expected.Document.AuxiliaryState),
            "Saved content/revisions/complete auxiliary state differ from the canonical admitted transaction.");
        Require(MagicCoreNumber(saved, "karma") == expected.Karma && MagicCoreNumber(saved, "initiategrade") == expected.Grade,
            "Saved Karma or initiation grade differs from the admitted quote.");
        var read = adapter.Read(owner, saved.Id);
        Require(read is { Applicable: true, IsAdept: true } && read.RemainingPowerPoints == expected.RemainingPoints,
            "Real Core reread has incorrect PP: " + JsonSerializer.Serialize(new
                { RemainingPowerPoints = read?.RemainingPowerPoints, Blockers = read?.Blockers }));
        var root = XElement.Parse(saved.Document.Content);
        if (expected.Power is { } power)
        {
            var entry = saved.Document.AuxiliaryState.CharacterCareerPowerTransactions!.Single();
            Require(CharacterCareerPowerTransaction.IsValidHistory(saved)
                && entry.Plan.Command.TransactionId == expected.Operation
                && CharacterCareerPowerTransaction.EntryDigest(entry) == entry.EntryDigest
                && CharacterCareerPowerTransaction.Hash(saved.Document.Content) == power.ResultCharacterDigest,
                "Saved power receipt/digest is not the original admitted purchase.");
            var node = root.Element("powers")!.Elements("power").Single();
            Require(Guid.Parse(node.Element("guid")!.Value) == power.Command.Identity.InternalId
                && Guid.Parse(node.Element("sourceid")!.Value) == power.Command.Identity.SourceId
                && read!.OwnedPowers.Single(x => x.SourceId == power.Command.Identity.SourceId).TotalRating == power.Quote.Proposed.TotalRating,
                "Power instance/source/rating identity did not survive persistence.");
        }
        else
        {
            var plan = expected.Initiation!;
            var entry = saved.Document.AuxiliaryState.CharacterCareerInitiationTransactions!.Single();
            Require(CharacterCareerInitiationTransaction.IsValidLedger(saved.Id, saved.ContentRevision,
                    saved.Document.AuxiliaryState.CharacterCareerInitiationTransactions)
                && entry.Plan.TransactionId == expected.Operation
                && CharacterCareerInitiationTransaction.EntryDigest(entry) == entry.EntryDigest
                && CharacterCareerInitiationRules.Hash(saved.Document.Content) == entry.CharacterDigestAfter
                && Guid.Parse(root.Element("initiationgrades")!.Elements().Single().Element("guid")!.Value) == entry.GradeId
                && root.Element("initiationgrades")!.Elements().Single().Element("notes")!.Value == string.Join("\n", plan.Quote.Obligations),
                "Initiation grade/obligation/receipt identity did not survive persistence.");
            var benefit = root.Element("metamagics")!.Elements().Single();
            Require(Guid.Parse(benefit.Element("guid")!.Value) == entry.BenefitId
                && Guid.Parse(benefit.Element("sourceid")!.Value) == plan.Quote.Selection.BenefitSourceId
                && Guid.Parse(root.Element("expenses")!.Elements().Single().Element("guid")!.Value) == entry.KarmaExpenseId
                && MagicCoreNumber(saved, "nuyen") == plan.Quote.NuyenBefore - plan.Quote.NuyenCost,
                "Initiation benefit/expense/source identity or funds differ from the admitted quote.");
        }
    }

    private static void MagicCoreAssertLookup(ICareerMagicTransactions adapter, OwnerContextStamp owner, MagicCoreExpected expected)
    {
        if (expected.Power is { } power)
        {
            var result = adapter.LookupPower(owner, power);
            Require(result.Outcome == CharacterCareerPowerOutcome.Replayed && result.CurrentRevision == expected.Revision
                && CharacterCareerInitiationRules.Same(result.Entry, expected.Document.AuxiliaryState.CharacterCareerPowerTransactions!.Single()),
                "Canonical power receipt lookup failed: " + JsonSerializer.Serialize(new { result.Outcome, result.CurrentRevision, result.Error }));
        }
        else
        {
            var result = adapter.LookupInitiation(owner, expected.Initiation!);
            Require(result.Outcome == CharacterCareerInitiationOutcome.Replayed && result.CurrentRevision == expected.Revision
                && CharacterCareerInitiationRules.Same(result.Entry, expected.Document.AuxiliaryState.CharacterCareerInitiationTransactions!.Single()),
                "Canonical initiation receipt lookup failed: " + JsonSerializer.Serialize(new { result.Outcome, result.CurrentRevision, result.Error }));
        }
    }

    private static void MagicCoreAssertReplay(ICareerMagicTransactions adapter, OwnerContextStamp owner, MagicCoreExpected expected)
    {
        if (expected.Power is { } power)
        {
            var replay = adapter.CommitPower(owner, power);
            Require(replay.Outcome == CharacterCareerPowerOutcome.Replayed && replay.CurrentRevision == expected.Revision
                && CharacterCareerInitiationRules.Same(replay.Entry, expected.Document.AuxiliaryState.CharacterCareerPowerTransactions!.Single()),
                "Fresh-service exact power retry did not replay the original receipt: " + JsonSerializer.Serialize(new { replay.Outcome, replay.CurrentRevision, replay.Error }));
        }
        else
        {
            var replay = adapter.CommitInitiation(owner, expected.Initiation!);
            Require(replay.Outcome == CharacterCareerInitiationOutcome.Replayed && replay.CurrentRevision == expected.Revision
                && CharacterCareerInitiationRules.Same(replay.Entry, expected.Document.AuxiliaryState.CharacterCareerInitiationTransactions!.Single()),
                "Fresh-service exact initiation retry did not replay the original receipt: " + JsonSerializer.Serialize(new { replay.Outcome, replay.CurrentRevision, replay.Error }));
        }
    }

    private static string MagicCoreLookupDiagnostic(ICareerMagicTransactions adapter, OwnerContextStamp owner, MagicCoreExpected expected)
    {
        if (expected.Power is { } power)
        {
            var result = adapter.LookupPower(owner, power);
            return JsonSerializer.Serialize(new { result.Outcome, result.CurrentRevision, result.Error });
        }
        var initiation = adapter.LookupInitiation(owner, expected.Initiation!);
        return JsonSerializer.Serialize(new { initiation.Outcome, initiation.CurrentRevision, initiation.Error });
    }

    private static void MagicCoreAssertUnrelated(WorkspaceDocument before, WorkspaceDocument after, bool initiation)
    {
        string[] changed = initiation ? ["attributes", "initiategrade", "karma", "nuyen", "initiationgrades", "metamagics", "improvements", "expenses"]
            : ["powers", "improvements"];
        string Unchanged(string xml) => string.Concat(XElement.Parse(xml).Elements()
            .Where(x => !changed.Contains(x.Name.LocalName)).Select(x => x.ToString(SaveOptions.DisableFormatting)));
        Require(Unchanged(before.Content) == Unchanged(after.Content), "Magic transaction rewrote unrelated runner elements.");
        if (initiation)
        {
            // Grade may change native caps, but does not buy MAG or change its base/karma/total.
            string MagicValues(string xml) => string.Concat(XElement.Parse(xml).Element("attributes")!.Elements("attribute")
                .SelectMany(x => x.Elements().Where(v => v.Name.LocalName is "name" or "base" or "karma" or "totalvalue"))
                .Select(x => x.ToString(SaveOptions.DisableFormatting)));
            Require(MagicValues(before.Content) == MagicValues(after.Content), "Initiation changed actual attribute ratings.");
        }
    }

    private static WorkspaceStoredDocument MagicCoreSaved(NativeRewardRuntime runtime, ControlledLinkedOwner owners)
    {
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var owner = owners.Capture();
        var read = owner.Owner.IsLocalSingleUser ? store.Get(runtime.Id) : store.Get(owner.Owner, runtime.Id);
        Require(read.Success && read.Value is not null, "Durable workspace read failed: " + read.Outcome + " " + read.Error);
        return read.Value!;
    }

    private static void MagicCoreSameSaved(WorkspaceStoredDocument before, WorkspaceStoredDocument after, string failure)
        => Require(before.Id == after.Id && before.ContentRevision == after.ContentRevision && before.SavedRevision == after.SavedRevision
            && before.Document.Content == after.Document.Content && before.Document.AuxiliaryStateDigest == after.Document.AuxiliaryStateDigest
            && CharacterCareerInitiationRules.Same(before.Document.AuxiliaryState, after.Document.AuxiliaryState), failure + ".");

    private static decimal MagicCoreNumber(WorkspaceStoredDocument saved, string name)
        => decimal.Parse(XElement.Parse(saved.Document.Content).Element(name)!.Value, CultureInfo.InvariantCulture);
    private static T MagicCoreField<T>(CareerMagicPage page, string name) where T : class
        => typeof(CareerMagicPage).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(page) as T
            ?? throw new InvalidOperationException("Actual page has no " + name + ": " + MinimalVisibleText(page));
    private static bool MagicCoreHas(CareerMagicPage page, string id)
        => MinimalVisible(page).OfType<VisualElement>().Any(x => x.AutomationId == id);
    private static Task MagicCoreClickAsync(CareerMagicPage page, IssuedPageUiContext ui, string id)
        => JoinIssuedPageAsync(ui.BeginAsyncVoid(() =>
        {
            var button = MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == id);
            Require(button.IsEnabled, "Actual page disabled " + id + ": " + MinimalVisibleText(page));
            ((IButtonController)button).SendClicked();
        }));
    private static async Task MagicCorePickAsync(CareerMagicPage page, IssuedPageUiContext ui, string id, int index)
    {
        var picker = MinimalVisible(page).OfType<Picker>().Single(x => x.AutomationId == id);
        Require(picker.IsEnabled && index >= 0 && index < picker.Items.Count, "Actual page has no legal selection for " + id);
        // Power pickers are synchronous; initiation requotes asynchronously. Drain either real event path.
        picker.SelectedIndex = index;
        await ui.DrainDispatchedAsyncVoidAsync();
    }

    private static string MagicCoreRunner(string contentRoot)
    {
        // Canonical WorkspaceCharacterCareerPowerTests.Runner + initiation containers and the
        // native enableattribute marker used by Review605/Initiation593 (Munin_Career.chum5).
        // All-source Priority profile stays untouched; Core resolves every price and permission.
        var human = XDocument.Load(Path.Combine(contentRoot, "data", "metatypes.xml")).Root!
            .Element("metatypes")!.Elements("metatype").Single(x => x.Element("name")?.Value == "Human");
        var root = XElement.Parse($"""
            <character><name>Native Core Career adept</name><gameedition>SR5</gameedition>
            <settings>{CharacterCreationBootstrapProfiles.PrioritySettingsProfileId}</settings><buildmethod>Priority</buildmethod>
            <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
            <metatype>Human</metatype><metatypeguid>{human.Element("id")!.Value}</metatypeguid>
            <created>True</created><karma>100</karma><nuyen>20000</nuyen>
            <adept>True</adept><magician>False</magician><magenabled>True</magenabled><initiategrade>0</initiategrade>
            <magsplitadept>0</magsplitadept><adeptpowerpoints>0</adeptpowerpoints>
            <attributes/>
            <powers/><qualities/><initiationgrades/><metamagics/><expenses/><cyberwares/><contacts/>
            <improvements><improvement><unique>enableattribute</unique><target/><improvedname>MAG</improvedname>
            <sourcename>fcdeeb08-1c3a-401e-ac33-662c0acf2318</sourcename><min>0</min><max>0</max><aug>0</aug><augmax>0</augmax>
            <val>0</val><rating>0</rating><exclude/><condition/><improvementttype>Attribute</improvementttype>
            <improvementsource>Quality</improvementsource><custom>False</custom><customname/><customid/><customgroup/>
            <addtorating>False</addtorating><enabled>True</enabled><order>0</order><notes/></improvement></improvements>
            <notes>Retain unrelated Career fixture data exactly.</notes></character>
            """);
        foreach (var (name, value, augmented) in new[] { ("MAG", 6, 6), ("MAGAdept", 3, 6), ("BOD", 3, 10) })
            root.Element("attributes")!.Add(new XElement("attribute", new XElement("name", name),
                new XElement("metatypemin", 1), new XElement("metatypemax", 6), new XElement("metatypeaugmax", augmented),
                new XElement("base", value - 1), new XElement("karma", 0), new XElement("totalvalue", value)));
        return root.ToString(SaveOptions.DisableFormatting);
    }
}
