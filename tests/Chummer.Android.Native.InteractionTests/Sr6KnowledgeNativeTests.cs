using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunSr6KnowledgeAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (string method in new[] { "Priority", "SumtoTen", "PointBuy" })
            foreach (string locale in new[] { "en", "de", "es" })
            {
                var previousCulture = CultureInfo.CurrentUICulture;
                string directory = Directory.CreateTempSubdirectory("chummer-sr6-knowledge-").FullName;
                try
                {
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
                    using var account = new ActualAccountFixture();
                    await account.Owner.InitializeAsync();
                    CharacterWorkspaceId id;
                    Guid topicId, removedId, languageId;
                    Sr6CreationFoundationSelection savedSelection;
                    long savedRevision;
                    await using (var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                        productionCreationOverview: true, retainedStateDirectory: directory, sr6Decorator: actual => actual,
                        linkedOwners: account.Owner, accountService: account.Account))
                    {
                        await KnowledgeBootstrapAsync(runtime, method);
                        id = runtime.Coordinator.State.WorkspaceId!.Value;
                        var initial = (await runtime.Coordinator.LoadSr6FoundationAsync()).Value!;
                        var seed = new Sr6CreationFoundationSelection("human", "mundane", method == "PointBuy" ? [] :
                            [new("heritage", "D"), new("talent", "E"), new("attributes", "A"), new("skills", "B"), new("resources", "C")])
                        {
                            PointBuy = method == "PointBuy" ? new(0, 0, 0, 0) : null,
                            Attributes = new(Sr6CreationAttributeIds.Ordered.Select(attribute =>
                                new Sr6CreationAttributeSpend(attribute, attribute == "Logic" ? 2 : 0, 0)).ToArray()),
                            Skills = new([new("Athletics", 1, [])])
                        };
                        var seedReview = await runtime.Coordinator.PreviewSr6FoundationAsync(initial, seed);
                        Require(seedReview.Value is not null, "Knowledge seed rejected: " + string.Join(",", seedReview.Blockers));
                        Require((await runtime.Coordinator.ConfirmSr6FoundationAsync(seedReview.Value!, true)).Commit is not null,
                            "Knowledge seed did not save.");
                        var store = new FileWorkspaceStore(directory);
                        var before = store.Get(id).Value!;
                        var independent = before.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Preview;

                        var parent = new Sr6CreationFoundationPage(runtime.Coordinator);
                        var navigation = new NavigationPage(new ContentPage());
                        await navigation.PushAsync(parent, false);
                        var window = new Window(navigation);
                        using var parentAlerts = new IssuedPageAlerts(parent, window);
                        await parentAlerts.PreflightAsync();
                        await ui.BeginAsyncVoid(() => IssuedPageLifecycle(parent, "OnAppearing"));
                        var open = IssuedElements(parent).OfType<Button>().Single(row => row.AutomationId == "sr6-foundation-knowledge");
                        Require(open.IsEnabled, "Saved Logic did not unlock the actual Knowledge route.");
                        await ui.BeginAsyncVoid(() => ((IButtonController)open).SendClicked());
                        var page = (Sr6CreationFoundationPage)navigation.Navigation.NavigationStack.Last();
                        Require(page.AutomationId == "sr6-knowledge-page", "Knowledge button opened a different editor.");
                        IssuedPageLifecycle(parent, "OnDisappearing");
                        using var alerts = new IssuedPageAlerts(page, window);
                        await alerts.PreflightAsync();
                        await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));

                        T Element<T>(string key) where T : Element => KnowledgeElement<T>(page, key);
                        Entry Topic(Guid row) => Element<Entry>("knowledge-topic-" + row.ToString("N"));
                        Entry Language() => Element<Entry>("knowledge-language-" + languageId.ToString("N"));
                        Picker Level() => Element<Picker>("knowledge-level-" + languageId.ToString("N"));
                        Task Click(string key) => KnowledgeClickAsync(ui, Element<Button>(key));
                        Guid NewTopic() => KnowledgeDraft(page).Knowledge!.KnowledgeSkills.Last().Id;

                        Element<Entry>("knowledge-native").Text = "German";
                        await Click("knowledge-add-topic");
                        topicId = NewTopic();
                        Topic(topicId).Text = "Seattle";
                        Topic(topicId).Text = "Seattle gangs";
                        var detachedTopic = Topic(topicId);
                        await Click("knowledge-add-topic");
                        removedId = NewTopic();
                        Topic(removedId).Text = "Matrix architecture";
                        detachedTopic.Text = "Detached overwrite";
                        Require(Topic(topicId).Text == "Seattle gangs", "Adding a second topic lost the first topic's visible name.");
                        await Click("knowledge-add-language");
                        languageId = KnowledgeDraft(page).Knowledge!.Languages.Single().Id;
                        Language().Text = "Sperethiel";
                        Require(Level().Items.Count == 3, "Pool language exposed an additional native level.");
                        await Click("preview");
                        Require(KnowledgeDraft(page).Knowledge!.KnowledgeSkills.Count == 2
                            && IssuedElements(page).OfType<Label>().Any(row => row.Text?.Contains("Seattle gangs", StringComparison.Ordinal) == true)
                            && IssuedElements(page).OfType<Label>().Any(row => row.Text?.Contains("Matrix architecture", StringComparison.Ordinal) == true),
                            "The first review lost one of the two topics or accepted a detached overwrite.");
                        var obsoleteConfirm = Element<Button>("confirm");
                        var reviewedTopic = Topic(topicId);
                        reviewedTopic.Text = "Seattle gang";
                        reviewedTopic.Text = "Seattle syndicates";
                        Language().Text = "Sali";
                        Language().Text = "Salish";
                        Element<Entry>("knowledge-native").Text = "Deutsch";
                        Require(KnowledgeDraft(page).Knowledge!.KnowledgeSkills.Single(row => row.Id == topicId).Name == reviewedTopic.Text
                            && KnowledgeDraft(page).Knowledge!.Languages.Single().Name == Language().Text,
                            "Editing reviewed text silently diverged from the pending selection.");
                        Require(!obsoleteConfirm.IsEnabled, "A reviewed name edit left confirmation enabled.");
                        obsoleteConfirm.IsEnabled = true;
                        await KnowledgeClickAsync(ui, obsoleteConfirm);
                        Require(store.Get(id).Value!.ContentRevision == before.ContentRevision,
                            "An edited name reused the obsolete review.");

                        var staleNative = Element<Entry>("knowledge-native");
                        var staleLanguage = Language();
                        var staleLevel = Level();
                        var staleRemoved = Topic(removedId);
                        var staleRemoveRetained = Element<Button>("knowledge-remove-topic-" + topicId.ToString("N"));
                        var staleAdd = Element<Button>("knowledge-add-topic");
                        await Click("knowledge-remove-topic-" + removedId.ToString("N"));
                        // These detached controls include IDs that still exist in the replacement render.
                        reviewedTopic.Text = "Stale retained topic";
                        staleRemoved.Text = "Resurrect removed topic";
                        staleNative.Text = "Stale native";
                        staleLanguage.Text = "Stale language";
                        staleLevel.SelectedIndex = 2;
                        await KnowledgeClickAsync(ui, staleRemoveRetained);
                        await KnowledgeClickAsync(ui, staleAdd);
                        Level().SelectedIndex = 2;
                        Level().SelectedIndex = 1;
                        var pending = KnowledgeDraft(page).Knowledge!;
                        Require(pending.NativeLanguage == "Deutsch" && pending.KnowledgeSkills.Count == 1
                            && pending.KnowledgeSkills.Single().Id == topicId && pending.KnowledgeSkills.Single().Name == "Seattle syndicates"
                            && pending.Languages.Single().Id == languageId && pending.Languages.Single().Name == "Salish"
                            && pending.Languages.Single().Level == Sr6CreationLanguageLevels.Ordered[1],
                            "A detached control changed replacement rows, restored a removed row, or lost a current edit.");

                        await Click("preview");
                        Require(IssuedElements(page).OfType<Label>().Any(row => row.Text?.Contains("Seattle syndicates", StringComparison.Ordinal) == true)
                            && IssuedElements(page).OfType<Label>().Any(row => row.Text?.Contains("Salish", StringComparison.Ordinal) == true),
                            "Final review did not display the edited names.");
                        var confirm = Element<Button>("confirm");
                        await Click("confirm");
                        confirm.IsEnabled = true;
                        await KnowledgeClickAsync(ui, confirm);
                        var saved = store.Get(id).Value!;
                        var quote = saved.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Preview;
                        Require(saved.ContentRevision == before.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision
                            && saved.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Count
                                == before.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Count + 1,
                            "Knowledge review/confirm wrote more than once or did not save.");
                        Require(quote.Knowledge is { Logic: 3, PointsSpent: 3, PointsRemaining: 0 }
                            && JsonSerializer.Serialize(quote.Attributes) == JsonSerializer.Serialize(independent.Attributes)
                            && JsonSerializer.Serialize(quote.Skills) == JsonSerializer.Serialize(independent.Skills),
                            "Knowledge changed Core costs or independent allocations.");
                        savedSelection = KnowledgeDraft(page);
                        savedRevision = saved.ContentRevision;
                        Require(savedSelection.Knowledge!.KnowledgeSkills.Single().Id == topicId
                            && savedSelection.Knowledge.KnowledgeSkills.Single().Name == "Seattle syndicates"
                            && savedSelection.Knowledge.Languages.Single().Id == languageId
                            && savedSelection.Knowledge.Languages.Single().Name == "Salish"
                            && savedSelection.Knowledge.Languages.Single().Level == Sr6CreationLanguageLevels.Ordered[1],
                            "Saved knowledge names, IDs or language level differ from the final review.");

                        // Change the revision underneath this same editor; its issued controls must stop.
                        var staleEntry = Topic(topicId);
                        var stalePicker = Level();
                        var staleRemove = Element<Button>("knowledge-remove-topic-" + topicId.ToString("N"));
                        string beforeRevisionChange = JsonSerializer.Serialize(KnowledgeDraft(page).Knowledge);
                        var current = (await runtime.Coordinator.LoadSr6FoundationAsync()).Value!;
                        var revisionReview = await runtime.Coordinator.PreviewSr6FoundationAsync(current, savedSelection);
                        Require((await runtime.Coordinator.ConfirmSr6FoundationAsync(revisionReview.Value!, true)).Commit is not null,
                            "Could not establish the external revision change.");
                        staleEntry.Text = "Stale revision edit";
                        stalePicker.SelectedIndex = 0;
                        await KnowledgeClickAsync(ui, staleRemove);
                        Require(JsonSerializer.Serialize(KnowledgeDraft(page).Knowledge) == beforeRevisionChange,
                            "A control from an obsolete workspace revision changed this editor.");
                        savedRevision = store.Get(id).Value!.ContentRevision;
                        Require(savedRevision == saved.ContentRevision + 1, "The external revision did not advance the saved character.");
                        IssuedPageLifecycle(page, "OnDisappearing");
                    }

                    // Dispose every presenter/service, then reopen the same saved character and native page.
                    using var restarted = account.Restart();
                    await using (var cold = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                        productionCreationOverview: true, retainedStateDirectory: directory, sr6Decorator: actual => actual,
                        linkedOwners: restarted.Owner, accountService: restarted.Account))
                    {
                        try { await cold.Coordinator.InitializeAsync(); }
                        catch (Exception error)
                        {
                            throw new InvalidOperationException("Knowledge cold restore failed: " + cold.Presenter.State.Error, error);
                        }
                        await AccountStartupTask(cold.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                        await cold.Presenter.LoadAsync(id, CancellationToken.None);
                        var page = new Sr6CreationFoundationPage(cold.Coordinator, knowledgeMode: true);
                        var navigation = new NavigationPage(new ContentPage());
                        await navigation.PushAsync(page, false);
                        var window = new Window(navigation);
                        using var alerts = new IssuedPageAlerts(page, window);
                        await alerts.PreflightAsync();
                        await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                        Require(KnowledgeElement<Entry>(page, "knowledge-native").Text == "Deutsch"
                            && KnowledgeElement<Entry>(page, "knowledge-topic-" + topicId.ToString("N")).Text == "Seattle syndicates"
                            && KnowledgeElement<Entry>(page, "knowledge-language-" + languageId.ToString("N")).Text == "Salish"
                            && KnowledgeElement<Picker>(page, "knowledge-level-" + languageId.ToString("N")).SelectedIndex == 1
                            && KnowledgeDraft(page).Knowledge!.KnowledgeSkills.Count == 1
                            && !IssuedElements(page).Any(row => row.AutomationId == "sr6-foundation-knowledge-topic-" + removedId.ToString("N"))
                            && !IssuedElements(page).Any(row => row.AutomationId == "sr6-foundation-confirm")
                            && new FileWorkspaceStore(directory).Get(id).Value!.ContentRevision == savedRevision,
                            "Cold reopen lost exact knowledge names/IDs/levels/removal or reused a historical confirmation.");
                        IssuedPageLifecycle(page, "OnDisappearing");
                    }
                    ui.AssertHealthy();
                    Console.WriteLine("PASS SR6 Knowledge two topics/language, reviewed text, retained removal, stale controls/revision, single save and cold reopen: "
                        + method + " " + locale);
                }
                finally
                {
                    CultureInfo.CurrentUICulture = previousCulture;
                    Directory.Delete(directory, true);
                }
            }
        });
    }

    private static async Task KnowledgeBootstrapAsync(NativeRewardRuntime runtime, string method)
    {
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        await runtime.Coordinator.CreateRunnerAsync();
        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterRulesetId", "sr6", default);
        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterName", "SR6 Knowledge retention", default);
        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterBuildMethod", method, default);
        await runtime.Coordinator.ExecuteDialogActionAsync("create_character");
        Require(runtime.Coordinator.CanOpenSr6Foundation(), "SR6 Knowledge bootstrap failed: "
            + runtime.Coordinator.State.Error + " / " + runtime.Coordinator.State.Profile?.BuildMethod
            + " / " + runtime.Coordinator.State.Rules?.GameEdition);
    }

    private static Sr6CreationFoundationSelection KnowledgeDraft(Sr6CreationFoundationPage page) =>
        (Sr6CreationFoundationSelection)typeof(Sr6CreationFoundationPage).GetField("_selection", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(page)!;

    private static T KnowledgeElement<T>(Sr6CreationFoundationPage page, string key) where T : Element =>
        IssuedElements(page).OfType<T>().Single(row => row.AutomationId == "sr6-foundation-" + key);

    private static async Task KnowledgeClickAsync(IssuedPageUiContext ui, Button button)
    {
        if (button.AutomationId is "sr6-foundation-preview" or "sr6-foundation-confirm")
            await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
        else
            ((IButtonController)button).SendClicked();
        await ui.DrainDispatchedAsyncVoidAsync();
    }
}
