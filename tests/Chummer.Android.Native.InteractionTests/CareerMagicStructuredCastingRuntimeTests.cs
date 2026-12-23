using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Infrastructure.Files;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // PRIVATE disposable output of Core's PreparePersistedGradeEnvironmentCore(directory,
    // StockStructuredSpellcasting, learnManaboltForCasting: true), before any advance.
    // Managed MAUI handlers and production Core services; this is not device evidence.
    // No character reconstruction, source installation, rule substitute, roll or cast.
    internal static async Task RunCareerMagicStructuredCastingAsync(string contentRoot, string privateCaseDirectory)
    {
        if (!Path.IsPathFullyQualified(contentRoot) || !Directory.Exists(Path.Combine(contentRoot, "data")))
            throw new ArgumentException("Supply an explicit sealed Chummer directory containing data/.", nameof(contentRoot));
        if (!Path.IsPathFullyQualified(privateCaseDirectory)
            || !File.Exists(Path.Combine(privateCaseDirectory, "fixture.json"))
            || !File.Exists(Path.Combine(privateCaseDirectory, "imported.closure"))
            || !Directory.Exists(Path.Combine(privateCaseDirectory, "store")))
            throw new ArgumentException("Supply a private disposable Core Structured Spellcasting fixture: fixture.json, imported.closure, store/.",
                nameof(privateCaseDirectory));

        var fixture = JsonSerializer.Deserialize<ImportedGradeFixture>(File.ReadAllText(Path.Combine(privateCaseDirectory, "fixture.json")))
            ?? throw new InvalidDataException("The supplied Core fixture metadata is missing.");
        var character = XElement.Parse(fixture.Character);
        var structuredSource = new Guid("5159ae63-7251-4c33-a6f9-77f6a06fa349");
        Require(character.Element("alias")?.Value == "GradeEffects"
            && character.Element("name")?.Value == "Portable Grade Runner"
            && fixture.Binding.WorkspaceId == fixture.Workspace
            && fixture.First.Quote.NextGrade == 1
            && fixture.First.Quote.Selection.BenefitSourceId == structuredSource
            && fixture.AdvanceProcess == 0 && fixture.Second is null,
            "SETUP: use the unadvanced synthetic stock Structured Spellcasting grade-1 fixture.");
        Require(fixture.Binding.OrderedCustomSources.Count == 0 && !Directory.Exists(fixture.RemovedSources)
            && !Directory.Exists(Path.Combine(contentRoot, "customdata", "GradeEffectsFixture")),
            "SETUP: stock Structured Spellcasting requires zero ordered custom sources and no producer fixture source directory.");
        var metamagics = character.Element("metamagics")?.Elements().ToArray() ?? [];
        Require(metamagics.Length == 1
            && metamagics[0].Element("guid")?.Value == fixture.EffectOwner.ToString("D")
            && metamagics[0].Element("sourceid")?.Value == structuredSource.ToString("D")
            && metamagics[0].Element("source")?.Value == "FA"
            && metamagics[0].Element("grade")?.Value == "1",
            "SETUP: the imported runner must own the stock FA Structured Spellcasting instance at grade 1.");
        var manabolts = character.Element("spells")?.Elements("spell")
            .Where(spell => spell.Element("name")?.Value == "Manabolt").ToArray() ?? [];
        Require(manabolts.Length == 1
            && Guid.TryParse(manabolts[0].Element("sourceid")?.Value, out var spellSource) && spellSource != Guid.Empty
            && !string.IsNullOrWhiteSpace(manabolts[0].Element("source")?.Value)
            && !string.IsNullOrWhiteSpace(manabolts[0].Element("page")?.Value),
            "SETUP: use Core's learnManaboltForCasting fixture with one learned source-bound Manabolt.");

        string directory = Path.Combine(privateCaseDirectory, "store");
        var originalFiles = ImportedGradeFiles(privateCaseDirectory);
        Dictionary<string, string>? admittedFiles = null;
        var priorCulture = CultureInfo.CurrentUICulture;
        bool priorDetails = NativeTheme.TechnicalDetailsEnabled;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
        NativeTheme.TechnicalDetailsEnabled = false;
        try
        {
            using var ui = new IssuedPageUiContext();
            await ui.RunAsync(async () =>
            {
                using var resources = new ProductionApplicationResources();
                var owners = new ControlledLinkedOwner();
                var owner = owners.Capture();
                // Existing observer only records calls and forwards to the production client.
                // Leave every fault-injection/deferred callback unset.
                var client = DispatchProxy.Create<ISessionClient, RestartPlaySessionObserver>();
                var observer = (RestartPlaySessionObserver)client;
                await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                    retainedStateDirectory: directory, retainedRuleSources: true, localRosterMetadata: true,
                    durablePlay: true, localPlayClientDecorator: inner => { observer.Inner = inner; return client; });
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                runtime.Id = fixture.Workspace;
                var before = ImportedGradeSaved(runtime, owners);
                Require(before.Document.Content == fixture.Character && before.ContentRevision == before.SavedRevision
                    && MagicCoreNumber(before, "initiategrade") == 1m,
                    "SETUP: the production store must contain the untouched imported grade-1 character.");
                Require(CharacterCareerInitiationRules.Same(fixture.Binding, ImportedGradeEnvironment(directory, fixture.Workspace)),
                    "SETUP: the store lost its exact imported rule environment.");
                ImportedGradeAssertArchives(fixture, directory);
                await ActivateSavedOwnedRuntimeAsync(runtime, owners, before.ContentRevision);
                Require(runtime.Coordinator.State.Profile?.Magician == true && client.SupportsDurableLocalPlay,
                    "SETUP: normal saved-runner activation must admit the SR5 Magician and production local Play client.");

                var ledger = runtime.Services.GetRequiredService<FileSessionLedgerStore>();
                var journal = new Sr5LocalPlayJournal(Path.Combine(directory, "sr5-local-play-requests"));
                void AssertUntouched()
                {
                    MagicCoreSameSaved(before, ImportedGradeSaved(runtime, owners), "Casting preview changed the saved runner, revisions, receipts or auxiliary state");
                    Require(CharacterCareerInitiationRules.Same(fixture.Binding, ImportedGradeEnvironment(directory, fixture.Workspace)),
                        "Casting preview changed the saved imported rule environment.");
                    ImportedGradeAssertArchives(fixture, directory);
                    Require(owners.Capture() == owner && owners.ActiveLeases == 0,
                        "Casting preview changed owner authority or retained an owner lease.");
                    Require(!ledger.Inspect(owner.Owner, fixture.Workspace.Value, reader => reader?.ReadOperations().Any() ?? false)
                        && journal.ReadPending(owner.Owner.NormalizedValue, fixture.Workspace.Value) is null
                        && observer.Requests.Count == 0 && observer.Recoveries.Count == 0,
                        "Setup-only casting must not submit, journal, recover or replay a Play operation.");
                    if (admittedFiles is not null)
                        Require(CharacterCareerInitiationRules.Same(admittedFiles, ImportedGradeFiles(privateCaseDirectory)),
                            "Casting selection, preview or cancellation changed private fixture bytes after Play admission.");
                }
                // Refuse existing requests/history before opening Play; never exercise recovery.
                AssertUntouched();
                var page = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.Playtime);
                var panel = StructuredCastingField<Sr5LocalPlayPanel>(page, "_durablePlay");
                try
                {
                    // Enter the actual page's full Play panel directly, as in the managed
                    // LocalPlay harness. Only the compact Edge/optional early Edge route is skipped.
                    Require(await panel.AppearAsync(CancellationToken.None, openAllActions: true, offerEarlyEdgeReview: false),
                        "PRODUCT: full Play admission did not finish: " + MinimalVisibleText(page));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    var presenter = StructuredCastingField<Sr5LocalPlayPresenter>(panel, "_presenter");
                    var frame = presenter.Screen.Frame
                        ?? throw new InvalidOperationException("PRODUCT: full Play produced no current casting frame: " + MinimalVisibleText(page));
                    Require(presenter.IsCurrent(frame) && frame.Context.Owner == owner
                        && frame.Context.CharacterId == fixture.Workspace.Value && frame.Context.Revision == before.ContentRevision
                        && frame.Context.CleanSaved && presenter.Screen.Pending is null && presenter.Screen.LoadFailure is null,
                        "PRODUCT: casting frame is not bound to the current saved imported owner/runner: " + MinimalVisibleText(page));
                    var casting = frame.Snapshot.Play?.Casting
                        ?? throw new InvalidOperationException("PRODUCT: full Play has no casting authority; Sr5LocalPlayPanel.RenderCasting5296 cannot show drain: "
                            + MinimalVisibleText(page));
                    var choices = casting.Choices.ToArray();
                    var matching = choices.Select((option, index) => (option, index))
                        .Where(item => item.option.Choice.DisplayName == "Manabolt").ToArray();
                    Require(matching.Length == 1,
                        "PRODUCT: RenderCasting5296 has no unique learned Manabolt choice: " + MinimalVisibleText(page));
                    var selected = matching[0];
                    Require(selected.option.Choice.RawCastingPool > 0
                        && !string.IsNullOrWhiteSpace(selected.option.Choice.CapabilityId)
                        && selected.option.Choice.SourceBook == manabolts[0].Element("source")!.Value
                        && Convert.ToString(selected.option.Choice.SourcePage, CultureInfo.InvariantCulture) == manabolts[0].Element("page")!.Value,
                        "PRODUCT: learned Manabolt lacks its live source/pool binding.");
                    string originalSnapshot = JsonSerializer.Serialize(frame.Snapshot);
                    AssertUntouched();
                    // Full Play can persist its initial origin. Preserve all original fixture
                    // files, then demand byte equality for every preview/cancel and teardown.
                    admittedFiles = ImportedGradeFiles(privateCaseDirectory);

                    async Task Click(string id)
                    {
                        var buttons = MinimalVisible(page).OfType<Button>().Where(button => button.AutomationId == id).ToArray();
                        Require(buttons.Length == 1 && buttons[0].IsEnabled,
                            "PRODUCT: casting control unavailable: " + id + ": " + MinimalVisibleText(page));
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)buttons[0]).SendClicked()));
                        await ui.DrainDispatchedAsyncVoidAsync();
                    }

                    // Controller-supplied Core expectations: effective F-4 (ordinary Manabolt
                    // F-3), with minimum drain 2. All observed values come from the real UI/Core.
                    foreach (var (forceValue, expectedDrain) in new[] { (7, 3), (1, 2) })
                    {
                        var picker = MinimalVisible(page).OfType<Picker>().SingleOrDefault(control => control.AutomationId == "sr5-local-play-casting-choice");
                        var force = MinimalVisible(page).OfType<Entry>().SingleOrDefault(control => control.AutomationId == "sr5-local-play-casting-force");
                        Require(picker is { IsEnabled: true } && force is { IsEnabled: true }
                            && picker.Items.Count == choices.Length,
                            "PRODUCT: RenderCasting5296 omitted the learned-spell/Force controls: " + MinimalVisibleText(page));
                        picker!.SelectedIndex = selected.index;
                        force!.Text = forceValue.ToString(CultureInfo.InvariantCulture);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        await Click("sr5-local-play-casting-setup");
                        var review = presenter.Screen.CastingReview
                            ?? throw new InvalidOperationException($"PRODUCT: Force {forceValue} setup produced no bound casting review: " + MinimalVisibleText(page));
                        var setup = review.Setup;
                        Require(presenter.Screen.Frame is { } previewFrame && presenter.IsCurrent(previewFrame)
                            && previewFrame.Context == frame.Context && originalSnapshot == JsonSerializer.Serialize(previewFrame.Snapshot)
                            && setup.CapabilityId == selected.option.Choice.CapabilityId && setup.DisplayName == "Manabolt"
                            && setup.Force == forceValue && setup.DrainValue == expectedDrain && setup.CastingPool > 0
                            && review.Outcome is null && presenter.Screen.Pending is null && presenter.Screen.CommittedActionSnapshot is null,
                            $"PRODUCT: bound Manabolt Force {forceValue} setup must have drain {expectedDrain} and no outcome; actual drain {setup.DrainValue}: "
                                + MinimalVisibleText(page));
                        string drainText = $"Casting pool {setup.CastingPool} · limit {setup.Limit} · drain {expectedDrain} · drain resistance {setup.DrainResistancePool}";
                        Require(MinimalVisible(page).OfType<Label>().Any(label => label.Text == drainText)
                            && MinimalVisibleText(page).Contains($"Manabolt · Force {forceValue} · Magic {setup.Magic}", StringComparison.Ordinal)
                            && !MinimalVisible(page).OfType<Button>().Any(button => button.AutomationId == "sr5-local-play-casting-confirm"),
                            $"PRODUCT: Sr5LocalPlayPanel.Casting.cs did not display Force {forceValue}/drain {expectedDrain} as a setup-only preview: "
                                + MinimalVisibleText(page));
                        MinimalRequireNoMachineValues(page);
                        AssertUntouched();
                        await Click("sr5-local-play-casting-cancel");
                        Require(presenter.Screen.CastingReview is null && presenter.Screen.Frame is { } canceledFrame
                            && presenter.IsCurrent(canceledFrame) && canceledFrame.Context == frame.Context
                            && originalSnapshot == JsonSerializer.Serialize(canceledFrame.Snapshot)
                            && MinimalVisible(page).OfType<Button>().Any(button => button.AutomationId == "sr5-local-play-casting-setup"),
                            "PRODUCT: cancel did not return to casting setup with the exact original run state.");
                        AssertUntouched();
                    }
                }
                finally
                {
                    panel.Disappear();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    AssertUntouched();
                }
            });
        }
        finally
        {
            CultureInfo.CurrentUICulture = priorCulture;
            NativeTheme.TechnicalDetailsEnabled = priorDetails;
            var after = ImportedGradeFiles(privateCaseDirectory);
            Require(originalFiles.All(file => after.TryGetValue(file.Key, out var hash) && hash == file.Value),
                "Structured casting rewrote or removed original fixture/store/closure bytes, including during teardown.");
            if (admittedFiles is not null)
                Require(CharacterCareerInitiationRules.Same(admittedFiles, after),
                    "Structured casting changed private state after admission, including during teardown.");
        }
        Console.WriteLine("PASS CareerMagic.StructuredCasting: real managed Manabolt preview, Force 7 drain 3, Force 1 drain 2; canceled, no rolls/requests/replay, saved state unchanged.");
    }

    private static T StructuredCastingField<T>(object instance, string name) where T : class
        => instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(instance) as T
            ?? throw new InvalidOperationException("PRODUCT: actual casting page/panel has no " + name + ".");
}
