using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunSr6LifePathChaptersAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (var language in new[] { "en", "de", "es" })
            {
                var previousCulture = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                try
                {
                    async Task Step(string name, Func<Task> action)
                    {
                        Console.WriteLine($"STEP chapters {language}: {name}");
                        try { await action().WaitAsync(TimeSpan.FromSeconds(30)); }
                        catch (TimeoutException error) { throw new TimeoutException(name, error); }
                    }
                    Task Appear(NativePageBase page) => Step("appear " + page.AutomationId,
                        () => ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    static void Depart(NativePageBase page) => IssuedPageLifecycle(page, "OnDisappearing");
                    static Button Button(Page page, string id) => IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == id);
                    async Task Click(Button button)
                    {
                        if (button.IsEnabled) await Step("click " + button.AutomationId,
                            () => ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                        else { ((IButtonController)button).SendClicked(); await ui.DrainDispatchedAsyncVoidAsync(); }
                    }
                    var owners = new ControlledLinkedOwner();
                    var account = DispatchProxy.Create<IAndroidAccountLinkService, OriginSuccessorAccount>();
                    var remote = (OriginSuccessorAccount)account;
                    Sr6Probe? core = null;
                    LifePathBookReadProbe? books = null;
                    await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                        productionCreationOverview: true, linkedOwners: owners, accountService: account,
                        sr6Decorator: actual => core = new(actual, SynchronizationContext.Current!),
                        lifeBookDecorator: actual => books = new(actual));
                    await Step("runtime.Coordinator.InitializeAsync", () => runtime.Coordinator.InitializeAsync());
                    await Step("AccountStartupTask", () => AccountStartupTask(runtime.Coordinator));
                    await Step("runtime.Coordinator.CreateRunnerAsync", () => runtime.Coordinator.CreateRunnerAsync());
                    await runtime.Presenter.UpdateDialogFieldAsync("newCharacterRulesetId", "sr6", default);
                    await runtime.Presenter.UpdateDialogFieldAsync("newCharacterName", "Player chapters " + language, default);
                    await runtime.Presenter.UpdateDialogFieldAsync("newCharacterBuildMethod", Sr6CharacterCreationBuildMethods.LifePath, default);
                    await Step("runtime.Coordinator.ExecuteDialogActionAsync", () => runtime.Coordinator.ExecuteDialogActionAsync("create_character"));
                    await Step("runtime.Coordinator.SaveAsync", () => runtime.Coordinator.SaveAsync());
                    var baseline = runtime.Coordinator.State;
                    Require(await runtime.Coordinator.SaveSr6LifePathStoryAsync(baseline, "My concept", "My description", "My background", () => true),
                        "Existing profile text editor must remain usable.");
                    Console.WriteLine("STEP profile binding gap");
                    var profileOnly = runtime.Coordinator.State;
                    Require((await runtime.Coordinator.LoadSr6LifePathChaptersAsync(profileOnly, () => true)).Value is null
                        && core!.ChapterLoadBlockers.Contains(Sr6CreationFoundationBlockers.StaleBinding),
                        "Candidate metadata/bootstrap binding gap changed; reassess this explicit integration limit.");
                    // The actual candidate accepts chapters on an unchanged, canonical bootstrap.
                    await Step("runtime.Coordinator.CreateRunnerAsync", () => runtime.Coordinator.CreateRunnerAsync());
                    await runtime.Presenter.UpdateDialogFieldAsync("newCharacterRulesetId", "sr6", default);
                    await runtime.Presenter.UpdateDialogFieldAsync("newCharacterName", "Chapter-only draft " + language, default);
                    await runtime.Presenter.UpdateDialogFieldAsync("newCharacterBuildMethod", Sr6CharacterCreationBuildMethods.LifePath, default);
                    await Step("runtime.Coordinator.ExecuteDialogActionAsync", () => runtime.Coordinator.ExecuteDialogActionAsync("create_character"));
                    await Step("runtime.Coordinator.SaveAsync", () => runtime.Coordinator.SaveAsync());
                    Console.WriteLine("STEP canonical chapter binding");
                    var original = runtime.Coordinator.State;
                    var id = original.WorkspaceId!.Value;
                    string Stored() => JsonSerializer.Serialize(new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value);
                    var story = (await runtime.Coordinator.LoadSr6LifePathChaptersAsync(original, () => true)).Value!;
                    Require(story is { PlayerChapters.Count: 0, Chapters.Count: 0 }
                        && story.Blockers.Contains(Sr6LifePathBlockers.ContentUnavailable) && !string.IsNullOrWhiteSpace(story.RequiredContent)
                        && !runtime.Coordinator.CanOpenSr6Foundation() && !runtime.Coordinator.CanOpenStandaloneOriginDossier(original),
                        $"Actual Core must expose player prose with unavailable licensed content and no generic completion route. Current={runtime.Coordinator.CanOpenSr6LifePathStory(original)}, story={story is not null}, Core blockers={string.Join(',', core!.ChapterLoadBlockers)}");
                    var navigation = new NavigationPage(new ContentPage());
                    _ = new Window(navigation);
                    Sr6LifePathStoryPage? reader = null;
                    async Task Read()
                    {
                        reader = new(runtime.Coordinator, runtime.Coordinator.State);
                        await navigation.PushAsync(reader);
                        await Appear(reader);
                        Require(!IssuedElements(reader).Any(e => e.AutomationId == "sr6-life-path-chapters-unavailable"), "Actual reader did not load chapters.");
                    }
                    async Task<Sr6LifePathChapterEditorPage> Open(string buttonId)
                    {
                        await Click(Button(reader!, buttonId));
                        var editor = (Sr6LifePathChapterEditorPage)navigation.CurrentPage;
                        Depart(reader!);
                        await Appear(editor);
                        return editor;
                    }
                    static Editor Field(Page page, string id) => IssuedElements(page).OfType<Editor>()
                        .Single(e => e.AutomationId == "sr6-life-path-chapter-" + id + "-input");
                    async Task Review(Sr6LifePathChapterEditorPage editor, string title, string text)
                    {
                        Field(editor, "title").Text = title;
                        Field(editor, "text").Text = text;
                        var review = Button(editor, "sr6-life-path-chapter-review");
                        Require(review.Text == PhoneStrings.Get("LifePathChapterReview", "missing"), "Review label was not localized.");
                        await Click(review);
                        Require(!IssuedElements(editor).OfType<InputView>().Any()
                            && IssuedElements(editor).OfType<Label>().Any(l => l.AutomationId == "sr6-life-path-chapter-review-text" && l.Text == text),
                            "Review must display the exact Core chapter before save.");
                    }
                    string before = Stored();
                    await Read();
                    var cancelled = await Open("sr6-life-path-chapter-new");
                    await Review(cancelled, "Cancelled", "Do not save this chapter.");
                    var cancelledSave = Button(cancelled, "sr6-life-path-chapter-save");
                    await Click(Button(cancelled, "sr6-life-path-chapter-cancel"));
                    Depart(cancelled);
                    await Click(cancelledSave);
                    Require(Stored() == before && core!.ChapterConfirms == 0, "Review/cancel or a held control changed the saved runner.");

                    await Read();
                    var editor = await Open("sr6-life-path-chapter-new");
                    string title = language switch { "de" => "Mein erstes Kapitel", "es" => "Mi primer capítulo", _ => "My first chapter" };
                    string prose = language switch { "de" => "Meine eigenen Worte.\nEin neuer Absatz.", "es" => "Mis propias palabras.\nOtro párrafo.", _ => "My own words.\nAnother paragraph." };
                    await Review(editor, title, prose);
                    var abandonedReview = Button(editor, "sr6-life-path-chapter-save");
                    await Click(Button(editor, "sr6-life-path-chapter-change"));
                    await Click(abandonedReview);
                    Require(Stored() == before && Field(editor, "text").Text == prose, "Keep editing lost prose or accepted an abandoned review.");
                    await Review(editor, title, prose);
                    var save = Button(editor, "sr6-life-path-chapter-save");
                    await Click(save);
                    Require(runtime.Coordinator.State.ContentRevision == original.ContentRevision + 1
                        && runtime.Coordinator.State.Profile == original.Profile && core!.ChapterConfirms == 1
                        && IssuedElements(editor).OfType<Label>().Any(l => l.Text == PhoneStrings.Get("LifePathChapterSaved", "missing")),
                        "Actual Core chapter commit did not save/reload exactly once or changed personal profile values.");
                    string savedBytes = Stored();
                    await Click(save);
                    Require(savedBytes == Stored() && core!.ChapterConfirms == 1, "A duplicate gesture replayed a chapter commit.");
                    Depart(editor);
                    await Read();
                    var savedStory = (await runtime.Coordinator.LoadSr6LifePathChaptersAsync(runtime.Coordinator.State, () => true)).Value!;
                    var chapter = savedStory.PlayerChapters.Single().Chapter;
                    Require(chapter.Title == title && chapter.Text == prose
                        && IssuedElements(reader!).OfType<Label>().Any(l => l.Text == prose), "Cold store/read lost accepted prose.");
                    Require(!Button(reader!, "sr6-life-path-story-edit").IsEnabled, "Generic profile edit must not invalidate accepted chapters.");
                    var protectedDisplay = runtime.Coordinator.State;
                    string protectedBytes = Stored();
                    Require(!await runtime.Coordinator.SaveSr6LifePathStoryAsync(protectedDisplay, "Changed", "Changed", "Changed", () => true)
                        && runtime.Coordinator.State == protectedDisplay && Stored() == protectedBytes,
                        "The coordinator must preserve accepted chapters and original profile values until Core supports metadata rebinding.");
                    var edited = await Open("sr6-life-path-chapter-edit-" + chapter.ChapterId);
                    Require(Field(edited, "title").Text == title && Field(edited, "text").Text == prose, "Editing did not use the saved chapter.");
                    await Review(edited, title, prose + " Edited.");
                    await Click(Button(edited, "sr6-life-path-chapter-save"));
                    Depart(edited);
                    var afterEdit = runtime.Coordinator.State;
                    var editedStory = (await runtime.Coordinator.LoadSr6LifePathChaptersAsync(afterEdit, () => true)).Value!;
                    Require(editedStory.PlayerChapters.Single().Chapter == chapter with { Text = prose + " Edited." }
                        && new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!.Document.AuxiliaryState.Sr6LifePathPlayerStoryReceipts!.Count == 2,
                        "An edit must keep the stable chapter ID and retain both Core receipts.");
                    var pending = (await runtime.Coordinator.PreviewSr6LifePathChapterAsync(editedStory,
                        chapter with { Text = "Stale review" }, () => true)).Value!;
                    Require(!(await runtime.Coordinator.ConfirmSr6LifePathChapterAsync(pending, false, () => true)).Saved,
                        "A chapter was saved without explicit confirmation.");
                    var winning = (await runtime.Coordinator.PreviewSr6LifePathChapterAsync(editedStory,
                        chapter with { Text = prose + " Current." }, () => true)).Value!;
                    Require((await runtime.Coordinator.ConfirmSr6LifePathChapterAsync(winning, true, () => true)).Saved, "Current review failed.");
                    string currentBytes = Stored();
                    Require(!(await runtime.Coordinator.ConfirmSr6LifePathChapterAsync(pending, true, () => true)).Saved
                        && !(await runtime.Coordinator.ConfirmSr6LifePathChapterAsync(winning, true, () => true)).Saved
                        && Stored() == currentBytes && core!.ChapterConfirms == 3, "Stale/repeated reviews changed the accepted chapter.");

                    await Read();
                    var uncertain = await Open("sr6-life-path-chapter-edit-" + chapter.ChapterId);
                    await Review(uncertain, title, "Saved despite a lost response");
                    var beforeUnknown = runtime.Coordinator.State;
                    core!.LoseChapterResponse = true;
                    var unknownSave = Button(uncertain, "sr6-life-path-chapter-save");
                    await Click(unknownSave);
                    await Click(unknownSave);
                    Require(core.ChapterConfirms == 4 && runtime.Coordinator.State.ContentRevision == beforeUnknown.ContentRevision
                        && runtime.Coordinator.State.Profile == beforeUnknown.Profile
                        && IssuedElements(uncertain).OfType<Label>().Any(l => l.Text == PhoneStrings.Get("LifePathChapterUnknown", "missing")),
                        "An uncertain result must retain the displayed values and never claim success or resubmit.");
                    Depart(uncertain);
                    core.LoseChapterResponse = false;
                    await runtime.Presenter.LoadAsync(id, default);
                    await Read();
                    Require(IssuedElements(reader!).OfType<Label>().Any(l => l.Text == "Saved despite a lost response"),
                        "Reopening must reconcile the actual saved chapter after a lost response.");

                    var changedOwner = await Open("sr6-life-path-chapter-edit-" + chapter.ChapterId);
                    var privateInput = Field(changedOwner, "text");
                    await Review(changedOwner, title, "Private old-account chapter");
                    var oldAccountSave = Button(changedOwner, "sr6-life-path-chapter-save");
                    var activation = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
                    string ownerBytes = Stored();
                    await activation.WaitAsync();
                    Task waiting;
                    try
                    {
                        waiting = ui.BeginAsyncVoid(() => ((IButtonController)oldAccountSave).SendClicked());
                        Require(!waiting.IsCompleted, "Save bypassed the workspace gate.");
                        owners.Set(ContactsOwnerB); owners.Set(OwnerScope.LocalSingleUser);
                    }
                    finally { activation.Release(); }
                    await waiting;
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(Stored() == ownerBytes && core.ChapterConfirms == 4 && privateInput.Text == string.Empty
                        && !IssuedElements(changedOwner).Any(e => e.AutomationId == "sr6-life-path-chapter-review-text"),
                        "Account A/B/A revived a queued review or retained private text.");
                    Require(books!.Reads == 0 && remote.Requests == 0 && remote.Reads == 0 && remote.Acceptances == 0,
                        "Player chapters invoked the generic book/provider lifecycle.");
                    Console.WriteLine("PASS SR6 player chapters: actual Core read/review/cancel/create/edit/reload, stale/duplicate/uncertain/account guards, profile retention and no provider calls: " + language);
                    ui.AssertHealthy();
                }
                finally { CultureInfo.CurrentUICulture = previousCulture; }
            }
        });
    }
}
