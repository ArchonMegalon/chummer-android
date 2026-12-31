using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCareerQualityChoicesAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        using var culture = new QualityTestCulture("en-GB");
        await ui.RunAsync(async () =>
        {
            await AssertCareerQualityLaterReceiptAsync(contentRoot, ui);
            // Prove unaffordability using real Core state, rather than assuming
            // the generously funded mutation fixture must contain blocked quotes.
            await using (var constrained = new NativeRewardRuntime(contentRoot,
                careerQualityWorkspaceFactory: client => new AndroidCareerQualityAtomicWorkspace(client)))
            {
                await constrained.Coordinator.InitializeAsync();
                await AccountStartupTask(constrained.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                await constrained.LoadRunnerAsync($"""
                    <character><name>Career zero-Karma choices</name><gameedition>SR5</gameedition>
                    <settings>{CharacterCreationBootstrapProfiles.PrioritySettingsProfileId}</settings>
                    <metatype>Human</metatype><metatypeguid>a53d885d-a4a4-443d-b6a6-b0a55b0a96c7</metatypeguid>
                    <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                    <created>True</created><karma>0</karma><nuyen>1000</nuyen>
                    <qualities/><improvements/><contacts/><expenses/><notes>Retain unrelated data</notes></character>
                    """);
                var constrainedPresenter = new RunnerSessionSr5CareerQualityPresenter(constrained.Coordinator);
                var constrainedAuthority = new Sr5CareerQualityCoordinator(constrainedPresenter, constrainedPresenter);
                var constrainedEditor = await constrainedAuthority.PrepareAsync()
                    ?? throw new InvalidOperationException("SETUP: actual zero-Karma Core editor missing.");
                var constrainedOffers = Sr5CareerQualityWizardPage.SelectableChoices(constrainedEditor)
                    .SelectMany(group => group.Options).ToArray();
                Require(constrainedEditor.Quotes.Count > 0 && constrainedEditor.Quotes.All(quote => quote.AvailableKarma == 0),
                    "SETUP: constrained fixture did not project actual zero-Karma authority.");
                Require(constrainedOffers.Any(quote => quote.CanApply
                        && quote.Definition.Type == CharacterCareerQualityType.Negative)
                    && !constrainedOffers.Any(quote => !quote.CanApply
                        || quote.Definition.Name == "Erased"),
                    "Zero-Karma choices must retain an admitted free negative quality and hide the unaffordable Erased purchase.");
                // Core may retain a blocked quote or omit it before UI intake;
                // neither representation may turn it into an available offer.
                Require(constrainedEditor.Quotes.Where(quote => quote.Definition.Name == "Erased")
                    .All(quote => !quote.CanApply), "Core admitted the 16-Karma Erased purchase at zero Karma.");
            }
            var owners = new ControlledLinkedOwner();
            owners.Set(OwnerScope.LocalSingleUser);
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                careerQualityWorkspaceFactory: client => new AndroidCareerQualityAtomicWorkspace(client));
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.LoadRunnerAsync($"""
                <character><name>Career quality choices</name><gameedition>SR5</gameedition>
                <settings>{CharacterCreationBootstrapProfiles.PrioritySettingsProfileId}</settings>
                <metatype>Human</metatype><metatypeguid>a53d885d-a4a4-443d-b6a6-b0a55b0a96c7</metatypeguid>
                <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                <created>True</created><karma>1000</karma><nuyen>1000</nuyen>
                <qualities/><improvements/><contacts/><expenses/><notes>Retain unrelated data</notes></character>
                """);
            var files = new FileWorkspaceStore(runtime.StateDirectory);
            var backend = new MemoryBackend();
            var ownerBackend = new MemoryBackend();
            Guid? selectedSource = null;
            for (int level = 0; level < 2; level++)
            {
                var presenter = new RunnerSessionSr5CareerQualityPresenter(runtime.Coordinator);
                var authority = new Sr5CareerQualityCoordinator(presenter, presenter);
                var editor = await authority.PrepareAsync()
                    ?? throw new InvalidOperationException("Actual Core quality editor missing.");
                var groups = Sr5CareerQualityWizardPage.SelectableChoices(editor);
                var offered = groups.SelectMany(group => group.Options).ToArray();
                Require(offered.Length > 0 && offered.All(quote => quote.CanApply
                    && CharacterCareerQualityRules.IsCoherent(quote)
                    && Sr5CareerQualityDraft.EditorMatchesQuote(editor, quote)
                    && quote.Authority.Effects.IsExact
                    && quote.Authority.Effects.UnsupportedFamilies.Count == 0
                    && editor.Quotes.Any(original => ReferenceEquals(original, quote))),
                    "Filtered choices must retain original exact admitted Core quotes only.");
                Require(!offered.Any(quote => !quote.CanApply), "Unavailable qualities leaked into offers.");
                if (level == 0)
                    Require(offered.Any(quote => quote.Definition.Name == "Erased"
                        && quote.Operation == CharacterCareerQualityOperation.AcquireLevel
                        && quote.CharacterKarmaDelta == -16),
                        "The same source profile must admit Erased with sufficient Karma; the zero-Karma absence cannot be a missing source.");
                Require(Sr5CareerQualityWizardPage.SelectableChoices(editor with { OmittedCandidateCount = 1 }).Count == 0
                    && Sr5CareerQualityWizardPage.SelectableChoices(editor with { OmittedReceiptCount = 1 }).Count == 0,
                    "An incomplete authority must not offer an apparently selectable quality.");
                var selected = offered.Where(quote => quote.Operation == CharacterCareerQualityOperation.AcquireLevel
                    && quote.Definition.Type == CharacterCareerQualityType.Positive
                    && !quote.Definition.NoLevels
                    && (quote.Definition.LimitIsUnlimited || quote.Definition.LevelLimit >= 2)
                    && quote.LevelBefore == level && quote.LevelAfter == level + 1
                    && quote.CharacterKarmaDelta <= 0
                    && -(long)quote.CharacterKarmaDelta * 2 <= quote.AvailableKarma
                    && (selectedSource is null || quote.Definition.SourceId == selectedSource))
                    .OrderBy(quote => quote.Definition.SourceId).FirstOrDefault()
                    ?? throw new InvalidOperationException("SETUP: no exact supported two-level Career quality.");
                selectedSource = selected.Definition.SourceId;
                var family = groups.Single(group => group.Options.Contains(selected));
                Require(groups.Count(group => group.Options.Any(quote => quote.Definition.SourceId == selectedSource
                    && quote.Definition.Type == selected.Definition.Type && quote.Extra == selected.Extra
                    && quote.SourceName == selected.SourceName)) == 1,
                    "The same quality was flattened into repeated catalogue rows.");
                if (level == 1)
                {
                    Require(family.Options.Any(quote => quote.Operation == CharacterCareerQualityOperation.RemoveLevel
                        && quote.LevelBefore == 1 && quote.LevelAfter == 0),
                        "An owned quality lost its exact removal alternative.");
                    string? smokeDirectory = Environment.GetEnvironmentVariable("CHUMMER_CAREER_QUALITY_SMOKE_DIRECTORY");
                    if (!string.IsNullOrWhiteSpace(smokeDirectory))
                    {
                        Require(Path.IsPathFullyQualified(smokeDirectory) && !Directory.Exists(smokeDirectory),
                            "Smoke export needs a new absolute synthetic directory.");
                        Directory.CreateDirectory(smokeDirectory);
                        foreach (string file in Directory.EnumerateFiles(runtime.StateDirectory, "*", SearchOption.AllDirectories))
                        {
                            string destination = Path.Combine(smokeDirectory, Path.GetRelativePath(runtime.StateDirectory, file));
                            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                            File.Copy(file, destination, overwrite: false);
                        }
                        Console.WriteLine($"Career quality synthetic fixture: {runtime.Id.Value}; {selected.Definition.Name}; owned level 1; Karma {selected.AvailableKarma}; next delta {selected.CharacterKarmaDelta}");
                    }
                }
                var live = new Sr5CareerQualityLiveCheckpointAuthority(presenter, editor, () => presenter.Binding);
                var journal = new Sr5CareerQualityCheckpointStore(backend, live, new Sr5CareerMutationOwnerStore(ownerBackend));
                if (level == 0)
                    await AssertCareerQualitySearchCatalogAsync(ui, runtime, editor, authority, journal, live);
                if (level == 1)
                {
                    // A retained intent is not a new offer. A disappeared source quote
                    // must stay visible without gaining resume/delete authority.
                    var heldDraft = await authority.ReviewAsync(editor, selected, Guid.NewGuid(), DateTime.Now);
                    Require(journal.TryCreate(Sr5CareerQualityCheckpoint.FromDraft(heldDraft), out var held, out var blocker), blocker);
                    string heldBytes = backend.Read();
                    byte[] runnerBytes = JsonSerializer.SerializeToUtf8Bytes(files.Get(runtime.Id).Value);
                    var unavailable = editor with { Quotes = Array.Empty<CharacterCareerQualityQuote>() };
                    var unavailableLive = new Sr5CareerQualityLiveCheckpointAuthority(presenter, unavailable, () => presenter.Binding);
                    var unavailableJournal = new Sr5CareerQualityCheckpointStore(backend, unavailableLive, new Sr5CareerMutationOwnerStore(ownerBackend));
                    var heldPage = new Sr5CareerQualityWizardPage(runtime.Coordinator, unavailable, authority, unavailableJournal, unavailableLive);
                    var heldNavigation = new NavigationPage(new ContentPage());
                    await heldNavigation.PushAsync(heldPage, false);
                    var heldWindow = new Window(heldNavigation);
                    using (var alerts = new IssuedPageAlerts(heldPage, heldWindow))
                    {
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(heldPage, "OnAppearing")));
                        Require(MinimalVisible(heldPage).OfType<Label>().Single(x => x.AutomationId == "sr5-career-quality-summary")
                            .Text?.Contains(QualityCatalogStrings.Name(selected.Definition.SourceId, selected.Definition.Name), StringComparison.Ordinal) == true,
                            "Filtering erased the current owner's retained unavailable quality.");
                        Require(!MinimalVisible(heldPage).OfType<Picker>().Any()
                            && !MinimalVisible(heldPage).OfType<Button>().Any(button => button.IsEnabled
                                && button.AutomationId is "sr5-career-quality-review" or "sr5-career-quality-resume" or "sr5-career-quality-abandon-reviewed"),
                            "Unavailable retained intent became a new selectable/resumable/deletable offer.");
                        Require(!unavailableJournal.TryDeleteReviewed(Sr5CareerQualityCheckpointCas.From(held), out _)
                            && !unavailableJournal.TryDeleteReviewed(held, out _)
                            && backend.Read() == heldBytes
                            && runnerBytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(files.Get(runtime.Id).Value)),
                            "Recovery presentation weakened the stale-review fence or changed saved data.");
                    }
                    IssuedPageLifecycle(heldPage, "OnDisappearing");
                    // The original still-current quote authority can explicitly retire
                    // this uncommitted synthetic review; no mutation has been sent.
                    Require(journal.TryDeleteReviewed(Sr5CareerQualityCheckpointCas.From(held), out blocker), blocker);
                    await AssertCareerQualityReviewFeedbackAsync(ui, runtime, presenter, editor, selected);
                    await AssertCareerQualityReviewChoiceBindingAsync(ui, runtime, presenter, editor, selected);
                    await AssertCareerQualitySearchResumeAsync(ui, runtime, editor, selected, authority, journal, live);
                    foreach (var recovering in new[] { selected, family.Options.First(quote =>
                        quote.Operation == CharacterCareerQualityOperation.RemoveLevel) })
                        await AssertCareerQualityRecoveryDisplayAsync(ui, runtime, presenter, editor, recovering);
                }

                // Retain a different, never-submitted action while the existing
                // real choice route saves its valid level change below.
                var retainedBackend = new QualityReadFaultBackend();
                var retainedReviewJournal = new Sr5CareerQualityCheckpointStore(retainedBackend, live,
                    new Sr5CareerMutationOwnerStore(ownerBackend));
                var retainedQuote = offered.First(quote => quote.Definition.SourceId != selectedSource);
                var retainedDraft = await authority.ReviewAsync(editor, retainedQuote, Guid.NewGuid(), DateTime.Now);
                Require(retainedReviewJournal.TryCreate(Sr5CareerQualityCheckpoint.FromDraft(retainedDraft),
                    out var retainedReview, out var retainedBlocker), retainedBlocker);
                string retainedBytes = retainedBackend.Read();
                var retainedPage = new Sr5CareerQualityWizardPage(runtime.Coordinator, editor, authority, retainedReviewJournal, live);
                var retainedNavigation = new NavigationPage(new ContentPage());
                await retainedNavigation.PushAsync(retainedPage, false);
                var retainedWindow = new Window(retainedNavigation);
                using var retainedAlerts = new IssuedPageAlerts(retainedPage, retainedWindow);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(retainedPage, "OnAppearing")));

                var before = files.Get(runtime.Id).Value!;
                var navigation = new NavigationPage(new ContentPage());
                var page = new Sr5CareerQualityWizardPage(runtime.Coordinator, editor, authority, journal, live);
                await navigation.PushAsync(page, false);
                var window = new Window(navigation);
                // Keep a second, unreviewed filtered page across the real save to
                // exercise revision rejection independently of a page checkpoint.
                var revisionPage = new Sr5CareerQualityWizardPage(runtime.Coordinator, editor, authority, journal, live);
                var revisionNavigation = new NavigationPage(new ContentPage());
                await revisionNavigation.PushAsync(revisionPage, false);
                var revisionWindow = new Window(revisionNavigation);
                using var revisionAlerts = new IssuedPageAlerts(revisionPage, revisionWindow);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(revisionPage, "OnAppearing")));
                SelectCareerQualityQuote(revisionPage, editor, selected);
                var revisionSearch = MinimalVisible(revisionPage).OfType<SearchBar>().Single();
                revisionSearch.Text = selected.Definition.Name;
                using (var alerts = new IssuedPageAlerts(page, window))
                {
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    SelectCareerQualityQuote(page, editor, selected);
                    var picker = MinimalVisible(page).OfType<Picker>().Single(x => x.AutomationId == "sr5-career-quality-picker");
                    Require(picker.Items.Count == groups.Count, "Quality picker does not contain exactly one row per admitted family.");
                    Require(MinimalVisible(page).OfType<Picker>().Any(x => x.AutomationId == "sr5-career-quality-level-picker")
                        == (family.Options.Count > 1), "Single-transition quality shows a redundant level picker.");
                    Require(MinimalVisible(page).OfType<Label>().Single(x => x.AutomationId == "sr5-career-quality-summary").Text
                        == $"{Sr5CareerQualityWizardPage.KarmaChangeLabel(selected.CharacterKarmaDelta)} · Karma {selected.AvailableKarma} → {selected.AvailableKarma + selected.CharacterKarmaDelta}",
                        "Selected level lost its exact before/after Karma budget.");
                    if (family.Options.Count > 1)
                    {
                        var removal = family.Options.First(quote => quote.Operation == CharacterCareerQualityOperation.RemoveLevel);
                        SelectCareerQualityQuote(page, editor, removal);
                        Require(ReferenceEquals(SelectedCareerQualityQuote(page), removal), "Level chooser lost exact removal identity.");
                        SelectCareerQualityQuote(page, editor, selected);
                    }
                    AssertCareerQualitySearch(page, editor, selected);
                    AssertQualityCopy(page);
                    var review = MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == "sr5-career-quality-review");
                    Require(review.IsEnabled, "Exact selected quality level cannot be reviewed.");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)review).SendClicked()));
                    Require(alerts.Titles.Count == 0, "Selection failed: " + string.Join("; ", alerts.Messages));
                }
                Require(navigation.CurrentPage is Sr5CareerQualityReviewPage, "Selected level did not reach review.");
                Require(journal.TryRead(out var searchedReview, out var searchedBlocker), searchedBlocker);
                Require(Sr5CareerQualityCheckpoint.QuotesMatch(searchedReview.Draft.Review.Quote, selected),
                    "Filtered selection reviewed a different Core quote.");
                IssuedPageLifecycle(page, "OnDisappearing");
                var reviewPage = (Sr5CareerQualityReviewPage)navigation.CurrentPage;
                using (var alerts = new IssuedPageAlerts(reviewPage, window))
                {
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(reviewPage, "OnAppearing")));
                    var apply = MinimalVisible(reviewPage).OfType<Button>().Single(x => x.AutomationId == "sr5-career-quality-apply");
                    Require(apply.IsEnabled, "Exact level review was not admitted.");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)apply).SendClicked()));
                    Require(alerts.Titles.Count == 0, "Level save failed: " + string.Join("; ", alerts.Messages));
                }
                Require(navigation.CurrentPage is Sr5CareerQualityReceiptPage, "Level save did not reach its receipt.");
                Require(journal.TryRead(out var applied, out var savedBlocker), savedBlocker);
                Require(Sr5CareerQualityCheckpoint.QuotesMatch(applied.Draft.Review.Quote, selected),
                    "Confirmation changed the exact filtered operation.");
                var saved = files.Get(runtime.Id).Value!;
                revisionSearch.Text = "no-such-quality-after-save";
                Require(ReferenceEquals(SelectedCareerQualityQuote(revisionPage), selected)
                    && revisionSearch.Text == selected.Definition.Name && !revisionSearch.IsEnabled
                    && !IssuedElements(revisionPage).OfType<Button>().Single(x => x.AutomationId == "sr5-career-quality-review").IsVisible
                    && !IssuedElements(revisionPage).OfType<Picker>().Any(picker => picker.IsVisible)
                    && string.IsNullOrEmpty(IssuedElements(revisionPage).OfType<Label>()
                        .Single(x => x.AutomationId == "sr5-career-quality-summary").Text),
                    "A new saved revision admitted a late search or lost the old exact selection.");
                IssuedPageLifecycle(revisionPage, "OnDisappearing");
                var xml = XElement.Parse(saved.Document.Content);
                Require(saved.ContentRevision == before.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision
                    && xml.Element("karma")!.Value == (selected.AvailableKarma + selected.CharacterKarmaDelta).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    && xml.Element("qualities")!.Elements("quality").Count() == level + 1
                    && xml.Element("notes")!.Value == "Retain unrelated data",
                    "Exact selected level did not save once with the expected budget and untouched fields.");
                byte[] savedBytes = JsonSerializer.SerializeToUtf8Bytes(saved);
                var reopenedPresenter = new RunnerSessionSr5CareerQualityPresenter(runtime.Coordinator);
                var reopenedAuthority = new Sr5CareerQualityCoordinator(reopenedPresenter, reopenedPresenter);
                var reopenedEditor = (await reopenedAuthority.PrepareAsync())!;
                var reopenedLive = new Sr5CareerQualityLiveCheckpointAuthority(reopenedPresenter, reopenedEditor, () => reopenedPresenter.Binding);
                var reopenedJournal = new Sr5CareerQualityCheckpointStore(backend, reopenedLive, new Sr5CareerMutationOwnerStore(ownerBackend));
                Require(reopenedJournal.TryRead(out var restored, out savedBlocker), savedBlocker);
                string retainedJournal = backend.Read();
                var resolution = await reopenedAuthority.ResolveAsync(restored);
                Require(resolution.Status == Sr5CareerQualityRecoveryStatus.AppliedVerified
                    && resolution.Receipt?.TransactionId == applied.Draft.TransactionId
                    && savedBytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(files.Get(runtime.Id).Value))
                    && retainedJournal == backend.Read(), "Reconstructed level readback changed the runner or journal.");
                Require(reopenedJournal.TryDeleteApplied(Sr5CareerQualityCheckpointCas.From(restored), resolution.Receipt!, out savedBlocker), savedBlocker);
                // Exercise the old callback without refreshing its visible button.
                await InvokePageActionAsync(retainedPage, "AbandonReviewedAsync");
                Require(retainedAlerts.Titles.Count == 0
                    && !retainedReviewJournal.TryDeleteReviewed(retainedReview, out _)
                    && retainedBackend.Read() == retainedBytes
                    && savedBytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(files.Get(runtime.Id).Value)),
                    "An old editor gained discard authority after another valid save.");
                IssuedPageLifecycle(retainedPage, "OnDisappearing");
                await AssertCareerQualitySupersededReviewAsync(ui, runtime, retainedBackend, ownerBackend, retainedReview);
                foreach (var openPage in navigation.Navigation.NavigationStack.OfType<NativePageBase>())
                    IssuedPageLifecycle(openPage, "OnDisappearing");
                if (level == 1)
                {
                    var currentGroups = Sr5CareerQualityWizardPage.SelectableChoices(reopenedEditor);
                    var currentFamily = currentGroups.Single(group => group.Options.Any(quote => quote.Definition.SourceId == selectedSource));
                    Require(currentFamily.Options.Count(quote => quote.Operation == CharacterCareerQualityOperation.RemoveLevel) == 2,
                        "Distinct owned instances were silently deduplicated into one removal.");
                    var stale = new Sr5CareerQualityWizardPage(runtime.Coordinator, reopenedEditor, reopenedAuthority, reopenedJournal, reopenedLive);
                    var staleNavigation = new NavigationPage(new ContentPage());
                    await staleNavigation.PushAsync(stale, false);
                    var staleWindow = new Window(staleNavigation);
                    using var staleAlerts = new IssuedPageAlerts(stale, staleWindow);
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(stale, "OnAppearing")));
                    SelectCareerQualityQuote(stale, reopenedEditor, currentFamily.Options[0]);
                    foreach (var option in currentFamily.Options)
                        AssertCareerQualitySearch(stale, reopenedEditor, option);
                    var heldSelection = SelectedCareerQualityQuote(stale);
                    var qualityPicker = MinimalVisible(stale).OfType<Picker>().Single(x => x.AutomationId == "sr5-career-quality-picker");
                    var levelPicker = MinimalVisible(stale).OfType<Picker>().Single(x => x.AutomationId == "sr5-career-quality-level-picker");
                    var search = MinimalVisible(stale).OfType<SearchBar>().Single(x => x.AutomationId == "sr5-career-quality-search");
                    string heldSearch = search.Text;
                    var recoveryBackend = new MemoryBackend();
                    var recoveryJournal = new Sr5CareerQualityCheckpointStore(recoveryBackend, reopenedLive,
                        new Sr5CareerMutationOwnerStore(new MemoryBackend()));
                    var recoveryDraft = await reopenedAuthority.ReviewAsync(reopenedEditor, currentFamily.Options[0], Guid.NewGuid(), DateTime.Now);
                    Require(recoveryJournal.TryCreate(Sr5CareerQualityCheckpoint.FromDraft(recoveryDraft), out _, out savedBlocker), savedBlocker);
                    string recoveryBytes = recoveryBackend.Read();
                    var recoveryPage = new Sr5CareerQualityWizardPage(runtime.Coordinator, reopenedEditor, reopenedAuthority, recoveryJournal, reopenedLive);
                    var recoveryNavigation = new NavigationPage(new ContentPage());
                    await recoveryNavigation.PushAsync(recoveryPage, false);
                    var recoveryWindow = new Window(recoveryNavigation);
                    using var recoveryAlerts = new IssuedPageAlerts(recoveryPage, recoveryWindow);
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(recoveryPage, "OnAppearing")));
                    Require(IssuedElements(recoveryPage).OfType<Label>().Single(x => x.AutomationId == "sr5-career-quality-summary").IsVisible,
                        "SETUP: original owner could not view the retained review.");
                    owners.Set(new OwnerScope("quality-choice-other"));
                    owners.Set(OwnerScope.LocalSingleUser);
                    // Do not refresh first: callbacks must reject the lost owner themselves.
                    levelPicker.SelectedIndex = (levelPicker.SelectedIndex + 1) % currentFamily.Options.Count;
                    qualityPicker.SelectedIndex = (qualityPicker.SelectedIndex + 1) % currentGroups.Count;
                    search.Text = "no quality should match this stale search";
                    IssuedElements(recoveryPage).OfType<SearchBar>().Single().Text = "late recovery search after owner ABA";
                    Require(!IssuedElements(recoveryPage).OfType<Label>().Single(x => x.AutomationId == "sr5-career-quality-summary").IsVisible
                        && !IssuedElements(recoveryPage).OfType<Picker>().Any(picker => picker.IsVisible || picker.Items.Count != 0)
                        && !IssuedElements(recoveryPage).OfType<Button>().Any(button => button.IsVisible)
                        && recoveryBackend.Read() == recoveryBytes, "Owner ABA exposed another owner's review or changed its journal.");
                    IssuedPageLifecycle(recoveryPage, "OnDisappearing");
                    Require(ReferenceEquals(SelectedCareerQualityQuote(stale), heldSelection)
                        && search.Text == heldSearch && !search.IsEnabled
                        && qualityPicker.SelectedIndex == -1 && levelPicker.SelectedIndex == -1
                        && qualityPicker.Items.Count == 0 && levelPicker.Items.Count == 0
                        && !qualityPicker.IsEnabled && !levelPicker.IsEnabled
                        && !IssuedElements(stale).OfType<Button>().Single(x => x.AutomationId == "sr5-career-quality-review").IsVisible
                        && savedBytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(files.Get(runtime.Id).Value))
                        && string.IsNullOrEmpty(backend.Read()), "Owner ABA changed selection, revived admission or modified retained bytes.");
                    IssuedPageLifecycle(stale, "OnDisappearing");
                }
            }
            Require(owners.ActiveLeases == 0, "Quality choices retained an owner lease.");
            ui.AssertHealthy();
            Console.WriteLine("PASS Career quality choices: exact admitted families/levels, hidden blocked authority, retained unavailable review, explicit superseded review discard, actual level 0→1→2 handlers, reconstructed receipt/no replay, per-instance removals and owner ABA callbacks");
        });
    }

    private static async Task AssertCareerQualityLaterReceiptAsync(string contentRoot, IssuedPageUiContext ui)
    {
        foreach (bool lostAcknowledgement in new[] { false, true })
        {
            var owners = new ControlledLinkedOwner();
            owners.Set(OwnerScope.LocalSingleUser);
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                careerQualityWorkspaceFactory: client => new AndroidCareerQualityAtomicWorkspace(client));
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.LoadRunnerAsync($"""
                <character><name>Quality history</name><gameedition>SR5</gameedition>
                <settings>{CharacterCreationBootstrapProfiles.PrioritySettingsProfileId}</settings>
                <metatype>Human</metatype><metatypeguid>a53d885d-a4a4-443d-b6a6-b0a55b0a96c7</metatypeguid>
                <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                <created>True</created><karma>100</karma><nuyen>1000</nuyen>
                <qualities/><improvements/><contacts/><expenses/><notes>Original notes</notes></character>
                """);
            var presenter = new RunnerSessionSr5CareerQualityPresenter(runtime.Coordinator);
            var authority = new Sr5CareerQualityCoordinator(presenter, presenter);
            var editor = (await authority.PrepareAsync())!;
            var quote = editor.Quotes.Single(row => row.Definition.Name == "Erased"
                && row.Operation == CharacterCareerQualityOperation.AcquireLevel);
            var draft = await authority.ReviewAsync(editor, quote, Guid.NewGuid(), new DateTime(2026, 12, 21, 12, 0, 0));
            var backend = new MemoryBackend();
            var ownerBackend = new MemoryBackend();
            var live = new Sr5CareerQualityLiveCheckpointAuthority(presenter, editor, () => presenter.Binding);
            var journal = new Sr5CareerQualityCheckpointStore(backend, live, new Sr5CareerMutationOwnerStore(ownerBackend));
            Require(journal.TryCreate(Sr5CareerQualityCheckpoint.FromDraft(draft), out var retained, out var blocker), blocker);
            Require(journal.TryBeginApply(Sr5CareerQualityCheckpointCas.From(retained), out retained, out blocker), blocker);
            var applied = await authority.ApplyAsync(draft, retained, journal);
            Require(applied.Status == Sr5CareerQualityApplyStatus.Applied && applied.Receipt is not null,
                "SETUP: real quality purchase was not saved.");
            if (!lostAcknowledgement)
                Require(journal.TryRecordAuthoritativeResolution(Sr5CareerQualityCheckpointCas.From(retained),
                    applied.Resolution, out retained, out blocker), blocker);

            var files = new FileWorkspaceStore(runtime.StateDirectory);
            var originalEntry = files.Get(runtime.Id).Value!.Document.AuxiliaryState.CharacterCareerQualityTransactions!
                .Single(row => row.Plan.TransactionId == draft.TransactionId);
            string originalHistory = JsonSerializer.Serialize(originalEntry);
            Require(CharacterCareerQualityRules.TryPlan(quote, quote.LogicalRevision, quote.SourceRevision,
                quote.RuleDigest, quote.Binding.RuntimeFingerprint, quote.Binding.ContentDigest,
                draft.ExpectedWorkspaceRevision, draft.ExpectedSavedRevision, true, false,
                draft.TransactionId, draft.ExpenseDateLocal.AddMinutes(1), out var conflictingPlan),
                "SETUP: coherent conflicting operation could not be planned.");
            Sr5CareerQualityRecoveryResolution? previous = null;
            for (int saves = 1; saves <= 2; saves++)
            {
                var state = runtime.Coordinator.State;
                Require(await runtime.Coordinator.ApplyCharacterNotesEditAsync(new(runtime.Id, state.ContentRevision,
                    $"Later ordinary save {saves}", string.Empty, string.Empty) { OriginalOwner = state.DisplayOwnerContext }),
                    "SETUP: real later Notes save failed.");
                var saved = files.Get(runtime.Id).Value!;
                Require(saved.ContentRevision == draft.ExpectedWorkspaceRevision + 1 + saves
                    && saved.SavedRevision == saved.ContentRevision
                    && JsonSerializer.Serialize(saved.Document.AuxiliaryState.CharacterCareerQualityTransactions!
                        .Single(row => row.Plan.TransactionId == draft.TransactionId)) == originalHistory,
                    "The ordinary save changed or lost the original operation history.");
                byte[] savedBytes = JsonSerializer.SerializeToUtf8Bytes(saved);
                string journalBytes = backend.Read(), ownerBytes = ownerBackend.Read();
                var reopened = new RunnerSessionSr5CareerQualityPresenter(runtime.Coordinator);
                var observed = new QualityHistoryReadPresenter(reopened);
                var currentAuthority = new Sr5CareerQualityCoordinator(observed, reopened);
                var currentEditor = (await currentAuthority.PrepareAsync())!;
                Sr5CareerRunnerBinding? bindingOverride = null;
                Guid? ownerOverride = null;
                var currentOwner = new QualityDiscardOwner(() => ownerOverride ?? reopened.CurrentOwnerId);
                var currentLive = new Sr5CareerQualityLiveCheckpointAuthority(currentOwner, currentEditor,
                    () => bindingOverride ?? reopened.Binding);
                var currentJournal = new Sr5CareerQualityCheckpointStore(backend, currentLive,
                    new Sr5CareerMutationOwnerStore(ownerBackend));
                Require(currentJournal.TryRead(out retained, out blocker), blocker);
                var cas = Sr5CareerQualityCheckpointCas.From(retained);
                Require(currentLive.OwnsCurrentRunner(retained)
                    && !currentLive.OwnsResolution(retained, Sr5CareerQualityRecoveryStatus.NotAppliedVerified)
                    && !currentEditor.RecoverableReceipts.Any(row => row.TransactionId == draft.TransactionId)
                    && (await reopened.ReadRecoverySnapshotAsync(default))!.PersistedReceipts
                        .Count(row => row.Receipt.TransactionId == draft.TransactionId) == 1,
                    "SETUP: later history must exist independently of current actionable receipts.");
                Require(!currentJournal.TryDeleteApplied(cas, applied.Receipt!, out _),
                    "The old receipt acknowledged a later revision without fresh history evidence.");
                if (lostAcknowledgement)
                {
                    bool dispatchRejected = false;
                    try { using var lease = await currentJournal.AcquireDurableApplyingLeaseAsync(retained, default); }
                    catch (InvalidOperationException) { dispatchRejected = true; }
                    Require(dispatchRejected, "Later read-only recovery admitted another dispatch lease.");
                }
                if (previous is not null)
                {
                    Require(!currentJournal.TryDeleteApplied(cas, previous.Receipt!, out _)
                        && (!lostAcknowledgement || !currentJournal.TryRecordAuthoritativeResolution(cas, previous, out _, out _)),
                        "Evidence from an earlier clean revision was reused after another save.");
                }

                string[] faults = !lostAcknowledgement && saves == 2
                    ? ["missing history", "duplicate history", "reserved history", "wrong operation", "lookup unavailable", "changed readback"]
                    : [];
                foreach (string fault in faults)
                {
                    int reads = 0;
                    observed.Snapshot = snapshot => fault switch
                    {
                        "missing history" => snapshot with { PersistedReceipts = [] },
                        "duplicate history" => snapshot with { PersistedReceipts = [.. snapshot.PersistedReceipts, .. snapshot.PersistedReceipts] },
                        "reserved history" => snapshot with { PersistedReceipts = [], ReservedTransactionIds = [draft.TransactionId] },
                        "changed readback" when ++reads == 2 => snapshot with { PersistedReceipts = [] },
                        _ => snapshot
                    };
                    observed.Recovery = result => fault switch
                    {
                        "wrong operation" => result with { Entry = result.Entry! with { Plan = conflictingPlan } },
                        "lookup unavailable" => new(CharacterCareerQualityCommitOutcome.Unavailable),
                        _ => result
                    };
                    bool rejected = false;
                    try { rejected = (await currentAuthority.ResolveAsync(retained)).Status == Sr5CareerQualityRecoveryStatus.OutcomeUnknown; }
                    catch (InvalidOperationException) { rejected = true; }
                    Require(rejected && backend.Read() == journalBytes && ownerBackend.Read() == ownerBytes
                        && savedBytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(files.Get(runtime.Id).Value)),
                        $"Incomplete/conflicting historical evidence was accepted or wrote data ({fault}).");
                }
                observed.Snapshot = null;
                observed.Recovery = null;
                if (!lostAcknowledgement && saves == 2)
                {
                    var changedDraft = draft with { ExpenseDateLocal = draft.ExpenseDateLocal.AddMinutes(1) };
                    var changedInput = retained with { Draft = changedDraft, IdempotencyKey = changedDraft.ActionPlan.IdempotencyKey };
                    Require(changedInput.IsStructurallyValid()
                        && (await currentAuthority.ResolveAsync(changedInput)).Status == Sr5CareerQualityRecoveryStatus.OutcomeUnknown,
                        "The original operation lookup accepted a different expense input with the same transaction ID.");
                }
                var resolution = await currentAuthority.ResolveAsync(retained);
                Require(resolution.Status == Sr5CareerQualityRecoveryStatus.AppliedVerified
                    && JsonSerializer.Serialize(resolution.Receipt) == JsonSerializer.Serialize(originalEntry.Receipt)
                    && observed.RecoveryCalls > 0 && observed.SnapshotCalls > 0,
                    "Later recovery did not independently verify the unchanged original operation and historical receipt.");
                var receipt = resolution.Receipt!;
                Require(!currentJournal.TryDeleteApplied(cas, receipt with { }, out _),
                    "A receipt copy acquired acknowledgement authority without the fresh observation.");
                foreach (var invalid in new[]
                {
                    reopened.Binding with { IsDirty = true },
                    reopened.Binding with { SavedRevision = reopened.Binding.SavedRevision - 1 },
                    reopened.Binding with { WorkspaceId = new("foreign-quality-runner") },
                    reopened.Binding with { Error = "Synthetic unavailable runner" }
                })
                {
                    bindingOverride = invalid;
                    Require(!currentJournal.TryDeleteApplied(cas, receipt, out _)
                        && (!lostAcknowledgement || !currentJournal.TryRecordAuthoritativeResolution(cas, resolution, out _, out _)),
                        "Historical evidence crossed a dirty, foreign, unsaved or unavailable runner fence.");
                }
                bindingOverride = null;
                ownerOverride = Guid.NewGuid();
                Require(!currentJournal.TryDeleteApplied(cas, receipt, out _)
                    && (!lostAcknowledgement || !currentJournal.TryRecordAuthoritativeResolution(cas, resolution, out _, out _)),
                    "Historical evidence crossed the authenticated owner fence.");
                ownerOverride = null;
                bool undoRejected = false;
                try { await currentAuthority.CorrectAsync(retained, receipt, Guid.NewGuid(), "Later undo must fail"); }
                catch (InvalidOperationException) { undoRejected = true; }
                Require(undoRejected && observed.ConfirmCalls == 0 && observed.CorrectionCalls == 0
                    && backend.Read() == journalBytes && ownerBackend.Read() == ownerBytes
                    && savedBytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(files.Get(runtime.Id).Value)),
                    "Historical recovery replayed, enabled a later undo, or changed retained state.");
                previous = resolution;
                if (saves == 2)
                {
                    if (lostAcknowledgement)
                        Require(currentJournal.TryRecordAuthoritativeResolution(cas, resolution, out retained, out blocker), blocker);
                    foreach (var (language, recoveryCopy, viewCopy) in new[]
                    {
                        ("en-GB", "Your quality change is saved. View the saved result.", "View saved result"),
                        ("de-AT", "Die Änderung ist gespeichert. Gespeichertes Ergebnis ansehen.", "Gespeichertes Ergebnis ansehen"),
                        ("es-ES", "Se ha guardado el cambio de cualidad. Consulta el resultado guardado.", "Ver resultado guardado")
                    })
                    {
                        using var culture = new QualityTestCulture(language);
                        var choose = new Sr5CareerQualityWizardPage(runtime.Coordinator, currentEditor,
                            currentAuthority, currentJournal, currentLive);
                        var chooseNavigation = new NavigationPage(new ContentPage());
                        await chooseNavigation.PushAsync(choose, false);
                        var chooseWindow = new Window(chooseNavigation);
                        using var chooseDialogs = new QualityPageDialogs(choose, chooseWindow);
                        await AppearQualityPageAsync(ui, choose);
                        Require(chooseNavigation.CurrentPage is Sr5CareerQualityReceiptPage,
                            "SETUP: historical quality recovery did not open its saved result.");
                        IssuedPageLifecycle(choose, "OnDisappearing");
                        await chooseNavigation.PopAsync(false);
                        await AppearQualityPageAsync(ui, choose);
                        var recovery = MinimalVisible(choose).OfType<Label>()
                            .Single(label => label.AutomationId == "sr5-career-quality-recovery");
                        var view = MinimalVisible(choose).OfType<Button>()
                            .Single(button => button.AutomationId == "sr5-career-quality-view-receipt");
                        Require(ReferenceEquals(chooseNavigation.CurrentPage, choose)
                            && recovery.Text == recoveryCopy && view.IsEnabled && view.Text == viewCopy,
                            $"Applied quality guidance must direct to the saved result without promising an expired undo ({language}).");
                        IssuedPageLifecycle(choose, "OnDisappearing");
                    }
                    var home = new ContentPage();
                    var nav = new NavigationPage(home);
                    var window = new Window(nav);
                    var history = new Sr5CareerQualityReceiptPage(runtime.Coordinator, receipt, retained,
                        currentAuthority, currentJournal, currentLive);
                    await nav.PushAsync(history, false);
                    using (var dialogs = new QualityPageDialogs(history, window))
                    {
                        await AppearQualityPageAsync(ui, history);
                        Require(QualityButton(history, "acknowledge").IsEnabled && !QualityButton(history, "correct").IsEnabled,
                            "Freshly verified history must allow acknowledgement alone.");
                        await QueuedQualityClickAsync(ui, QualityButton(history, "acknowledge"));
                        Require(ReferenceEquals(nav.CurrentPage, home) && dialogs.AlertCount == 0 && dialogs.PromptCount == 0,
                            "Acknowledging the original saved receipt did not return to Career.");
                    }
                    if (IssuedPageField<int>(history, "_subscribed") != 0) IssuedPageLifecycle(history, "OnDisappearing");
                    Require(string.IsNullOrEmpty(backend.Read()) && string.IsNullOrEmpty(ownerBackend.Read())
                        && savedBytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(files.Get(runtime.Id).Value)),
                        "Acknowledgement changed the runner or failed to release the quality action.");
                    var next = currentEditor.Quotes.First(row => row.CanApply);
                    var nextDraft = await new Sr5CareerQualityCoordinator(reopened, reopened).ReviewAsync(
                        currentEditor, next, Guid.NewGuid(), DateTime.Now);
                    Require(currentJournal.TryCreate(Sr5CareerQualityCheckpoint.FromDraft(nextDraft), out var nextReview, out blocker), blocker);
                    Require(currentJournal.TryDeleteReviewed(nextReview, out blocker), blocker);
                    var observedBinding = reopened.Binding;
                    owners.Set(new OwnerScope("quality-history-other"));
                    owners.Set(OwnerScope.LocalSingleUser);
                    Require(!Sr5CareerQualityCoordinator.HasSavedReceiptEvidence(retained, receipt, observedBinding),
                        "Owner ABA revived historical acknowledgement evidence from the original owner session.");
                }
            }
        }
        Console.WriteLine("PASS quality historical acknowledgement: real later Notes saves, independent operation/history lookup, lost acknowledgement, stale/foreign/incomplete evidence rejected, no replay or later undo");
    }

    private sealed class QualityHistoryReadPresenter(ISr5CareerQualityPresenter inner) : ISr5CareerQualityPresenter
    {
        internal Func<CareerQualityAuthoritySnapshot, CareerQualityAuthoritySnapshot>? Snapshot;
        internal Func<CharacterCareerQualityCommitResult, CharacterCareerQualityCommitResult>? Recovery;
        internal int SnapshotCalls, RecoveryCalls, ConfirmCalls, CorrectionCalls;
        public Sr5CareerRunnerBinding Binding => inner.Binding;
        public Task<CareerQualityEditorState?> LoadAsync(CancellationToken ct) => inner.LoadAsync(ct);
        public Task<CareerQualityReview> ReviewAsync(CareerQualityDraft draft, CancellationToken ct) => inner.ReviewAsync(draft, ct);
        public async Task<CareerQualityAuthoritySnapshot?> ReadRecoverySnapshotAsync(CancellationToken ct)
        {
            SnapshotCalls++;
            var snapshot = await inner.ReadRecoverySnapshotAsync(ct);
            return snapshot is null ? null : Snapshot?.Invoke(snapshot) ?? snapshot;
        }
        public async Task<CharacterCareerQualityCommitResult?> RecoverReceiptAsync(CharacterCareerQualityPlan plan, CancellationToken ct)
        {
            RecoveryCalls++;
            var recovered = await inner.RecoverReceiptAsync(plan, ct);
            return recovered is null ? null : Recovery?.Invoke(recovered) ?? recovered;
        }
        public Task<CareerQualityConfirmation> ConfirmAndRefreshAsync(CareerQualityReview review, Guid id, DateTime date, CancellationToken ct)
        { ConfirmCalls++; throw new InvalidOperationException("Recovery must never dispatch a quality write."); }
        public Task<CareerQualityCorrectionConfirmation> CorrectAndRefreshAsync(CareerQualityCorrectionRequest request, CancellationToken ct)
        { CorrectionCalls++; throw new InvalidOperationException("Historical acknowledgement must never dispatch an undo."); }
    }

    private static async Task AssertCareerQualitySupersededReviewAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, QualityReadFaultBackend backend, MemoryBackend ownerBackend,
        Sr5CareerQualityCheckpoint retained)
    {
        var files = new FileWorkspaceStore(runtime.StateDirectory);
        byte[] savedBytes = JsonSerializer.SerializeToUtf8Bytes(files.Get(runtime.Id).Value);
        string retainedBytes = backend.Read();
        var presenter = new RunnerSessionSr5CareerQualityPresenter(runtime.Coordinator);
        var authority = new Sr5CareerQualityCoordinator(presenter, presenter);
        var editor = (await authority.PrepareAsync())!;
        Guid? ownerOverride = null;
        Sr5CareerRunnerBinding? bindingOverride = null;
        var owner = new QualityDiscardOwner(() => ownerOverride ?? presenter.CurrentOwnerId);
        var live = new Sr5CareerQualityLiveCheckpointAuthority(owner, editor,
            () => bindingOverride ?? presenter.Binding);
        var journal = new Sr5CareerQualityCheckpointStore(backend, live, new Sr5CareerMutationOwnerStore(ownerBackend));
        Require(editor.WorkspaceRevision > retained.Draft.ExpectedWorkspaceRevision
            && journal.TryRead(out var restored, out _) && restored.MatchesActionDraft(retained.Draft)
            && !restored.TryResume(editor, out _, out _) && !live.OwnsReviewed(restored)
            && !journal.TryBeginApply(Sr5CareerQualityCheckpointCas.From(restored), out _, out _)
            && live.OwnsDiscardableReviewed(restored),
            "A superseded review must remain unresumable and unconfirmable, with discard-only authority.");
        Require(string.IsNullOrEmpty(ownerBackend.Read()), "SETUP: completed save retained a mutation owner.");

        // The new exception must not admit a different account/editor, dirty or
        // rolled-back runner, incomplete authority, or a previously sent action.
        foreach (var invalidEditor in new[]
        {
            editor with { OwnerId = "quality-discard-other" },
            editor with { WorkspaceRevision = retained.Draft.ExpectedWorkspaceRevision,
                SavedRevision = retained.Draft.ExpectedSavedRevision },
            editor with { OmittedCandidateCount = 1 },
            editor with { OmittedReceiptCount = 1 }
        })
        {
            var invalidLive = new Sr5CareerQualityLiveCheckpointAuthority(presenter, invalidEditor, () => presenter.Binding);
            var invalidJournal = new Sr5CareerQualityCheckpointStore(backend, invalidLive, new Sr5CareerMutationOwnerStore(ownerBackend));
            Require(!invalidJournal.TryDeleteReviewed(retained, out _), "An invalid fresh editor discarded a retained review.");
        }
        foreach (var invalidBinding in new[]
        {
            presenter.Binding with { IsDirty = true },
            presenter.Binding with { SavedRevision = editor.SavedRevision - 1 },
            presenter.Binding with { ContentRevision = retained.Draft.ExpectedWorkspaceRevision - 1,
                SavedRevision = retained.Draft.ExpectedSavedRevision - 1 },
            presenter.Binding with { WorkspaceId = null },
            presenter.Binding with { Created = false },
            presenter.Binding with { GameEdition = "SR6" },
            presenter.Binding with { Error = "Unavailable" }
        })
        {
            bindingOverride = invalidBinding;
            Require(!journal.TryDeleteReviewed(retained, out _), "A foreign or unsaved runner discarded a retained review.");
        }
        bindingOverride = null;
        foreach (var sent in new[]
        {
            retained with { Version = 3 },
            retained with { Version = 2, Phase = Sr5CareerCheckpointPhase.Applying },
            retained with { Version = 3, Phase = Sr5CareerCheckpointPhase.Applied }
        })
        {
            string sentBytes = JsonSerializer.Serialize(sent);
            backend.Write(sentBytes);
            Require(!journal.TryDeleteReviewed(sent, out _) && backend.Read() == sentBytes,
                "A sent or resolved action used the never-submitted discard exception.");
        }
        backend.Write(retainedBytes);
        var unresolved = new Sr5CareerMutationOwner(Sr5CareerMutationOwner.CurrentSchemaVersion,
            Sr5CareerMutationDomains.QualityChange, editor.WorkspaceId.Value, retained.Draft.OwnerId,
            Guid.NewGuid(), 2, editor.WorkspaceRevision, retained.IdempotencyKey);
        foreach (string unresolvedBytes in new[] { JsonSerializer.Serialize(unresolved), "unreadable mutation owner" })
        {
            ownerBackend.Write(unresolvedBytes);
            Require(!journal.TryDeleteReviewed(retained, out _) && ownerBackend.Read() == unresolvedBytes,
                "Discard bypassed an unresolved or uncertain shared mutation owner.");
        }
        ownerBackend.Remove();
        Require(new Sr5CareerMutationOwnerStore(ownerBackend).TryRunWhenUnowned(
            () => (!journal.TryDeleteReviewed(retained, out _), string.Empty), out _),
            "Discard bypassed shared mutation exclusion.");

        // Ownership must be checked after the durable read, inside the gate.
        var readGate = backend.HoldNextRead();
        Task<bool> deletion = Task.Run(() => journal.TryDeleteReviewed(retained, out _));
        try
        {
            await readGate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            ownerOverride = Guid.NewGuid();
        }
        finally { readGate.Release.TrySetResult(); }
        Require(!await deletion.WaitAsync(TimeSpan.FromSeconds(10)), "An owner switch during the CAS read admitted deletion.");
        ownerOverride = null;
        AssertUnchanged();
        backend.ReadFailures = 1;
        Require(!journal.TryDeleteReviewed(retained, out _), "An unreadable checkpoint admitted discard.");
        AssertUnchanged();

        var page = new Sr5CareerQualityWizardPage(runtime.Coordinator, editor, authority, journal, live);
        var navigation = new NavigationPage(new ContentPage());
        await navigation.PushAsync(page, false);
        var window = new Window(navigation);
        bool confirm = false;
        Action? duringConfirmation = null;
        using var alerts = new IssuedPageAlerts(page, window, args =>
        {
            duringConfirmation?.Invoke();
            args.SetResult(confirm);
        });
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        var discard = IssuedElements(page).OfType<Button>().Single(button => button.AutomationId == "sr5-career-quality-abandon-reviewed");
        Require(discard.IsVisible && discard.IsEnabled
            && !IssuedElements(page).OfType<Picker>().Any(picker => picker.IsVisible || picker.Items.Count != 0)
            && !IssuedElements(page).OfType<Button>().Any(button => button.IsVisible
                && button.AutomationId is "sr5-career-quality-review" or "sr5-career-quality-resume"
                    or "sr5-career-quality-resolve-outcome" or "sr5-career-quality-view-receipt")
            && string.IsNullOrEmpty(IssuedElements(page).OfType<Label>()
                .Single(label => label.AutomationId == "sr5-career-quality-summary").Text),
            "Reopening exposed a stale name/amount or an action other than explicit discard.");
        AssertUnchanged(); // Opening is never an implicit delete.
        await ClickDiscardAsync();
        AssertUnchanged(); // Keep leaves the exact checkpoint intact.
        confirm = true;
        int beforeDeparture = alerts.Titles.Count;
        duringConfirmation = () => IssuedPageLifecycle(page, "OnDisappearing");
        await ClickDiscardAsync();
        Require(alerts.Titles.Count == beforeDeparture + 1, "The review was not offered for explicit discard.");
        AssertUnchanged();
        duringConfirmation = null;
        await InvokePageActionAsync(page, "AbandonReviewedAsync");
        Require(alerts.Titles.Count == beforeDeparture + 1, "A departed page prompted again for discard.");
        AssertUnchanged();
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        Require(discard.IsVisible && discard.IsEnabled, "The returning owner could not revisit the unconfirmed review.");
        duringConfirmation = () => ownerOverride = Guid.NewGuid();
        await ClickDiscardAsync();
        ownerOverride = null;
        AssertUnchanged();
        IssuedPageLifecycle(page, "Refresh");
        Require(discard.IsVisible && discard.IsEnabled, "The account-switch check did not leave a usable review.");
        duringConfirmation = () => bindingOverride = presenter.Binding with { WorkspaceId = null };
        await ClickDiscardAsync();
        bindingOverride = null;
        AssertUnchanged();
        IssuedPageLifecycle(page, "Refresh");
        Require(discard.IsVisible && discard.IsEnabled, "The runner-switch check did not leave a usable review.");

        var swapped = Sr5CareerQualityCheckpoint.FromDraft(retained.Draft with { TransactionId = Guid.NewGuid() });
        string swappedBytes = JsonSerializer.Serialize(swapped);
        duringConfirmation = () => backend.Write(swappedBytes);
        await ClickDiscardAsync();
        Require(backend.Read() == swappedBytes, "Confirmation deleted or rewrote a replacement checkpoint.");
        backend.Write(retainedBytes);
        duringConfirmation = null;
        await ClickDiscardAsync();
        Require(string.IsNullOrEmpty(backend.Read()) && !discard.IsVisible
            && SelectedCareerQualityQuote(page) is { } selected && editor.Quotes.Contains(selected)
            && MinimalVisible(page).OfType<Picker>().Any(picker => picker.IsEnabled)
            && !journal.TryDeleteReviewed(retained, out _),
            "Explicit discard did not restore the current editor or could be repeated.");
        int alertsAfterDiscard = alerts.Titles.Count;
        await InvokePageActionAsync(page, "AbandonReviewedAsync");
        Require(alerts.Titles.Count == alertsAfterDiscard && string.IsNullOrEmpty(backend.Read()),
            "A duplicate discard prompted again or recreated the retired review.");

        // A new choice must actually review at the newer revision. Its normal,
        // still-current discard must also continue to work through the page.
        var review = MinimalVisible(page).OfType<Button>().Single(button => button.AutomationId == "sr5-career-quality-review");
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)review).SendClicked()));
        Require(navigation.CurrentPage is Sr5CareerQualityReviewPage
            && journal.TryRead(out var fresh, out _) && fresh.Draft.ExpectedWorkspaceRevision == editor.WorkspaceRevision
            && fresh.Draft.TransactionId != retained.Draft.TransactionId && live.OwnsReviewed(fresh),
            "The next selection reused the retired review or its stale editor.");
        IssuedPageLifecycle(page, "OnDisappearing");
        await navigation.PopAsync(false);
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        await ClickDiscardAsync();
        Require(string.IsNullOrEmpty(backend.Read()) && string.IsNullOrEmpty(ownerBackend.Read())
            && savedBytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(files.Get(runtime.Id).Value)),
            "Discard/review changed saved runner bytes, claimed a mutation, or broke current review discard.");
        IssuedPageLifecycle(page, "OnDisappearing");

        Task ClickDiscardAsync() => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)discard).SendClicked()));
        void AssertUnchanged() => Require(backend.Read() == retainedBytes && string.IsNullOrEmpty(ownerBackend.Read())
            && savedBytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(files.Get(runtime.Id).Value)),
            "A rejected discard changed the checkpoint, shared owner, or saved runner bytes.");
    }

    private sealed class QualityDiscardOwner(Func<Guid> currentOwner) : ISr5CareerCheckpointOwnerAuthority
    {
        public Guid CurrentOwnerId => currentOwner();
    }

    private static void AssertCareerQualitySearch(Sr5CareerQualityWizardPage page,
        CareerQualityEditorState editor, CharacterCareerQualityQuote selected)
    {
        T Element<T>(string id) where T : Element => IssuedElements(page).OfType<T>()
            .Single(element => element.AutomationId == id);
        var search = Element<SearchBar>("sr5-career-quality-search");
        var qualities = Element<Picker>("sr5-career-quality-picker");
        var levels = Element<Picker>("sr5-career-quality-level-picker");
        var summary = Element<Label>("sr5-career-quality-summary");
        var review = Element<Button>("sr5-career-quality-review");
        Require(search.IsVisible && search.IsEnabled, "Long admitted catalog has no editable search.");
        search.Text = string.Empty;
        int fullCount = qualities.Items.Count;
        SelectCareerQualityQuote(page, editor, selected);
        string qualityLabel = qualities.Items[qualities.SelectedIndex];
        string levelLabel = levels.Items[levels.SelectedIndex];
        string selectedSummary = summary.Text;
        string localized = QualityCatalogStrings.Name(selected.Definition.SourceId, selected.Definition.Name);
        foreach (string query in new[] { "  " + selected.Definition.Name.ToUpperInvariant() + "  ", localized })
        {
            search.Text = query;
            Require(qualities.Items.Count > 0 && qualities.Items.Count < fullCount
                && ReferenceEquals(SelectedCareerQualityQuote(page), selected)
                && qualities.Items[qualities.SelectedIndex] == qualityLabel
                && levels.Items[levels.SelectedIndex] == levelLabel && summary.Text == selectedSummary && review.IsEnabled,
                "Original/localized filtering changed the label, exact selected level/operation or summary.");
            search.Text = string.Empty;
            Require(qualities.Items.Count == fullCount && ReferenceEquals(SelectedCareerQualityQuote(page), selected)
                && qualities.Items[qualities.SelectedIndex] == qualityLabel && levels.Items[levels.SelectedIndex] == levelLabel,
                "Clearing search changed an exact retained choice or its stable labels.");
        }
        search.Text = "no-such-quality-2969";
        Require(qualities.Items.Count == 0 && qualities.SelectedIndex == -1 && levels.SelectedIndex == -1
            && SelectedCareerQualityQuote(page) is null && !review.IsEnabled && search.IsEnabled
            && summary.Text == CreationFlowStrings.Get("Qualities.NoMatches", "No matching qualities"),
            "Empty matches retained a hidden reviewable choice or did not explain how the list is empty.");
        search.Text = string.Empty;
        Require(qualities.Items.Count == fullCount && qualities.SelectedIndex == -1
            && SelectedCareerQualityQuote(page) is null && !review.IsEnabled,
            "Clearing search silently chose a quality after the prior choice was filtered out.");
        search.Text = localized;
        Require(qualities.Items.Count > 0 && qualities.SelectedIndex == -1 && !review.IsEnabled,
            "A matching result was selected without an intentional choice.");
        SelectCareerQualityQuote(page, editor, selected);
        Require(summary.Text == selectedSummary && levels.Items[levels.SelectedIndex] == levelLabel,
            "Explicitly restoring a filtered choice lost the selected operation.");

        var other = Sr5CareerQualityWizardPage.SelectableChoices(editor).Select(group => group.Options[0])
            .First(quote => !QualityCatalogStrings.MatchesSearch(selected.Definition.SourceId,
                selected.Definition.Name, null, quote.Definition.Name));
        search.Text = other.Definition.Name;
        Require(qualities.Items.Count > 0 && qualities.SelectedIndex == -1
            && SelectedCareerQualityQuote(page) is null && !review.IsEnabled,
            "A nonempty filter silently switched to its first quality.");
        SelectCareerQualityQuote(page, editor, other);
        Require(summary.Text == $"{Sr5CareerQualityWizardPage.KarmaChangeLabel(other.CharacterKarmaDelta)} · Karma {other.AvailableKarma} → {other.AvailableKarma + other.CharacterKarmaDelta}",
            "A changed filtered choice displayed another operation's summary.");
        search.Text = string.Empty;
        Require(ReferenceEquals(SelectedCareerQualityQuote(page), other), "Clearing search lost the changed choice.");
        SelectCareerQualityQuote(page, editor, selected);
        search.Text = localized; // Exercise the real review/confirmation with a filtered picker.
    }

    private static async Task AssertCareerQualitySearchCatalogAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, CareerQualityEditorState editor, Sr5CareerQualityCoordinator authority,
        Sr5CareerQualityCheckpointStore journal, ISr5CareerQualityCheckpointAuthority live)
    {
        var groups = Sr5CareerQualityWizardPage.SelectableChoices(editor);
        Require(groups.Count > 10, "SETUP: quality search requires a long actual Core catalog.");
        foreach (string language in new[] { "en-GB", "de-AT", "es-ES" })
        {
            using var culture = new QualityTestCulture(language);
            var selected = groups.Select(group => group.Options[0]).FirstOrDefault(quote =>
                QualityCatalogStrings.Name(quote.Definition.SourceId, quote.Definition.Name) != quote.Definition.Name)
                ?? groups[0].Options[0];
            Require(language != "de-AT"
                || QualityCatalogStrings.Name(selected.Definition.SourceId, selected.Definition.Name) != selected.Definition.Name,
                "SETUP: German search must exercise an actually translated quality name.");
            var page = new Sr5CareerQualityWizardPage(runtime.Coordinator, editor, authority, journal, live);
            var navigation = new NavigationPage(new ContentPage());
            await navigation.PushAsync(page, false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            Require(MinimalVisible(page).OfType<SearchBar>().Single().Placeholder
                == CreationFlowStrings.Get("Qualities.Search", "Search qualities"), "Search placeholder bypassed localization.");
            AssertCareerQualitySearch(page, editor, selected);
            Require(MinimalVisible(page).OfType<Picker>().Single(x => x.AutomationId == "sr5-career-quality-picker")
                .Items.Any(label => label.Contains(QualityCatalogStrings.Name(selected.Definition.SourceId, selected.Definition.Name), StringComparison.Ordinal)),
                "Filtered quality labels did not use the localized catalog name.");
            IssuedPageLifecycle(page, "OnDisappearing");
        }
        var shortEditor = editor with { Quotes = groups.Take(10).SelectMany(group => group.Options).ToArray() };
        var shortPage = new Sr5CareerQualityWizardPage(runtime.Coordinator, shortEditor, authority, journal, live);
        var shortNavigation = new NavigationPage(new ContentPage());
        await shortNavigation.PushAsync(shortPage, false);
        var shortWindow = new Window(shortNavigation);
        using var shortAlerts = new IssuedPageAlerts(shortPage, shortWindow);
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(shortPage, "OnAppearing")));
        Require(!IssuedElements(shortPage).OfType<SearchBar>().Single().IsVisible
            && IssuedElements(shortPage).OfType<Picker>().Single(x => x.AutomationId == "sr5-career-quality-picker").Items.Count == 10,
            "A short picker should remain simple.");
        IssuedPageLifecycle(shortPage, "OnDisappearing");
        var incomplete = new Sr5CareerQualityWizardPage(runtime.Coordinator,
            editor with { OmittedCandidateCount = 1 }, authority, journal, live);
        Require(!IssuedElements(incomplete).OfType<SearchBar>().Single().IsEnabled
            && IssuedElements(incomplete).OfType<Picker>().Single(x => x.AutomationId == "sr5-career-quality-picker").Items.Count == 0,
            "Search weakened the full-catalog omission fence.");

        // Synthetic collisions belong to the display projection. Core definitions
        // remain unchanged for admission, filtering and exact page selection.
        var catalog = groups.GroupBy(group => group.Options[0].Definition.SourceId)
            .Select(source => source.First()).Take(11).ToArray();
        Require(catalog.Length == 11, "SETUP: need eleven distinct quality sources for display collisions.");
        var collisionLabels = Sr5CareerQualityWizardPage.CreateChoiceLabels(catalog.Select((group, index) =>
            (group, index < 2 ? "Search twin" : index == 2 ? "Search twin nearby" : $"Other quality {index}")).ToArray());
        Require(collisionLabels.Count == 11 && collisionLabels.Values.Distinct(StringComparer.Ordinal).Count() == 11
            && collisionLabels[catalog[0]] == "Search twin · " + Sr5CareerFlowStrings.Format("Option {0}", 1)
            && collisionLabels[catalog[1]] == "Search twin · " + Sr5CareerFlowStrings.Format("Option {0}", 2)
            && collisionLabels[catalog[2]] == "Search twin nearby",
            "Equal or similar display names conflated distinct source groups or lost their stable ordinals.");
        var original = catalog[0].Options[0];
        var renamed = original with { Definition = original.Definition with { Name = original.Definition.Name + " (display-only)" } };
        Require(Sr5CareerQualityWizardPage.SelectableChoices(editor with { Quotes = new[] { renamed } }).Count == 0,
            "Changing a Core definition name must not admit an incoherent quote.");

        var catalogEditor = editor with { Quotes = catalog.SelectMany(group => group.Options).ToArray() };
        Require(catalogEditor.Quotes.All(quote => CharacterCareerQualityRules.IsCoherent(quote)
                && Sr5CareerQualityDraft.EditorMatchesQuote(catalogEditor, quote)
                && editor.Quotes.Any(source => ReferenceEquals(source, quote)))
            && Sr5CareerQualityWizardPage.SelectableChoices(catalogEditor).Count == 11,
            "SETUP: search catalog must retain eleven admitted groups of original Core quotes.");
        var catalogPage = new Sr5CareerQualityWizardPage(runtime.Coordinator, catalogEditor, authority, journal, live);
        var catalogNavigation = new NavigationPage(new ContentPage());
        await catalogNavigation.PushAsync(catalogPage, false);
        var catalogWindow = new Window(catalogNavigation);
        using var catalogAlerts = new IssuedPageAlerts(catalogPage, catalogWindow);
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(catalogPage, "OnAppearing")));
        var picker = MinimalVisible(catalogPage).OfType<Picker>().Single(x => x.AutomationId == "sr5-career-quality-picker");
        var search = MinimalVisible(catalogPage).OfType<SearchBar>().Single();
        string[] labels = picker.Items.ToArray();
        Require(picker.Items.Count == 11 && labels.Distinct(StringComparer.Ordinal).Count() == 11,
            "The real catalog conflated distinct source groups.");
        foreach (var choice in catalog.Take(3))
        {
            var quote = choice.Options[0];
            AssertCareerQualitySearch(catalogPage, catalogEditor, quote);
            search.Text = string.Empty;
            Require(picker.Items.SequenceEqual(labels) && ReferenceEquals(SelectedCareerQualityQuote(catalogPage), quote),
                "Filtering changed stable catalog labels or switched their exact Core quote.");
        }
        IssuedPageLifecycle(catalogPage, "OnDisappearing");
    }

    private static async Task AssertCareerQualitySearchResumeAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, CareerQualityEditorState editor, CharacterCareerQualityQuote selected,
        Sr5CareerQualityCoordinator authority, Sr5CareerQualityCheckpointStore journal,
        ISr5CareerQualityCheckpointAuthority live)
    {
        var presenter = new RunnerSessionSr5CareerQualityPresenter(runtime.Coordinator);
        var observed = new DelayedCareerQualityReviewPresenter(presenter);
        var resumeAuthority = new Sr5CareerQualityCoordinator(observed, presenter);
        var page = new Sr5CareerQualityWizardPage(runtime.Coordinator, editor, resumeAuthority, journal, live);
        var navigation = new NavigationPage(new ContentPage());
        await navigation.PushAsync(page, false);
        var window = new Window(navigation);
        using var alerts = new IssuedPageAlerts(page, window);
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        var search = MinimalVisible(page).OfType<SearchBar>().Single();
        search.Text = "no-such-quality-before-resume";
        Require(SelectedCareerQualityQuote(page) is null, "SETUP: resume fixture needs an excluded choice.");
        var draft = await authority.ReviewAsync(editor, selected, Guid.NewGuid(), DateTime.Now);
        Require(journal.TryCreate(Sr5CareerQualityCheckpoint.FromDraft(draft), out var checkpoint, out var blocker), blocker);
        IssuedPageLifecycle(page, "OnDisappearing");
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        var restored = SelectedCareerQualityQuote(page);
        Require(restored is not null && Sr5CareerQualityCheckpoint.QuotesMatch(restored, selected)
            && !search.IsVisible && !search.IsEnabled && string.IsNullOrEmpty(search.Text)
            && VisibleCareerQualityChoices(page).Count
                == Sr5CareerQualityWizardPage.SelectableChoices(editor).Count,
            "An earlier filter erased the exact durable choice or limited resume authority.");
        search.Text = "no-such-quality-while-checkpointed";
        Require(string.IsNullOrEmpty(search.Text) && ReferenceEquals(SelectedCareerQualityQuote(page), restored),
            "A checkpointed review admitted a late search callback.");
        var resume = MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == "sr5-career-quality-resume");
        Require(resume.IsEnabled, "Full-catalog exact review cannot resume after an empty search.");
        var files = new FileWorkspaceStore(runtime.StateDirectory);
        byte[] before = JsonSerializer.SerializeToUtf8Bytes(files.Get(runtime.Id).Value);
        string retained = JsonSerializer.Serialize(checkpoint);
        foreach (string cover in new[] { "page", "modal", "retired" })
        {
            var covering = new ContentPage();
            long appearance = IssuedPageField<long>(page, "_appearanceGeneration");
            var proxy = (NavigationProxy)page.Navigation;
            var originalNavigation = proxy.Inner;
            // Delay Disappearing for stack covers: a queued click must also
            // check actual presentation while the old appearance is still live.
            if (cover == "page") await navigation.PushAsync(covering, false);
            else if (cover == "modal")
                proxy.Inner = new QualityResumeModalNavigation(navigation.Navigation.NavigationStack, covering);
            else IssuedPageLifecycle(page, "OnDisappearing");
            Require(cover == "retired" || IssuedPageField<int>(page, "_subscribed") != 0
                && IssuedPageField<long>(page, "_appearanceGeneration") == appearance,
                "Stack coverage must retain the accepted appearance to exercise navigation guards.");
            var stack = navigation.Navigation.NavigationStack.ToArray();
            var modals = page.Navigation.ModalStack.ToArray();
            resume.IsEnabled = true; // An already queued click may outlive its enabled state.
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)resume).SendClicked()));
            Require(navigation.Navigation.NavigationStack.SequenceEqual(stack)
                && page.Navigation.ModalStack.SequenceEqual(modals)
                && ReferenceEquals(navigation.CurrentPage, stack[^1])
                && journal.TryRead(out var held, out blocker) && JsonSerializer.Serialize(held) == retained
                && before.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(files.Get(runtime.Id).Value))
                && ReferenceEquals(SelectedCareerQualityQuote(page), restored)
                && observed.ReviewCalls == 0 && observed.ConfirmCalls == 0 && observed.CorrectionCalls == 0
                && alerts.Titles.Count == 0,
                $"A {cover}-covered stale Resume changed the stack, retained review, receipts or runner, or dispatched.");
            if (cover == "page") await navigation.PopAsync(false);
            else if (cover == "modal") proxy.Inner = originalNavigation;
            if (cover != "retired") IssuedPageLifecycle(page, "OnDisappearing");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            restored = SelectedCareerQualityQuote(page);
            Require(resume.IsEnabled, "Re-entry lost the retained review's normal Resume action.");
        }
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)resume).SendClicked()));
        Require(navigation.CurrentPage is Sr5CareerQualityReviewPage resumed
            && Sr5CareerQualityCheckpoint.QuotesMatch(((Sr5CareerQualityDraft)typeof(Sr5CareerQualityReviewPage)
                .GetField("_draft", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(resumed)!).Review.Quote, selected),
            "Resume navigated with a different level or operation.");
        Require(journal.TryRead(out var resumedCheckpoint, out blocker)
            && JsonSerializer.Serialize(resumedCheckpoint) == retained
            && before.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(files.Get(runtime.Id).Value))
            && observed.ReviewCalls == 0 && observed.ConfirmCalls == 0 && observed.CorrectionCalls == 0,
            "Visible Resume changed the retained review, receipts or runner, or dispatched a new operation.");
        Require(journal.TryDeleteReviewed(Sr5CareerQualityCheckpointCas.From(checkpoint), out blocker), blocker);
        foreach (var openPage in navigation.Navigation.NavigationStack.OfType<NativePageBase>())
            IssuedPageLifecycle(openPage, "OnDisappearing");
    }

    // Supply only modal presence to the isolated UI fixture; stale callbacks
    // must not request navigation or depend on a platform modal transport.
    private sealed class QualityResumeModalNavigation(IReadOnlyList<Page> stack, Page modal) : INavigation
    {
        public IReadOnlyList<Page> NavigationStack => stack;
        public IReadOnlyList<Page> ModalStack => [modal];
        public void InsertPageBefore(Page page, Page before) => throw new NotSupportedException();
        public void RemovePage(Page page) => throw new NotSupportedException();
        public Task<Page> PopAsync() => throw new NotSupportedException();
        public Task<Page> PopAsync(bool animated) => throw new NotSupportedException();
        public Task<Page> PopModalAsync() => throw new NotSupportedException();
        public Task<Page> PopModalAsync(bool animated) => throw new NotSupportedException();
        public Task PopToRootAsync() => throw new NotSupportedException();
        public Task PopToRootAsync(bool animated) => throw new NotSupportedException();
        public Task PushAsync(Page page) => throw new NotSupportedException();
        public Task PushAsync(Page page, bool animated) => throw new NotSupportedException();
        public Task PushModalAsync(Page page) => throw new NotSupportedException();
        public Task PushModalAsync(Page page, bool animated) => throw new NotSupportedException();
    }

    private static async Task AssertCareerQualityRecoveryDisplayAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, RunnerSessionSr5CareerQualityPresenter presenter,
        CareerQualityEditorState editor, CharacterCareerQualityQuote original)
    {
        var files = new FileWorkspaceStore(runtime.StateDirectory);
        byte[] before = JsonSerializer.SerializeToUtf8Bytes(files.Get(runtime.Id).Value);
        var delayed = new DelayedCareerQualityReviewPresenter(presenter);
        var authority = new Sr5CareerQualityCoordinator(delayed, presenter);
        var live = new Sr5CareerQualityLiveCheckpointAuthority(presenter, editor, () => presenter.Binding);
        var backend = new QualityReadFaultBackend();
        var journal = new Sr5CareerQualityCheckpointStore(backend, live, new Sr5CareerMutationOwnerStore(new MemoryBackend()));
        var page = new Sr5CareerQualityWizardPage(runtime.Coordinator, editor, authority, journal, live);
        var qualities = Element<Picker>("sr5-career-quality-picker");
        var levels = Element<Picker>("sr5-career-quality-level-picker");
        var summary = Element<Label>("sr5-career-quality-summary");
        var search = Element<SearchBar>("sr5-career-quality-search");
        AssertLocked(showOriginal: false);
        var navigation = new NavigationPage(new ContentPage());
        await navigation.PushAsync(page, false);
        var window = new Window(navigation);
        bool discard = false;
        using var alerts = new IssuedPageAlerts(page, window, confirm: args => args.SetResult(discard));
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        var alternate = Sr5CareerQualityWizardPage.SelectableChoices(editor).SelectMany(group => group.Options)
            .First(quote => quote.Definition.SourceId != original.Definition.SourceId);
        search.Text = alternate.Definition.Name;
        SelectCareerQualityQuote(page, editor, alternate);
        var draft = await new Sr5CareerQualityCoordinator(presenter, presenter)
            .ReviewAsync(editor, original, Guid.NewGuid(), DateTime.Now);
        Require(journal.TryCreate(Sr5CareerQualityCheckpoint.FromDraft(draft), out var checkpoint, out var blocker), blocker);
        IssuedPageLifecycle(page, "OnDisappearing");
        var read = backend.HoldNextRead();
        Task pending = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
        try
        {
            AssertLocked(showOriginal: false);
            await read.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            AssertLocked(showOriginal: false);
        }
        finally { read.Release.TrySetResult(); await JoinIssuedPageAsync(pending); }
        AssertLocked(showOriginal: true);
        Require(Element<Button>("sr5-career-quality-resume").IsEnabled
            && Element<Button>("sr5-career-quality-abandon-reviewed").IsEnabled
            && string.IsNullOrEmpty(search.Text)
            && Sr5CareerQualityCheckpoint.QuotesMatch(SelectedCareerQualityQuote(page)!, original),
            "Recovery lost the original review, full-catalog restoration or valid resume/discard actions.");
        string retained = backend.Read();
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)Element<Button>(
            "sr5-career-quality-abandon-reviewed")).SendClicked()));
        Require(backend.Read() == retained, "Cancelling discard changed the retained review.");

        Require(journal.TryBeginApply(Sr5CareerQualityCheckpointCas.From(checkpoint), out _, out blocker), blocker);
        IssuedPageLifecycle(page, "OnDisappearing");
        var lookup = delayed.HoldNextRecoverySnapshot();
        pending = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
        try
        {
            await lookup.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            AssertLocked(showOriginal: true);
            Require(!IssuedElements(page).OfType<Button>().Any(button => button.IsVisible && button.IsEnabled),
                "A pending result lookup exposed an action.");
        }
        finally { lookup.Release.TrySetResult(); await JoinIssuedPageAsync(pending); }
        AssertLocked(showOriginal: true);
        Require(delayed.RecoveryReads == 1, "Recovery must read one authoritative snapshot.");
        Require(journal.TryRead(out var reviewed, out blocker) && reviewed.Phase == Sr5CareerCheckpointPhase.Reviewed,
            "Read-only recovery did not restore the original uncommitted review: " + blocker);
        discard = true;
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)Element<Button>(
            "sr5-career-quality-abandon-reviewed")).SendClicked()));
        Require(string.IsNullOrEmpty(backend.Read()) && qualities.IsVisible && search.IsEnabled
            && string.IsNullOrEmpty(search.Text) && Element<Button>("sr5-career-quality-review").IsEnabled
            && Sr5CareerQualityCheckpoint.QuotesMatch(SelectedCareerQualityQuote(page)!, original)
            && delayed.ConfirmCalls == 0 && delayed.CorrectionCalls == 0
            && before.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(files.Get(runtime.Id).Value)),
            "Discard/search restoration replayed recovery, changed the runner or lost the original choice.");
        IssuedPageLifecycle(page, "OnDisappearing");
        backend.ReadFailures = 1;
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        AssertLocked(showOriginal: false);
        Require(!IssuedElements(page).OfType<Button>().Any(button => button.IsVisible && button.IsEnabled),
            "A failed journal read exposed an action.");
        IssuedPageLifecycle(page, "OnDisappearing");

        T Element<T>(string id) where T : Element => IssuedElements(page).OfType<T>()
            .Single(element => element.AutomationId == id);
        void AssertLocked(bool showOriginal)
        {
            // Exercise queued callbacks from the old picker, including before
            // the journal task has returned and during authoritative lookup.
            qualities.SelectedIndex = 0;
            levels.SelectedIndex = 0;
            search.Text = "late old-picker search";
            Require(!qualities.IsVisible && !levels.IsVisible && !search.IsVisible
                && qualities.Items.Count == 0 && levels.Items.Count == 0
                && qualities.SelectedIndex == -1 && levels.SelectedIndex == -1
                && !Element<Button>("sr5-career-quality-review").IsVisible,
                "Recovery exposed a catalog choice, stale picker value or ordinary Review action.");
            Require(summary.IsVisible == showOriginal && (showOriginal
                ? summary.Text.Contains(QualityCatalogStrings.Name(original.Definition.SourceId, original.Definition.Name), StringComparison.Ordinal)
                    && summary.Text.Contains(Sr5CareerQualityWizardPage.OperationLabel(original.Operation), StringComparison.Ordinal)
                    && summary.Text.Contains($"{original.LevelBefore} → {original.LevelAfter}", StringComparison.Ordinal)
                    && summary.Text.Contains($"Karma {original.AvailableKarma} → {original.AvailableKarma + original.CharacterKarmaDelta}", StringComparison.Ordinal)
                : string.IsNullOrEmpty(summary.Text)), "Recovery displayed an alternate choice or lost the original reviewed change.");
            string copy = Element<Label>("sr5-career-quality-recovery").Text;
            Require(!new[] { "durable", "atomic", "commit", "checkpoint", "lock", "authority" }
                .Any(term => copy.Contains(term, StringComparison.OrdinalIgnoreCase)), "Recovery guidance exposed implementation terms.");
        }
    }

    private static async Task AssertCareerQualityReviewFeedbackAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, RunnerSessionSr5CareerQualityPresenter presenter,
        CareerQualityEditorState editor, CharacterCareerQualityQuote selected)
    {
        var files = new FileWorkspaceStore(runtime.StateDirectory);
        var before = files.Get(runtime.Id).Value!;
        foreach (bool returnDuringReview in new[] { false, true })
        {
            var delayed = new DelayedCareerQualityReviewPresenter(presenter);
            var authority = new Sr5CareerQualityCoordinator(delayed, presenter);
            var live = new Sr5CareerQualityLiveCheckpointAuthority(presenter, editor, () => presenter.Binding);
            var backend = new QualityReadFaultBackend();
            var ownerBackend = new MemoryBackend();
            var journal = new Sr5CareerQualityCheckpointStore(backend, live, new Sr5CareerMutationOwnerStore(ownerBackend));
            var page = new Sr5CareerQualityWizardPage(runtime.Coordinator, editor, authority, journal, live);
            var navigation = new NavigationPage(new ContentPage());
            await navigation.PushAsync(page, false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window);
            Task? pending = null;
            DelayedCareerQualityReviewPresenter.Gate? gate = null;
            try
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                SelectCareerQualityQuote(page, editor, selected);
                AssertCareerQualitySearch(page, editor, selected);
                var qualities = Element<Picker>("sr5-career-quality-picker");
                var levels = Element<Picker>("sr5-career-quality-level-picker");
                var search = Element<SearchBar>("sr5-career-quality-search");
                string heldSearch = search.Text;
                var review = Element<Button>("sr5-career-quality-review");
                var progress = Element<ActivityIndicator>("sr5-career-quality-review-progress");
                Require(qualities.IsEnabled && levels.IsVisible && levels.IsEnabled && review.IsEnabled,
                    "SETUP: feedback must exercise real admitted multi-level choices.");
                int qualityIndex = qualities.SelectedIndex, levelIndex = levels.SelectedIndex;
                gate = delayed.HoldNext(fail: !returnDuringReview);
                pending = ui.BeginAsyncVoid(() => ((IButtonController)review).SendClicked());
                // Observe immediately, before yielding to the pending presenter.
                AssertBusy();
                await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
                Require(delayed.ReviewCalls == 1 && delayed.Requested is { } requested
                    && JsonSerializer.Serialize(requested) == JsonSerializer.Serialize(CareerQualityWorkflow.CreateDraft(editor, selected)),
                    "Review did not capture exactly the selected Core operation before awaiting.");
                ((IButtonController)review).SendClicked(); // May be suppressed by MAUI while disabled.
                levels.SelectedIndex = (levelIndex + 1) % levels.Items.Count;
                qualities.SelectedIndex = -1;
                search.Text = "no-such-quality-during-review";
                Require(delayed.ReviewCalls == 1 && ReferenceEquals(SelectedCareerQualityQuote(page), selected)
                    && search.Text == heldSearch
                    && qualities.SelectedIndex == qualityIndex && levels.SelectedIndex == levelIndex,
                    "A duplicate tap or queued selector callback changed the pending operation or issued another request.");
                AssertBusy();
                Require(string.IsNullOrEmpty(backend.Read()), "A pending review created a checkpoint before Core completed.");

                if (returnDuringReview)
                {
                    long oldAppearance = IssuedPageField<long>(page, "_appearanceGeneration");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await navigation.PopAsync(false);
                    await navigation.PushAsync(page, false);
                    // The existing pending callback owns the UI pump join. Start
                    // this real appearance directly and join both on release.
                    IssuedPageLifecycle(page, "OnAppearing");
                    Require(IssuedPageField<long>(page, "_appearanceGeneration") > oldAppearance
                        && IssuedPageField<int>(page, "_subscribed") == 1,
                        "SETUP: the held review did not cross an actual away/back appearance.");
                }
                var stackBeforeCompletion = navigation.Navigation.NavigationStack.ToArray();
                gate.Release.TrySetResult();
                await JoinIssuedPageAsync(pending);
                pending = null;
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(ReferenceEquals(navigation.CurrentPage, page)
                    && navigation.Navigation.NavigationStack.SequenceEqual(stackBeforeCompletion)
                    && string.IsNullOrEmpty(backend.Read()),
                    "A failed or departed review created a late checkpoint or navigated the newer appearance.");
                Require(alerts.Titles.Count == (returnDuringReview ? 0 : 1),
                    "Review failure was not reported once, or a departed result displayed a late alert.");
                AssertRestored();
                RequireSameRewardDocument(before, files.Get(runtime.Id).Value!);

                // Retry is a new explicit action, including after away/back.
                gate = delayed.HoldNext(fail: false);
                pending = ui.BeginAsyncVoid(() => ((IButtonController)review).SendClicked());
                AssertBusy();
                await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
                Require(delayed.ReviewCalls == 2, "Retry did not issue exactly one new explicit review request.");
                gate.Release.TrySetResult();
                await JoinIssuedPageAsync(pending);
                pending = null;
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(navigation.CurrentPage is Sr5CareerQualityReviewPage
                    && journal.TryRead(out var checkpoint, out _)
                    && JsonSerializer.Serialize(checkpoint.Draft.Review.Draft)
                        == JsonSerializer.Serialize(CareerQualityWorkflow.CreateDraft(editor, selected))
                    && !progress.IsRunning && !progress.IsVisible
                    && review.Text == Sr5CareerFlowStrings.Text("Review quality"),
                    "Successful retry lost the exact operation, failed to checkpoint/navigate or retained busy feedback.");
                Require(journal.TryRead(out var reviewed, out var blocker), blocker);
                var reviewPage = (Sr5CareerQualityReviewPage)navigation.CurrentPage;
                IssuedPageLifecycle(page, "OnDisappearing");
                using (var confirmationAlerts = new IssuedPageAlerts(reviewPage, window))
                {
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(reviewPage, "OnAppearing")));
                    var apply = MinimalVisible(reviewPage).OfType<Button>().Single(x => x.AutomationId == "sr5-career-quality-apply");
                    var returnToList = IssuedElements(reviewPage).OfType<Button>()
                        .Single(x => x.AutomationId == "sr5-career-quality-return-to-list");
                    var feedback = (Label)typeof(Sr5CareerQualityReviewPage)
                        .GetField("_blocker", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(reviewPage)!;
                    string retained = backend.Read();
                    int writesBefore = backend.WriteCount, removesBefore = backend.RemoveCount;
                    Require(apply.IsEnabled && !returnToList.IsVisible && !returnToList.IsEnabled,
                        "SETUP: the review must allow Apply and hide/disable Back to Qualities before a failed read.");
                    backend.ReadFailures = returnDuringReview ? 2 : 1;
                    gate = backend.HoldNextRead();
                    pending = ui.BeginAsyncVoid(() => ((IButtonController)apply).SendClicked());
                    await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
                    Require(!apply.IsEnabled && !returnToList.IsVisible && !returnToList.IsEnabled
                        && feedback.Text == Sr5CareerFlowStrings.Text("Saving your quality change…"),
                        "Back to Qualities must stay hidden and disabled while saving.");
                    gate.Release.TrySetResult();
                    await JoinIssuedPageAsync(pending);
                    pending = null;
                    Require(backend.ReadFailures == 0 && backend.Read() == retained && string.IsNullOrEmpty(ownerBackend.Read())
                        && delayed.ConfirmCalls == 0 && delayed.CorrectionCalls == 0,
                        "A failed checkpoint read changed the quality review, claimed its mutation owner or dispatched.");
                    Require(apply.IsEnabled == !returnDuringReview && feedback.Text == Sr5CareerFlowStrings.Text(
                        returnDuringReview ? "Go back to Qualities to check the saved change." : "Your change hasn’t been sent. Tap Apply to try again."),
                        "The review must stop showing Saving and only allow a fresh tap after rechecking the same review.");
                    Require(returnToList.IsVisible == returnDuringReview && returnToList.IsEnabled == returnDuringReview,
                        "Back to Qualities must be visible and enabled only when the failed read leaves the review locked.");
                    Require(confirmationAlerts.Titles.Count == 0, "A failed read should show the next step inline.");
                    if (returnDuringReview)
                    {
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)returnToList).SendClicked()));
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(ReferenceEquals(navigation.CurrentPage, page)
                            && navigation.Navigation.NavigationStack.SequenceEqual(stackBeforeCompletion),
                            "Back to Qualities must return to the exact existing list.");
                        IssuedPageLifecycle(reviewPage, "OnDisappearing");
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));

                        // MAUI suppresses taps on disabled buttons. Model a queued
                        // callback that was already dispatched before departure.
                        returnToList.IsEnabled = true;
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)returnToList).SendClicked()));
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(ReferenceEquals(navigation.CurrentPage, page)
                            && navigation.Navigation.NavigationStack.SequenceEqual(stackBeforeCompletion),
                            "A delayed tap from the departed review must not pop the Qualities list.");
                    }
                    Require(backend.Read() == retained && backend.WriteCount == writesBefore && backend.RemoveCount == removesBefore
                        && string.IsNullOrEmpty(ownerBackend.Read()) && delayed.ReviewCalls == 2
                        && delayed.ConfirmCalls == 0 && delayed.CorrectionCalls == 0,
                        "Read-failure recovery must retain the checkpoint without writing, resubmitting or creating another review.");
                }
                Require(journal.TryDeleteReviewed(Sr5CareerQualityCheckpointCas.From(reviewed), out blocker), blocker);
                RequireSameRewardDocument(before, files.Get(runtime.Id).Value!);
                Require(delayed.ConfirmCalls == 0 && delayed.CorrectionCalls == 0,
                    "Review feedback implicitly applied or corrected a Career mutation.");
                if (!returnDuringReview)
                    await AssertCareerQualityApplyReadRecoveryAsync(ui, runtime, presenter, editor, reviewed);

                T Element<T>(string id) where T : Element => IssuedElements(page).OfType<T>()
                    .Single(element => element.AutomationId == id);
                void AssertBusy()
                {
                    Require(progress.IsVisible && progress.IsRunning
                        && review.Text == Sr5CareerFlowStrings.Text("Checking…")
                        && !qualities.IsEnabled && !levels.IsEnabled && !search.IsEnabled
                        && IssuedElements(page).OfType<Button>().All(button => !button.IsEnabled),
                        "Review must show immediate checking/progress and disable selectors and every action before awaiting Core.");
                }
                void AssertRestored()
                {
                    Require(!progress.IsVisible && !progress.IsRunning && qualities.IsEnabled && levels.IsEnabled && search.IsEnabled
                        && review.IsEnabled && review.Text == Sr5CareerFlowStrings.Text("Review quality")
                        && ReferenceEquals(SelectedCareerQualityQuote(page), selected),
                        "Failed or old-appearance review did not restore the current exact editable selection for retry.");
                }
            }
            finally
            {
                gate?.Release.TrySetResult();
                if (pending is not null) await JoinIssuedPageAsync(pending);
                foreach (var openPage in navigation.Navigation.NavigationStack.OfType<NativePageBase>())
                    if (IssuedPageField<int>(openPage, "_subscribed") != 0)
                        IssuedPageLifecycle(openPage, "OnDisappearing");
                await ui.DrainDispatchedAsyncVoidAsync();
            }
        }
        ui.AssertHealthy();
        Console.WriteLine("PASS Career quality review feedback: immediate busy UI, exact captured operation, duplicate/selector rejection, failure retry, away/back rejects old result, fresh retry checkpoint, no runner write");
    }

    private static async Task AssertCareerQualityReviewChoiceBindingAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, RunnerSessionSr5CareerQualityPresenter presenter,
        CareerQualityEditorState editor, CharacterCareerQualityQuote selected)
    {
        var groups = Sr5CareerQualityWizardPage.SelectableChoices(editor);
        var selectedGroup = groups.Single(group => group.Options.Contains(selected));
        var otherGroup = groups.FirstOrDefault(group => group.Options.Count == 1
            && group.Options[0].CharacterKarmaDelta != selected.CharacterKarmaDelta)
            ?? throw new InvalidOperationException("SETUP: no different-cost single-operation quality.");
        var other = otherGroup.Options[0];
        Require(selectedGroup.Options.Count > 1, "SETUP: choice binding needs multiple exact operations.");
        var files = new FileWorkspaceStore(runtime.StateDirectory);
        var before = files.Get(runtime.Id).Value!;
        var delayed = new DelayedCareerQualityReviewPresenter(presenter);
        var authority = new Sr5CareerQualityCoordinator(delayed, presenter);
        var live = new Sr5CareerQualityLiveCheckpointAuthority(presenter, editor, () => presenter.Binding);
        var backend = new MemoryBackend();
        var ownerBackend = new MemoryBackend();
        var journal = new Sr5CareerQualityCheckpointStore(backend, live, new Sr5CareerMutationOwnerStore(ownerBackend));
        var page = new Sr5CareerQualityWizardPage(runtime.Coordinator, editor, authority, journal, live);
        var navigation = new NavigationPage(new ContentPage());
        await navigation.PushAsync(page, false);
        var window = new Window(navigation);
        using var alerts = new IssuedPageAlerts(page, window);
        Task? pending = null;
        DelayedCareerQualityReviewPresenter.Gate? gate = null;
        try
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            var qualities = Element<Picker>("sr5-career-quality-picker");
            var levels = Element<Picker>("sr5-career-quality-level-picker");
            var summary = Element<Label>("sr5-career-quality-summary");
            var review = Element<Button>("sr5-career-quality-review");
            SelectCareerQualityQuote(page, editor, other);
            AssertChoice(other, otherGroup);
            SelectCareerQualityQuote(page, editor, selected);
            AssertChoice(selected, selectedGroup);
            int qualityIndex = qualities.SelectedIndex;
            int levelIndex = levels.SelectedIndex;
            string[] options = levels.Items.ToArray();

            // Return another real, coherent editor quote for the captured request.
            // Membership in the editor alone must not admit that different choice.
            gate = delayed.HoldNext(fail: false, reviewDraft: CareerQualityWorkflow.CreateDraft(editor, other));
            pending = ui.BeginAsyncVoid(() => ((IButtonController)review).SendClicked());
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Require(delayed.Requested is { } requested
                && JsonSerializer.Serialize(requested) == JsonSerializer.Serialize(CareerQualityWorkflow.CreateDraft(editor, selected)),
                "Review did not capture the displayed quality before the substituted response.");
            qualities.SelectedIndex = groups.ToList().IndexOf(otherGroup);
            levels.SelectedIndex = (levelIndex + 1) % levels.Items.Count;
            Require(qualities.SelectedIndex == qualityIndex && levels.SelectedIndex == levelIndex
                && levels.Items.SequenceEqual(options) && !qualities.IsEnabled && !levels.IsEnabled,
                "A pending review exposed another quality's options.");
            AssertChoice(selected, selectedGroup, canReview: false);
            gate.Release.TrySetResult();
            await JoinIssuedPageAsync(pending);
            pending = null;
            Require(ReferenceEquals(navigation.CurrentPage, page) && alerts.Titles.Count == 1
                && gate.ReturnedReview is { } returned && Sr5CareerQualityCheckpoint.QuotesMatch(returned.Quote, other)
                && string.IsNullOrEmpty(backend.Read()) && string.IsNullOrEmpty(ownerBackend.Read())
                && delayed.ReviewCalls == 1 && delayed.ConfirmCalls == 0 && delayed.CorrectionCalls == 0,
                "A different admitted quote reached confirmation or created durable intent for the captured selection.");
            AssertChoice(selected, selectedGroup);

            // A fresh explicit choice after rejection must update cost and options,
            // and its own review must retain that exact quote.
            SelectCareerQualityQuote(page, editor, other);
            AssertChoice(other, otherGroup);
            gate = delayed.HoldNext(fail: false);
            pending = ui.BeginAsyncVoid(() => ((IButtonController)review).SendClicked());
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            gate.Release.TrySetResult();
            await JoinIssuedPageAsync(pending);
            pending = null;
            Require(navigation.CurrentPage is Sr5CareerQualityReviewPage
                && delayed.ReviewCalls == 2 && alerts.Titles.Count == 1
                && journal.TryRead(out var reviewed, out _)
                && Sr5CareerQualityCheckpoint.QuotesMatch(reviewed.Draft.Review.Quote, other),
                "The fresh review retained the previous quality or rejected the exact new choice.");
            Require(journal.TryRead(out var checkpoint, out var failure), failure);
            Require(journal.TryDeleteReviewed(Sr5CareerQualityCheckpointCas.From(checkpoint), out failure), failure);
            RequireSameRewardDocument(before, files.Get(runtime.Id).Value!);
            Require(delayed.ConfirmCalls == 0 && delayed.CorrectionCalls == 0 && string.IsNullOrEmpty(ownerBackend.Read()),
                "Choice review dispatched a Career mutation.");

            void AssertChoice(CharacterCareerQualityQuote quote, Sr5CareerQualityChoiceGroup group, bool canReview = true)
            {
                int option = group.Options.ToList().FindIndex(candidate => ReferenceEquals(candidate, quote));
                Require(ReferenceEquals(SelectedCareerQualityQuote(page), quote)
                    && summary.Text == $"{Sr5CareerQualityWizardPage.KarmaChangeLabel(quote.CharacterKarmaDelta)} · Karma {quote.AvailableKarma} → {quote.AvailableKarma + quote.CharacterKarmaDelta}"
                    && levels.IsVisible == (group.Options.Count > 1) && levels.Items.Count == group.Options.Count
                    && levels.SelectedIndex == option
                    && levels.Items[option].StartsWith($"{quote.LevelBefore} → {quote.LevelAfter} · {Sr5CareerQualityWizardPage.KarmaChangeLabel(quote.CharacterKarmaDelta)}", StringComparison.Ordinal)
                    && review.IsEnabled == canReview,
                    "Quality selection displayed stale cost/options or admitted the wrong operation.");
            }
        }
        finally
        {
            gate?.Release.TrySetResult();
            if (pending is not null) await JoinIssuedPageAsync(pending);
            foreach (var openPage in navigation.Navigation.NavigationStack.OfType<NativePageBase>())
                if (IssuedPageField<int>(openPage, "_subscribed") != 0)
                    IssuedPageLifecycle(openPage, "OnDisappearing");
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        T Element<T>(string id) where T : Element => IssuedElements(page).OfType<T>()
            .Single(element => element.AutomationId == id);
        ui.AssertHealthy();
        Console.WriteLine("PASS Career quality choice binding: refreshed cost/options, pending selection retained, different valid quote rejected before checkpoint, exact new choice reviewed, no runner write");
    }

    private static async Task AssertCareerQualityApplyReadRecoveryAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, RunnerSessionSr5CareerQualityPresenter presenter,
        CareerQualityEditorState editor, Sr5CareerQualityCheckpoint reviewed)
    {
        var files = new FileWorkspaceStore(runtime.StateDirectory);
        byte[] before = JsonSerializer.SerializeToUtf8Bytes(files.Get(runtime.Id).Value);
        Require(reviewed.Version == 1 && reviewed.Phase == Sr5CareerCheckpointPhase.Reviewed,
            "SETUP: pre-write recovery needs the original never-submitted review.");
        foreach (string scenario in new[] { "fresh", "existing owner", "changed review", "Applying", "unreadable", "stale authority" })
        {
            var delayed = new DelayedCareerQualityReviewPresenter(presenter);
            var authority = new Sr5CareerQualityCoordinator(delayed, presenter);
            Sr5CareerRunnerBinding? bindingOverride = null;
            var live = new Sr5CareerQualityLiveCheckpointAuthority(presenter, editor,
                () => bindingOverride ?? presenter.Binding);
            var backend = new QualityReadFaultBackend();
            var ownerBackend = new MemoryBackend();
            var mutationOwners = new Sr5CareerMutationOwnerStore(ownerBackend);
            var journal = new Sr5CareerQualityCheckpointStore(backend, live, mutationOwners);
            Require(journal.TryCreate(reviewed, out var saved, out var blocker), blocker);
            var owner = new Sr5CareerMutationOwner(Sr5CareerMutationOwner.CurrentSchemaVersion,
                Sr5CareerMutationDomains.QualityChange, reviewed.Draft.WorkspaceId.Value,
                reviewed.Draft.OwnerId, reviewed.Draft.TransactionId, reviewed.Version + 1,
                reviewed.Draft.ExpectedWorkspaceRevision, reviewed.IdempotencyKey);
            string ownerBytes = JsonSerializer.Serialize(owner);
            if (scenario == "existing owner")
            {
                Require(!mutationOwners.TryBegin(owner,
                    () => new Sr5CareerMutationBeginResult(false, false, "Synthetic earlier uncertain attempt."), out _)
                    && ownerBackend.Read() == ownerBytes,
                    "SETUP: an earlier uncertain attempt must retain the identical owner.");
            }
            var reviewPage = new Sr5CareerQualityReviewPage(runtime.Coordinator, saved.Draft, saved, authority, journal, live);
            var navigation = new NavigationPage(new ContentPage());
            await navigation.PushAsync(reviewPage, false);
            var window = new Window(navigation);
            try
            {
                using (var alerts = new IssuedPageAlerts(reviewPage, window))
                {
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(reviewPage, "OnAppearing")));
                    var apply = MinimalVisible(reviewPage).OfType<Button>().Single(x => x.AutomationId == "sr5-career-quality-apply");
                    Require(apply.IsEnabled, "SETUP: the original review must be confirmable before the second-read fault.");
                    string retained = backend.Read();
                    int writesBefore = backend.WriteCount;
                    int writesAfterFault = writesBefore;
                    int readsBefore = backend.ReadCount;
                    bool faultObserved = false;
                    backend.FailOnRead = readsBefore + 2;
                    backend.BeforeReadFailure = () =>
                    {
                        faultObserved = true;
                        Require(ownerBackend.Read() == ownerBytes && backend.WriteCount == writesBefore && backend.RemoveCount == 0,
                            "The second read must fail after reservation and before any checkpoint mutation.");
                        if (scenario == "changed review")
                        {
                            var changed = reviewed with { Draft = reviewed.Draft with
                            {
                                ExpenseDateLocal = DateTime.SpecifyKind(reviewed.Draft.ExpenseDateLocal,
                                    reviewed.Draft.ExpenseDateLocal.Kind == DateTimeKind.Utc ? DateTimeKind.Unspecified : DateTimeKind.Utc)
                            } };
                            Require(changed.IsStructurallyValid() && live.OwnsReviewed(changed)
                                && Sr5CareerQualityCheckpointCas.From(reviewed).Matches(changed)
                                && JsonSerializer.Serialize(changed) != retained,
                                "SETUP: changed review must preserve CAS identity and current authority, but differ in full payload.");
                            retained = JsonSerializer.Serialize(changed);
                        }
                        if (scenario == "Applying")
                            retained = JsonSerializer.Serialize(reviewed with { Version = 2, Phase = Sr5CareerCheckpointPhase.Applying });
                        if (scenario == "unreadable") retained = "Synthetic unreadable quality checkpoint";
                        if (scenario is "changed review" or "Applying" or "unreadable") backend.Write(retained);
                        if (scenario == "stale authority") bindingOverride = presenter.Binding with { IsDirty = true };
                        writesAfterFault = backend.WriteCount;
                    };
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)apply).SendClicked()));
                    Require(faultObserved && backend.FailOnRead is null
                        && backend.ReadCount == readsBefore + (scenario == "existing owner" ? 2 : 3)
                        && backend.WriteCount == writesAfterFault && backend.RemoveCount == 0,
                        $"Second-read recovery wrote, deleted or failed to inspect the retained checkpoint ({scenario}).");
                    Require(backend.Read() == retained && ownerBackend.Read() == (scenario == "fresh" ? string.Empty : ownerBytes)
                        && !apply.IsEnabled && alerts.Titles.Count == 0,
                        $"Second-read recovery lost the checkpoint or released an unproven owner ({scenario}).");
                }

                // Recreate both stores and current authority; reopening must not
                // turn a pre-existing, changed or uncertain owner into a release.
                IssuedPageLifecycle(reviewPage, "OnDisappearing");
                var reopenedLive = new Sr5CareerQualityLiveCheckpointAuthority(presenter, editor, () => presenter.Binding);
                var reopened = new Sr5CareerQualityCheckpointStore(backend, reopenedLive, new Sr5CareerMutationOwnerStore(ownerBackend));
                _ = reopened.TryRead(out _, out _);
                if (scenario == "fresh")
                {
                    var page = new Sr5CareerQualityWizardPage(runtime.Coordinator, editor, authority, reopened, reopenedLive);
                    await navigation.PushAsync(page, false);
                    using var alerts = new IssuedPageAlerts(page, window, confirm: args => args.SetResult(true));
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    var discard = IssuedElements(page).OfType<Button>().Single(x => x.AutomationId == "sr5-career-quality-abandon-reviewed");
                    Require(discard.IsVisible && discard.IsEnabled && backend.Read() == JsonSerializer.Serialize(reviewed),
                        "Reconstruction must retain the exact unsubmitted review and permit explicit cancellation.");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)discard).SendClicked()));
                    Require(string.IsNullOrEmpty(backend.Read()) && string.IsNullOrEmpty(ownerBackend.Read()) && backend.RemoveCount == 1,
                        "The original review could not be cancelled after reconstructing the stores and page.");
                }
                else
                {
                    string retained = backend.Read();
                    Require(!reopened.TryDeleteReviewed(reviewed, out _) && backend.Read() == retained
                        && backend.RemoveCount == 0 && ownerBackend.Read() == ownerBytes,
                        $"Reconstruction or cancellation bypassed the preserved owner fence ({scenario}).");
                }
                Require(delayed.ConfirmCalls == 0 && delayed.CorrectionCalls == 0
                    && before.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(files.Get(runtime.Id).Value)),
                    $"Second-read recovery dispatched or changed the runner ({scenario}).");
            }
            finally
            {
                foreach (var page in navigation.Navigation.NavigationStack.OfType<NativePageBase>())
                    if (IssuedPageField<int>(page, "_subscribed") != 0) IssuedPageLifecycle(page, "OnDisappearing");
                await ui.DrainDispatchedAsyncVoidAsync();
            }
        }
        Console.WriteLine("PASS Career quality second-read recovery: fresh reservation retired, reconstructed cancellation, prior/changed/Applying/unreadable/stale owners fenced, no dispatch or runner write");
    }

    private sealed class QualityReadFaultBackend : ISr5CareerCheckpointBackend
    {
        private string _value = string.Empty;
        private DelayedCareerQualityReviewPresenter.Gate? _nextRead;
        internal DelayedCareerQualityReviewPresenter.Gate HoldNextRead() => _nextRead = new(fail: false);
        public int ReadFailures { get; set; }
        public int ReadCount { get; private set; }
        public int WriteCount { get; private set; }
        public int RemoveCount { get; private set; }
        public int? FailOnRead { get; set; }
        public Action? BeforeReadFailure { get; set; }
        public string Read()
        {
            ReadCount++;
            var gate = Interlocked.Exchange(ref _nextRead, null);
            if (gate is not null)
            {
                gate.Entered.TrySetResult();
                gate.Release.Task.GetAwaiter().GetResult();
            }
            if (ReadCount == FailOnRead)
            {
                FailOnRead = null;
                BeforeReadFailure?.Invoke();
                throw new IOException("Synthetic quality checkpoint second-read failure.");
            }
            if (ReadFailures == 0) return _value;
            ReadFailures--;
            throw new IOException("Synthetic quality checkpoint read failure.");
        }
        public void Write(string payload) { WriteCount++; _value = payload; }
        public void Remove() { RemoveCount++; _value = string.Empty; }
    }

    private sealed class DelayedCareerQualityReviewPresenter(ISr5CareerQualityPresenter inner) : ISr5CareerQualityPresenter
    {
        internal sealed class Gate(bool fail, CareerQualityDraft? reviewDraft = null)
        {
            internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            internal bool Fail => fail;
            internal CareerQualityDraft? ReviewDraft => reviewDraft;
            internal CareerQualityReview? ReturnedReview;
        }
        private Gate? _next;
        private Gate? _nextRecovery;
        internal int ReviewCalls, ConfirmCalls, CorrectionCalls;
        internal CareerQualityDraft? Requested;
        internal Gate HoldNext(bool fail, CareerQualityDraft? reviewDraft = null) => _next = new(fail, reviewDraft);
        internal Gate HoldNextRecoverySnapshot() => _nextRecovery = new(fail: false);
        public Sr5CareerRunnerBinding Binding => inner.Binding;
        internal int RecoveryReads;
        public Task<CareerQualityEditorState?> LoadAsync(CancellationToken ct) => inner.LoadAsync(ct);
        public async Task<CareerQualityAuthoritySnapshot?> ReadRecoverySnapshotAsync(CancellationToken ct)
        {
            Interlocked.Increment(ref RecoveryReads);
            var gate = Interlocked.Exchange(ref _nextRecovery, null);
            if (gate is not null)
            {
                gate.Entered.TrySetResult();
                await gate.Release.Task.WaitAsync(ct);
            }
            return await inner.ReadRecoverySnapshotAsync(ct);
        }
        public async Task<CareerQualityReview> ReviewAsync(CareerQualityDraft draft, CancellationToken ct)
        {
            ReviewCalls++; Requested = draft;
            var gate = _next ?? throw new InvalidOperationException("SETUP: review was not explicitly released by this test.");
            _next = null;
            gate.Entered.TrySetResult();
            await gate.Release.Task.WaitAsync(ct);
            if (gate.Fail) throw new IOException("Synthetic quality review read failure.");
            CareerQualityReview reviewed = await inner.ReviewAsync(gate.ReviewDraft ?? draft, ct);
            gate.ReturnedReview = reviewed;
            return reviewed;
        }
        public Task<CareerQualityConfirmation> ConfirmAndRefreshAsync(CareerQualityReview review, Guid id,
            DateTime date, CancellationToken ct)
        { ConfirmCalls++; return inner.ConfirmAndRefreshAsync(review, id, date, ct); }
        public Task<CareerQualityCorrectionConfirmation> CorrectAndRefreshAsync(CareerQualityCorrectionRequest request,
            CancellationToken ct)
        { CorrectionCalls++; return inner.CorrectAndRefreshAsync(request, ct); }
    }

    private static CharacterCareerQualityQuote? SelectedCareerQualityQuote(Sr5CareerQualityWizardPage page)
        => (CharacterCareerQualityQuote?)typeof(Sr5CareerQualityWizardPage)
            .GetField("_selected", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);

    private static IReadOnlyList<Sr5CareerQualityChoiceGroup> VisibleCareerQualityChoices(Sr5CareerQualityWizardPage page)
        => (IReadOnlyList<Sr5CareerQualityChoiceGroup>)typeof(Sr5CareerQualityWizardPage)
            .GetField("_visibleChoices", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;

    private static void SelectCareerQualityQuote(Sr5CareerQualityWizardPage page,
        CareerQualityEditorState editor, CharacterCareerQualityQuote quote)
    {
        Require(editor.Quotes.Any(option => ReferenceEquals(option, quote)), "Test selected a foreign Core quote.");
        var groups = VisibleCareerQualityChoices(page);
        int groupIndex = groups.ToList().FindIndex(group => group.Options.Any(option => ReferenceEquals(option, quote)));
        Require(groupIndex >= 0, "Test selected an unavailable Core quote.");
        var picker = MinimalVisible(page).OfType<Picker>().Single(x => x.AutomationId == "sr5-career-quality-picker");
        picker.SelectedIndex = groupIndex;
        if (groups[groupIndex].Options.Count > 1)
        {
            var levels = MinimalVisible(page).OfType<Picker>().Single(x => x.AutomationId == "sr5-career-quality-level-picker");
            levels.SelectedIndex = groups[groupIndex].Options.ToList().FindIndex(option => ReferenceEquals(option, quote));
        }
        Require(ReferenceEquals(SelectedCareerQualityQuote(page), quote), "Picker did not retain the exact selected Core quote.");
    }
}
