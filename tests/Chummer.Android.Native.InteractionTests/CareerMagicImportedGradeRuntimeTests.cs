using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Requires a PRIVATE disposable copy of Core's PreparePersistedGradeEnvironment output,
    // before AdvancePersistedGradeEnvironment. Open that already-imported store normally;
    // never reconstruct its receipts, restore an overlay, or install its custom sources.
    // This exercises managed native handlers and production services, not an Android device.
    private sealed record ImportedGradeFixture(CharacterWorkspaceId Workspace, Guid EffectOwner,
        string RemovedSources, CharacterCareerInitiationPlan First, string Character,
        WorkspaceCurrentRuleEnvironmentBinding Binding, Dictionary<string, string> Archives, int AdvanceProcess = 0,
        CharacterCareerInitiationPlan? Second = null);

    private sealed record GradeExpectation(int Pid, Guid Operation, long Revision,
        string PlanDigest, string DocumentDigest, string EnvironmentDigest);

    private static string SavedGradeDigest(WorkspaceStoredDocument saved)
        => CharacterCareerInitiationRules.Digest(new
        {
            saved.Id, saved.ContentRevision, saved.SavedRevision,
            saved.Document.Content, saved.Document.AuxiliaryStateDigest, saved.Document.AuxiliaryState
        });

    private static readonly Guid ImportedGradeMasking = new("505d9fe3-852c-459b-8f9e-3e22c1b91b9a");
    private static readonly Guid ImportedGradeMaskingArt = new("04e9d62d-3e45-45b5-8743-0fc8c74ee69b");

    internal static async Task RunCareerMagicImportedGradeAsync(string contentRoot, string privateCaseDirectory, bool reopen, bool recover)
    {
        if (!Path.IsPathFullyQualified(contentRoot) || !Directory.Exists(Path.Combine(contentRoot, "data")))
            throw new ArgumentException("Supply an explicit sealed Chummer directory containing data/.", nameof(contentRoot));
        if (!Path.IsPathFullyQualified(privateCaseDirectory)
            || !File.Exists(Path.Combine(privateCaseDirectory, "fixture.json"))
            || !File.Exists(Path.Combine(privateCaseDirectory, "imported.closure"))
            || !Directory.Exists(Path.Combine(privateCaseDirectory, "store")))
            throw new ArgumentException("Supply a private disposable pre-purchase Core fixture copy: fixture.json, imported.closure, store/.",
                nameof(privateCaseDirectory));
        var fixture = JsonSerializer.Deserialize<ImportedGradeFixture>(File.ReadAllText(Path.Combine(privateCaseDirectory, "fixture.json")))
            ?? throw new InvalidDataException("The supplied Core fixture metadata is missing.");
        var subject = XElement.Parse(fixture.Character);
        Require(subject.Element("alias")?.Value == "GradeEffects"
            && subject.Element("name")?.Value == "Portable Grade Runner"
            && fixture.Binding.WorkspaceId == fixture.Workspace
            && fixture.First.Quote.NextGrade == 1, "Use only the synthetic imported grade fixture.");
        Require(fixture.AdvanceProcess == 0 && fixture.Second is null && !Directory.Exists(fixture.RemovedSources)
            && !Directory.Exists(Path.Combine(contentRoot, "customdata", "GradeEffectsFixture")),
            "SETUP: use the prepared, unadvanced fixture with its producer sources removed and no installed GradeEffectsFixture.");
        string directory = Path.Combine(privateCaseDirectory, "store");
        var priorCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
        try
        {
            using var ui = new IssuedPageUiContext();
            string record = Path.Combine(privateCaseDirectory, "phone-grade.json");
            if (reopen)
            {
                var expected = JsonSerializer.Deserialize<GradeExpectation>(File.ReadAllText(record))
                    ?? throw new InvalidDataException("Missing original grade expectation.");
                Require(expected.Pid != Environment.ProcessId, "A new process must verify the saved grade.");
                await ui.RunAsync(() => ReopenImportedGradeAsync(contentRoot, directory, fixture, expected, ui));
                Console.WriteLine("PASS CareerMagic.ImportedGrade.Reopen");
                return;
            }
            Require(!File.Exists(record), "This fixture has already been used for a purchase.");
            if (recover)
            {
                await ui.RunAsync(() => RecoverImportedGradeAsync(contentRoot, directory, fixture, ui, record));
                Console.WriteLine("PASS CareerMagic.ImportedGrade.Recover");
                return;
            }
            await ui.RunAsync(() => RunImportedGradeCaseAsync(contentRoot, directory, fixture, ui, record));
            Console.WriteLine("PASS CareerMagic.ImportedGrade.Purchase");
        }
        finally { CultureInfo.CurrentUICulture = priorCulture; }
    }

    private static async Task RunImportedGradeCaseAsync(string contentRoot, string directory,
        ImportedGradeFixture fixture, IssuedPageUiContext ui, string record)
    {
        CharacterCareerInitiationPlan purchased;
        WorkspaceStoredDocument committed;
        WorkspaceCurrentRuleEnvironmentBinding committedEnvironment;
        var owners = new ControlledLinkedOwner();
        var originalOwner = owners.Capture();
        // Match MauiProgram on both launches. Roster labels alone never authorize the purchase.
        await using (var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            retainedStateDirectory: directory, retainedRuleSources: true, localRosterMetadata: true))
        {
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            runtime.Id = fixture.Workspace;
            var before = ImportedGradeSaved(runtime, owners);
            var original = XElement.Parse(before.Document.Content);
            Require(before.Document.Content == fixture.Character && before.ContentRevision == before.SavedRevision
                && MagicCoreNumber(before, "initiategrade") == 1m && MagicCoreNumber(before, "karma") == 87m
                && original.Element("arts")!.Elements().Count() == 1
                && original.Element("metamagics")!.Elements().Count() == 1
                && original.Element("expenses")!.Elements().Count() == 1,
                "SETUP: expected the untouched imported SR5 Magician, one earned Art, Centering, grade 1 and 87 Karma.");
            ImportedGradeAssertEffect(original, fixture.EffectOwner, "1");
            Require(CharacterCareerInitiationRules.Same(fixture.Binding, ImportedGradeEnvironment(directory, fixture.Workspace)),
                "SETUP: supplied store no longer has the fixture's exact imported rule environment.");
            ImportedGradeAssertArchives(fixture, directory);
            await ActivateSavedOwnedRuntimeAsync(runtime, owners, before.ContentRevision);
            using var services = MagicCoreServices(runtime, owners);
            var transactions = services.GetRequiredService<ICareerMagicTransactions>();
            var journal = services.GetRequiredService<CareerMagicPendingStore>();
            var navigation = new NavigationPage(new ContentPage());
            var page = new CareerMagicPage(runtime.Coordinator);
            await navigation.PushAsync(page, animated: false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            try
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                var catalog = MagicCoreField<CareerMagicScreen>(page, "_screen").Catalog;
                Require(catalog is { Applicable: true, AllowsOwnerManagedTransactions: true }
                    && catalog.Binding.OwnerId == originalOwner.Owner.NormalizedValue
                    && catalog.Binding.OwnerAuthorityInstanceId == originalOwner.AuthorityInstanceId
                    && catalog.Binding.OwnerTransitionRevision == originalOwner.TransitionRevision
                    && catalog.Binding.WorkspaceId == fixture.Workspace.Value
                    && catalog.Binding.WorkspaceRevision == before.ContentRevision
                    && catalog.Binding.SavedRevision == before.SavedRevision,
                    "Production Magic reader did not admit the imported owner and workspace.");
                var filesBefore = ImportedGradeFiles(directory);
                await MagicCoreClickAsync(page, ui, "career-magic-initiation");
                var initial = MagicCoreField<CharacterCareerInitiationQuote>(page, "_initiation");
                var arts = initial.Arts?.ToArray()
                    ?? throw new InvalidOperationException("Production quote omitted the imported Art catalog.");
                var earned = arts.Single(x => x.SourceId == fixture.First.Quote.Selection.ArtSourceId);
                Require(earned.ExistingInstanceXml is not null && earned.Blockers.Count == 0
                    && XNode.DeepEquals(XElement.Parse(earned.ExistingInstanceXml), original.Element("arts")!.Elements().Single()),
                    "Production quote did not authenticate the original earned Art.");
                var maskingArt = arts.Single(x => x.SourceId == ImportedGradeMaskingArt);
                Require(maskingArt.Name == "Masking" && maskingArt.ExistingInstanceXml is null && maskingArt.Blockers.Count == 0,
                    "Masking Art is unavailable: " + string.Join(";", maskingArt.Blockers));
                await MagicCorePickAsync(page, ui, "career-magic-art", Array.IndexOf(arts, maskingArt) + 1);
                var artQuote = MagicCoreField<CharacterCareerInitiationQuote>(page, "_initiation");
                Require(artQuote.Selection.ArtSourceId == ImportedGradeMaskingArt && artQuote.Selection.BenefitSourceId == Guid.Empty,
                    "Art picker did not issue a fresh quote requiring an explicit benefit.");
                var benefits = artQuote.Benefits.Where(x => x.Blockers.Count == 0).ToArray();
                Require(benefits.Any(x => x.SourceId == ImportedGradeMasking),
                    "Masking benefit is unavailable after selecting its Art: " + string.Join(";", artQuote.Blockers)
                    + "; " + string.Join(";", artQuote.Benefits.Where(x => x.SourceId == ImportedGradeMasking).SelectMany(x => x.Blockers)));
                await MagicCorePickAsync(page, ui, "career-magic-benefit", Array.FindIndex(benefits, x => x.SourceId == ImportedGradeMasking));
                if (MagicCoreField<CharacterCareerInitiationQuote>(page, "_initiation").Obligations.Count > 0)
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => MinimalVisible(page).OfType<CheckBox>()
                        .Single(x => x.AutomationId == "career-magic-obligations").IsChecked = true));
                var quote = MagicCoreField<CharacterCareerInitiationQuote>(page, "_initiation");
                Require(quote.CanApply && quote.CurrentGrade == 1 && quote.NextGrade == 2 && quote.KarmaBefore == 87
                    && quote.KarmaCost == 16 && quote.NuyenCost == 0 && !quote.Selection.Group && !quote.Selection.Ordeal
                    && !quote.Selection.Schooling && quote.Selection.ArtSourceId == ImportedGradeMaskingArt
                    && quote.Selection.BenefitSourceId == ImportedGradeMasking,
                    "Production quote did not admit paid grade 1 → 2 for 16 Karma: " + string.Join(";", quote.Blockers));
                var update = quote.RecompiledMetamagics?.Single()
                    ?? throw new InvalidOperationException("Production quote omitted the owned Centering effect update.");
                Require(update.InstanceId == fixture.EffectOwner && update.SourceId == fixture.First.Quote.Selection.BenefitSourceId
                    && XNode.DeepEquals(XElement.Parse(update.InstanceXml), original.Element("metamagics")!.Elements().Single())
                    && XElement.Parse(update.SourceXml).Element("name")?.Value == "Centering (grade-effects fixture)"
                    && XElement.Parse(update.EffectsBefore.Single()).Element("val")?.Value == "1"
                    && XElement.Parse(update.EffectsAfter.Single()).Element("val")?.Value == "2",
                    "Production quote lost the retained custom source, original acquisition instance, or +1 → +2 effect.");
                await MagicCoreClickAsync(page, ui, "career-magic-review-initiation");
                var canceled = MagicCoreField<CareerMagicReview>(page, "_review").Initiation!;
                ImportedGradeAssertPreview(page);
                Require(CharacterCareerInitiationRules.Same(canceled.Quote, quote), "Page review changed the authoritative quote.");
                MagicCoreSameSaved(before, ImportedGradeSaved(runtime, owners), "Preview wrote the imported runner");
                await MagicCoreClickAsync(page, ui, "career-magic-cancel-review");
                Require(!MagicCoreHas(page, "career-magic-confirm") && MagicCoreHas(page, "career-magic-review-initiation")
                    && journal.Read(originalOwner, fixture.Workspace) is null
                    && transactions.LookupInitiation(originalOwner, canceled).Outcome == CharacterCareerInitiationOutcome.NotFound,
                    "Cancel left a submitted purchase or a pending confirmation.");
                MagicCoreSameSaved(before, ImportedGradeSaved(runtime, owners), "Cancel changed grade, Karma, receipts or effects");
                Require(CharacterCareerInitiationRules.Same(filesBefore, ImportedGradeFiles(directory)),
                    "Preview/cancel changed durable store or retained rule-source bytes.");

                await MagicCoreClickAsync(page, ui, "career-magic-review-initiation");
                ImportedGradeAssertPreview(page);
                purchased = MagicCoreField<CareerMagicReview>(page, "_review").Initiation!;
                Require(purchased.TransactionId != canceled.TransactionId && CharacterCareerInitiationRules.Same(purchased.Quote, quote),
                    "Re-review did not issue a new operation for the unchanged authoritative choice.");
                await ImportedGradeActionAsync(page, ui, "career-magic-confirm");
                var receipt = transactions.LookupInitiation(originalOwner, purchased);
                Require(MagicCoreHas(page, "career-magic-forward")
                    && MagicCoreField<CareerMagicResolution>(page, "_resolution").Status == CareerMagicStatus.Saved
                    && receipt.Outcome == CharacterCareerInitiationOutcome.Replayed && receipt.Entry is not null
                    && CharacterCareerInitiationRules.Same(receipt.Entry.Plan, purchased),
                    $"Ordinary confirm did not save the purchase. Core returned {receipt.Outcome}.");
                Require(ImportedGradeEffectText(page).Contains("Perception modifier: +2.")
                    && !ImportedGradeEffectText(page).Any(x => x.Contains('→')),
                    "Verified saved page did not show the committed owned effect.");
                committed = ImportedGradeSaved(runtime, owners);
                ImportedGradeAssertPurchased(fixture, purchased, committed);
                committedEnvironment = ImportedGradeEnvironment(directory, fixture.Workspace);
                ImportedGradeAssertEnvironment(fixture.Binding, committedEnvironment);
                ImportedGradeAssertArchives(fixture, directory);
                await ImportedGradeActionAsync(page, ui, "career-magic-forward");
                Require(navigation.Navigation.NavigationStack.Last() is BuildPage
                    && journal.Read(originalOwner, fixture.Workspace) is null
                    && runtime.Coordinator.State.ContentRevision == purchased.TargetWorkspaceRevision
                    && runtime.Coordinator.State.SavedRevision == purchased.TargetSavedRevision,
                    "View character did not refresh the stored purchase and clear its resolved intent.");
                MagicCoreSameSaved(committed, ImportedGradeSaved(runtime, owners), "View character changed the saved purchase");
                var settledPage = await ImportedGradeSettledPageAsync(runtime, transactions, navigation, window, ui);
                try
                {
                    MagicCoreSameSaved(committed, ImportedGradeSaved(runtime, owners), "Returning to Magic changed the saved purchase");
                }
                finally { IssuedPageLifecycle(settledPage, "OnDisappearing"); }
            }
            finally { IssuedPageLifecycle(page, "OnDisappearing"); }
            Require(owners.ActiveLeases == 0, "Purchase graph retained an owner lease.");
        }

        WriteImportedGradeExpectation(record, purchased, committed, committedEnvironment);
    }

    private static void WriteImportedGradeExpectation(string record, CharacterCareerInitiationPlan purchased,
        WorkspaceStoredDocument committed, WorkspaceCurrentRuleEnvironmentBinding committedEnvironment)
    {
        var expected = new GradeExpectation(Environment.ProcessId, purchased.TransactionId, purchased.TargetWorkspaceRevision,
            CharacterCareerInitiationRules.Digest(purchased), SavedGradeDigest(committed),
            CharacterCareerInitiationRules.Digest(committedEnvironment));
        using var output = File.Open(record, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(output, expected);
        output.Flush(flushToDisk: true);
    }

    // These calls validate the retained archive as well as the character. Watch the live
    // UI while the single callback drains. Never click again on a slow or missing reply.
    private static async Task ImportedGradeActionAsync(CareerMagicPage page, IssuedPageUiContext ui, string id)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var action = ui.BeginAsyncVoid(() =>
        {
            var button = MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == id);
            Require(button.IsEnabled, "Imported grade action is unavailable: " + id);
            ((IButtonController)button).SendClicked();
        });
        int pulses = 0;
        bool responsive = true;
        while (!action.IsCompleted)
        {
            var remaining = TimeSpan.FromSeconds(120) - clock.Elapsed;
            if (remaining <= TimeSpan.Zero)
                throw new TimeoutException("Imported grade callback still pending at " + id + ". Stop and inspect the original operation.");
            var tick = Task.Delay(remaining < TimeSpan.FromSeconds(1) ? remaining : TimeSpan.FromSeconds(1));
            if (await Task.WhenAny(action, tick).ConfigureAwait(false) == action) break;
            var pulse = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            ui.Post(_ =>
            {
                try
                {
                    bool completed = action.IsCompleted || !ReferenceEquals(page.Navigation.NavigationStack.LastOrDefault(), page);
                    pulse.TrySetResult(completed || (MinimalVisible(page).OfType<ActivityIndicator>()
                        .Any(x => x.AutomationId == "career-magic-loading" && x.IsRunning)
                        && !MagicCoreHas(page, "career-magic-confirm")));
                }
                catch (Exception error) { pulse.TrySetException(error); }
            }, null);
            responsive &= await pulse.Task.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            pulses++;
        }
        await action.ConfigureAwait(false);
        Console.WriteLine($"Imported grade {id} joined in {clock.ElapsedMilliseconds} ms with {pulses} UI checks");
        Require(responsive, "The active grade transaction lost its saving indicator or offered another confirmation.");
    }

    private static async Task RecoverImportedGradeAsync(string contentRoot, string directory,
        ImportedGradeFixture fixture, IssuedPageUiContext ui, string record)
    {
        var owners = new ControlledLinkedOwner();
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            retainedStateDirectory: directory, retainedRuleSources: true, localRosterMetadata: true);
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        runtime.Id = fixture.Workspace;
        var owner = owners.Capture();
        using var services = MagicCoreServices(runtime, owners);
        var journal = services.GetRequiredService<CareerMagicPendingStore>();
        var pending = journal.Read(owner, fixture.Workspace)
            ?? throw new InvalidOperationException("Recovery requires the original durable pending record.");
        var plan = pending.Initiation ?? throw new InvalidOperationException("Missing original initiation.");
        var saved = ImportedGradeSaved(runtime, owners);
        ImportedGradeAssertPurchased(fixture, plan, saved);
        var binding = ImportedGradeEnvironment(directory, fixture.Workspace);
        ImportedGradeAssertEnvironment(fixture.Binding, binding);
        ImportedGradeAssertArchives(fixture, directory);
        await ActivateSavedOwnedRuntimeAsync(runtime, owners, pending.TargetRevision);
        var navigation = new NavigationPage(new ContentPage());
        var page = new CareerMagicPage(runtime.Coordinator);
        await navigation.PushAsync(page, animated: false);
        var window = new Window(navigation);
        using var alerts = new IssuedPageAlerts(page, window);
        await alerts.PreflightAsync();
        try
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            Require(MagicCoreHas(page, "career-magic-recover") && !MagicCoreHas(page, "career-magic-confirm")
                && !MagicCoreHas(page, "career-magic-initiation"), "The prior operation must be checked first.");
            var files = ImportedGradeFiles(directory);
            await ImportedGradeActionAsync(page, ui, "career-magic-recover");
            var resolution = MagicCoreField<CareerMagicResolution>(page, "_resolution");
            Require(resolution.Status == CareerMagicStatus.Saved
                && CharacterCareerInitiationRules.Same(resolution.Pending, pending)
                && CharacterCareerInitiationRules.Same(files, ImportedGradeFiles(directory))
                && MagicCoreHas(page, "career-magic-forward")
                && ImportedGradeEffectText(page).Contains("Perception modifier: +2."),
                "Check result must resolve the original receipt without changing saved data.");
            await ImportedGradeActionAsync(page, ui, "career-magic-forward");
            Require(navigation.Navigation.NavigationStack.Last() is BuildPage && journal.Read(owner, fixture.Workspace) is null
                && runtime.Coordinator.State.ContentRevision == saved.ContentRevision
                && runtime.Coordinator.State.SavedRevision == saved.SavedRevision,
                "The refreshed runner did not settle the original operation.");
            MagicCoreSameSaved(saved, ImportedGradeSaved(runtime, owners), "Recovery changed the purchase.");
            ImportedGradeAssertArchives(fixture, directory);
            Require(owners.ActiveLeases == 0, "Recovery retained an owner lease.");
        }
        finally { IssuedPageLifecycle(page, "OnDisappearing"); }
        WriteImportedGradeExpectation(record, plan, saved, binding);
    }

    private static async Task ReopenImportedGradeAsync(string contentRoot, string directory,
        ImportedGradeFixture fixture, GradeExpectation expected, IssuedPageUiContext ui)
    {
        var freshOwners = new ControlledLinkedOwner();
        await using var fresh = new NativeRewardRuntime(contentRoot, linkedOwners: freshOwners,
            retainedStateDirectory: directory, retainedRuleSources: true, localRosterMetadata: true);
        await fresh.Coordinator.InitializeAsync();
        await AccountStartupTask(fresh.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        fresh.Id = fixture.Workspace;
        await ActivateSavedOwnedRuntimeAsync(fresh, freshOwners, expected.Revision);
        using var freshServices = MagicCoreServices(fresh, freshOwners);
        var freshTransactions = freshServices.GetRequiredService<ICareerMagicTransactions>();
        var reopened = ImportedGradeSaved(fresh, freshOwners);
        Require(SavedGradeDigest(reopened) == expected.DocumentDigest,
            "The saved character, revisions, or history changed across restart.");
        var purchased = reopened.Document.AuxiliaryState.CharacterCareerInitiationTransactions!
            .Single(x => x.Plan.TransactionId == expected.Operation).Plan;
        Require(CharacterCareerInitiationRules.Digest(purchased) == expected.PlanDigest,
            "Reopen did not retain the exact confirmed plan.");
        Require(freshServices.GetRequiredService<CareerMagicPendingStore>().Read(freshOwners.Capture(), fixture.Workspace) is null,
            "The settled initiation reappeared as a pending operation.");
        ImportedGradeAssertPurchased(fixture, purchased, reopened);
        ImportedGradeAssertArchives(fixture, directory);
        Require(expected.EnvironmentDigest == CharacterCareerInitiationRules.Digest(ImportedGradeEnvironment(directory, fixture.Workspace))
            && freshTransactions.LookupInitiation(freshOwners.Capture(), purchased).Outcome == CharacterCareerInitiationOutcome.Replayed,
            "Fresh process lost the imported environment, Magic catalog or durable receipt.");
        var navigation = new NavigationPage(new ContentPage());
        var window = new Window(navigation);
        var beforePage = ImportedGradeFiles(directory);
        var page = await ImportedGradeSettledPageAsync(fresh, freshTransactions, navigation, window, ui);
        Require(CharacterCareerInitiationRules.Same(beforePage, ImportedGradeFiles(directory)),
            "Opening settled Magic changed the reconstructed store.");
        var beforeForeignRead = ImportedGradeFiles(directory);
        try
        {
            var screen = MagicCoreField<CareerMagicScreen>(page, "_screen");
            freshOwners.Set(new OwnerScope("career-magic-imported-grade-other-owner"));
            Require(!fresh.Coordinator.IsCareerMagicScreenCurrent(screen), "Changed owner retained the settled Magic screen.");
            IssuedPageLifecycle(page, "OnDisappearing");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            Require(ImportedGradeEffectText(page).Length == 0 && !MagicCoreHas(page, "career-magic-initiation")
                && freshTransactions.Read(freshOwners.Capture(), fixture.Workspace) is null
                && freshTransactions.LookupInitiation(freshOwners.Capture(), purchased).Entry is null,
                "Another owner could read this imported initiation, its effects or its receipt.");
        }
        finally { IssuedPageLifecycle(page, "OnDisappearing"); }
        Require(CharacterCareerInitiationRules.Same(beforeForeignRead, ImportedGradeFiles(directory)) && freshOwners.ActiveLeases == 0,
            "Foreign-owner reads changed stored state or retained a lease.");
    }

    private static async Task<CareerMagicPage> ImportedGradeSettledPageAsync(NativeRewardRuntime runtime,
        ICareerMagicTransactions transactions, NavigationPage navigation, Window window, IssuedPageUiContext ui)
    {
        var probe = new MagicCoreQuoteProbe(transactions);
        SetMagicDependency(runtime.Coordinator, "_careerMagicTransactions", probe);
        var page = new CareerMagicPage(runtime.Coordinator);
        await navigation.PushAsync(page, animated: false);
        using var alerts = new IssuedPageAlerts(page, window);
        await alerts.PreflightAsync();
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        var effects = ImportedGradeEffectText(page);
        Require(MagicCoreHas(page, "career-magic-initiation") && !MagicCoreHas(page, "career-magic-confirm")
            && !MagicCoreHas(page, "career-magic-recover") && !MagicCoreHas(page, "career-magic-forward")
            && effects.Contains(PhoneStrings.Get("CareerMagicOwnedBenefits", "Owned benefits"))
            && effects.Contains("Perception modifier: +2.") && effects.Contains("Learned at initiation grade 1.")
            && effects.Any(x => x.Contains("Centering (grade-effects fixture)", StringComparison.Ordinal))
            && !effects.Any(x => x.Contains('→') || x.Contains("stays at", StringComparison.Ordinal) || x.Contains('<')),
            "Settled Magic page lost the stored current effect or presented it as a preview/recovery.");
        Require(MinimalVisible(page).OfType<Label>().Where(x => x.AutomationId == "career-magic-owned-effect")
            .All(x => SemanticProperties.GetDescription(x) == x.Text), "Settled effect lost its accessible description.");
        Require(probe.Reads == 1 && probe.Quotes == 0 && probe.Commits == 0,
            "Settled Magic display added a read, quoted initiation or committed a purchase.");
        return page;
    }

    private static WorkspaceStoredDocument ImportedGradeSaved(NativeRewardRuntime runtime, ControlledLinkedOwner owners)
        => ((FileWorkspaceStore)runtime.Services.GetRequiredService<IWorkspaceStore>())
            .WithCurrentRuleEnvironment(owners, owners.Capture(), runtime.Id, (saved, _) => saved);

    private static string[] ImportedGradeEffectText(CareerMagicPage page)
        => MinimalVisible(page).OfType<Label>().Where(x => x.AutomationId == "career-magic-owned-effect").Select(x => x.Text).ToArray();

    private static void ImportedGradeAssertPreview(CareerMagicPage page)
    {
        var effects = ImportedGradeEffectText(page);
        string text = MinimalVisibleText(page);
        Require(MagicCoreHas(page, "career-magic-confirm") && MagicCoreHas(page, "career-magic-cancel-review")
            && effects.Contains("Perception modifier: +1 → +2.") && effects.Contains("Learned at initiation grade 1.")
            && effects.Any(x => x.Contains("Centering (grade-effects fixture)", StringComparison.Ordinal))
            && text.Contains("Initiation grade 1 → 2", StringComparison.Ordinal)
            && text.Contains("Spend 16 Karma · Karma 87 → 71", StringComparison.Ordinal)
            && text.Contains("Benefit: Masking", StringComparison.Ordinal),
            "Phone confirmation omitted the grade, cost, benefit or owned effect.");
    }

    private static void ImportedGradeAssertPurchased(ImportedGradeFixture fixture, CharacterCareerInitiationPlan plan,
        WorkspaceStoredDocument saved)
    {
        var original = XElement.Parse(fixture.Character);
        var root = XElement.Parse(saved.Document.Content);
        Require(saved.ContentRevision == plan.TargetWorkspaceRevision && saved.SavedRevision == plan.TargetSavedRevision
            && MagicCoreNumber(saved, "initiategrade") == 2m && MagicCoreNumber(saved, "karma") == 71m
            && root.Element("expenses")!.Elements().Count() == 2 && root.Element("initiationgrades")!.Elements().Count() == 2
            && root.Element("metamagics")!.Elements().Count() == 2 && root.Element("arts")!.Elements().Count() == 2
            && CharacterCareerInitiationTransaction.ObserveHistory(saved),
            "Stored purchase lost grade 2, 71 Karma, two expenses, Arts/benefits or canonical history.");
        var centering = root.Element("metamagics")!.Elements().Single(x => x.Element("guid")?.Value == fixture.EffectOwner.ToString("D"));
        Require(centering.Element("grade")?.Value == "1"
            && XNode.DeepEquals(original.Element("metamagics")!.Elements().Single(), centering),
            "Grade purchase rewrote Centering's original acquired instance/grade.");
        ImportedGradeAssertEffect(root, fixture.EffectOwner, "2");
        var update = plan.Quote.RecompiledMetamagics!.Single();
        Require(root.Element("improvements")!.Elements().Where(x => x.Element("sourcename")?.Value == fixture.EffectOwner.ToString("D"))
            .Select(x => x.ToString(SaveOptions.DisableFormatting)).SequenceEqual(update.EffectsAfter),
            "Persisted owned effects differ from the actual reviewed Core replacement.");
        var entry = saved.Document.AuxiliaryState.CharacterCareerInitiationTransactions!.Single(x => x.Plan.TransactionId == plan.TransactionId);
        Require(CharacterCareerInitiationRules.Same(entry.Plan, plan)
            && saved.Document.AuxiliaryState.CharacterCareerInitiationTransactions!.Any(x => CharacterCareerInitiationRules.Same(x.Plan, fixture.First))
            && root.Element("expenses")!.Elements().Any(x => x.Element("guid")?.Value == entry.KarmaExpenseId.ToString("D"))
            && root.Element("metamagics")!.Elements().Any(x => x.Element("guid")?.Value == entry.BenefitId.ToString("D")
                && x.Element("sourceid")?.Value == ImportedGradeMasking.ToString("D") && x.Element("grade")?.Value == "2")
            && root.Element("arts")!.Elements().Any(x => x.Element("sourceid")?.Value == ImportedGradeMaskingArt.ToString("D")
                && x.Element("grade")?.Value == "2"),
            "Stored grade/benefit/expense does not belong to the reviewed Masking purchase or lost the imported first receipt.");
        foreach (string collection in new[] { "arts", "initiationgrades", "expenses" })
            Require(original.Element(collection)!.Elements().All(old => root.Element(collection)!.Elements().Any(current => XNode.DeepEquals(old, current))),
                "Purchase changed imported " + collection + ".");
        foreach (string field in new[] { "karma", "arts", "initiategrade", "initiationgrades", "metamagics", "improvements", "expenses" })
        { original.Element(field)?.Remove(); root.Element(field)?.Remove(); }
        Require(XNode.DeepEquals(original, root), "Purchase changed unrelated imported character metadata.");
    }

    private static void ImportedGradeAssertEffect(XElement root, Guid owner, string value)
    {
        var effect = root.Element("improvements")!.Elements().Single(x => x.Element("sourcename")?.Value == owner.ToString("D"));
        Require(effect.Element("improvementsource")?.Value == "Metamagic" && effect.Element("improvementttype")?.Value == "Skill"
            && effect.Element("improvedname")?.Value == "Perception" && effect.Element("val")?.Value == value
            && effect.Element("addtorating")?.Value == "0", "Stored Centering does not own the expected Perception modifier +" + value + ".");
    }

    private static WorkspaceCurrentRuleEnvironmentBinding ImportedGradeEnvironment(string directory, CharacterWorkspaceId id)
        => JsonNode.Parse(File.ReadAllText(Directory.EnumerateFiles(directory, id.Value + ".json", SearchOption.AllDirectories).Single()))!
            ["RetainedRuleSources"]!["CurrentEnvironment"]!.Deserialize<WorkspaceCurrentRuleEnvironmentBinding>()!;

    private static void ImportedGradeAssertEnvironment(WorkspaceCurrentRuleEnvironmentBinding before, WorkspaceCurrentRuleEnvironmentBinding after)
        => Require(before.OwnerId == after.OwnerId && before.WorkspaceId == after.WorkspaceId && before.CaptureDigest != after.CaptureDigest
            && before.RequiredPackageSetDigest == after.RequiredPackageSetDigest
            && before.ContentRevision < after.ContentRevision && after.ContentRevision == after.SavedRevision
            && before.CharacterDigest != after.CharacterDigest
            && before.ChosenRuleProfileId == after.ChosenRuleProfileId && before.ExecutionProfile == after.ExecutionProfile
            && before.ExecutionProfileFingerprint == after.ExecutionProfileFingerprint
            && before.CompatibilityProfile == after.CompatibilityProfile && before.ResolverSemantics == after.ResolverSemantics
            && before.SourceOrder == after.SourceOrder
            && CharacterCareerInitiationRules.Same(before.RequiredRulePacks, after.RequiredRulePacks)
            && CharacterCareerInitiationRules.Same(before.RequiredAssets, after.RequiredAssets)
            && CharacterCareerInitiationRules.Same(before.OrderedCustomSources, after.OrderedCustomSources),
            "Purchase failed to recapture the changed character with the same imported rule packages, profile and custom-source order.");

    private static Dictionary<string, string> ImportedGradeFiles(string directory)
        => Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .ToDictionary(file => Path.GetRelativePath(directory, file), file => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file))));

    private static void ImportedGradeAssertArchives(ImportedGradeFixture fixture, string directory)
    {
        var files = ImportedGradeFiles(directory);
        Require(fixture.Archives.Count == 1 && fixture.Archives.All(x => files.TryGetValue(x.Key, out var hash) && hash == x.Value),
            "The original imported rule archive was removed or rewritten.");
    }
}
