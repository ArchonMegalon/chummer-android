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
                    var profileOnly = runtime.Coordinator.State;
                    Require((await runtime.Coordinator.LoadSr6LifePathChaptersAsync(profileOnly, () => true)).Value is not null
                        && core!.ProfileConfirms == 1, "Atomic profile edit must retain a valid Core chapter binding.");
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
                        Require(runtime.Coordinator.CanOpenSr6LifePathStory(), "Reader requires a current saved owner/runner display.");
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
                    Require(Button(reader!, "sr6-life-path-story-edit").IsEnabled, "Profile edit must remain available after chapters.");
                    var pendingBeforeProfile = (await runtime.Coordinator.PreviewSr6LifePathChapterAsync(savedStory,
                        chapter with { Text = "Stale across profile save" }, () => true)).Value!;
                    string chapterHistory = JsonSerializer.Serialize(new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!
                        .Document.AuxiliaryState.Sr6LifePathPlayerStoryReceipts);
                    async Task<Sr6LifePathStoryEditorPage> OpenProfile(string concept, string description, string background)
                    {
                        await Read();
                        await Click(Button(reader!, "sr6-life-path-story-edit"));
                        var profileEditor = (Sr6LifePathStoryEditorPage)navigation.CurrentPage;
                        Depart(reader!);
                        await Appear(profileEditor);
                        foreach (var (field, value) in new[] { ("concept", concept), ("description", description), ("background", background) })
                            IssuedElements(profileEditor).OfType<Editor>().Single(e => e.AutomationId == "sr6-life-path-story-" + field + "-input").Text = value;
                        return profileEditor;
                    }
                    var cancelledProfile = await OpenProfile("Cancelled", "Cancelled", "Cancelled");
                    var cancelledProfileSave = Button(cancelledProfile, "sr6-life-path-story-save");
                    string beforeProfile = Stored();
                    await Click(Button(cancelledProfile, "sr6-life-path-story-cancel"));
                    Depart(cancelledProfile);
                    await Click(cancelledProfileSave);
                    Require(Stored() == beforeProfile && core!.ProfileConfirms == 1, "Profile cancel or held save changed chapter history.");
                    var oldProfileDisplay = runtime.Coordinator.State;
                    var profileEditor = await OpenProfile("Changed concept " + language, "", "Changed background.\nSecond paragraph.");
                    var profileSave = Button(profileEditor, "sr6-life-path-story-save");
                    await Click(profileSave);
                    var profileCommand = core!.ProfileCommand!;
                    Require(core.ProfileConfirms == 2 && profileCommand.ExplicitlyConfirmed && profileCommand.OperationId != Guid.Empty
                        && profileCommand.Binding.ContentRevision == oldProfileDisplay.ContentRevision
                        && profileCommand.Profile == new Sr6LifePathProfile("Changed concept " + language, "", "Changed background.\nSecond paragraph.")
                        && runtime.Coordinator.State.ContentRevision == oldProfileDisplay.ContentRevision + 1
                        && runtime.Coordinator.State.SavedRevision == runtime.Coordinator.State.ContentRevision
                        && IssuedElements(profileEditor).Any(e => e.AutomationId == "sr6-life-path-story-saved"),
                        "Profile confirmation did not capture and save all manual fields once.");
                    string afterProfile = Stored();
                    await Click(profileSave);
                    Require(afterProfile == Stored() && core.ProfileConfirms == 2 && core.ProfileCommand == profileCommand,
                        "Held profile control replayed its command.");
                    Require(!(await runtime.Coordinator.ConfirmSr6LifePathChapterAsync(pendingBeforeProfile, true, () => true)).Saved
                        && !await runtime.Coordinator.SaveSr6LifePathStoryAsync(oldProfileDisplay, "stale", "stale", "stale", () => true)
                        && core.ChapterConfirms == 1 && core.ProfileConfirms == 2 && Stored() == afterProfile,
                        "A held chapter review or profile editor survived a revision change.");
                    Require(JsonSerializer.Serialize(new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!
                        .Document.AuxiliaryState.Sr6LifePathPlayerStoryReceipts) == chapterHistory,
                        "Profile save rewrote or duplicated accepted chapter receipts.");
                    Depart(profileEditor);
                    await Read();
                    var composed = (await runtime.Coordinator.LoadSr6LifePathChaptersAsync(runtime.Coordinator.State, () => true)).Value!;
                    if (language == "en")
                    {
                        string expected = Path.Combine(runtime.StateDirectory, "expected-life-path-story.json");
                        File.WriteAllText(expected, JsonSerializer.Serialize(composed));
                        await VerifySr6LifePathReopenAsync(contentRoot, runtime.StateDirectory, id.Value, expected);
                        var start = new System.Diagnostics.ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
                        foreach (var argument in new[] { typeof(Program).Assembly.Location, "--sr6-life-path-reopen", contentRoot,
                            runtime.StateDirectory, id.Value, expected }) start.ArgumentList.Add(argument);
                        using var process = System.Diagnostics.Process.Start(start)!;
                        var output = process.StandardOutput.ReadToEndAsync();
                        var errors = process.StandardError.ReadToEndAsync();
                        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(45)); }
                        catch
                        {
                            if (!process.HasExited) process.Kill(entireProcessTree: true);
                            throw;
                        }
                        Require(process.ExitCode == 0, "Fresh-process Core reopen failed: " + await output + await errors);
                        foreach (var line in (await output).Split('\n').Where(line => line.StartsWith("PASS SR6", StringComparison.Ordinal)))
                            Console.WriteLine(line);
                        Require(Stored() == afterProfile, "Fresh object/process reopen changed stored history.");
                        Console.WriteLine("PASS SR6 profile/chapter saved reopen: fresh runtime object and separate dotnet process");
                    }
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

                    // Lost or malformed acknowledgements must not refresh, claim
                    // success or repeat a command; reopening reconciles durable Core state.
                    foreach (string fault in new[] { "lost", "schema", "command", "revision", "digest" })
                    {
                        var uncertainProfile = await OpenProfile("Uncertain " + fault, "Manual description", "Manual background");
                        var displayBeforeFault = runtime.Coordinator.State;
                        int attempts = core.ProfileConfirms;
                        core.LoseProfileResponse = fault == "lost";
                        core.AlterProfileResponse = commit => commit with { Receipt = fault switch
                        {
                            "schema" => commit.Receipt with { Schema = "unknown" },
                            "command" => commit.Receipt with { Command = commit.Receipt.Command with { OperationId = Guid.NewGuid() } },
                            "revision" => commit.Receipt with { CommittedContentRevision = commit.Receipt.CommittedContentRevision + 1 },
                            "digest" => commit.Receipt with { ReceiptDigest = "invalid" },
                            _ => commit.Receipt
                        } };
                        var uncertainSave = Button(uncertainProfile, "sr6-life-path-story-save");
                        await Click(uncertainSave);
                        await Click(uncertainSave);
                        Require(core.ProfileConfirms == attempts + 1 && runtime.Coordinator.State.ContentRevision == displayBeforeFault.ContentRevision
                            && runtime.Coordinator.State.Profile == displayBeforeFault.Profile
                            && !IssuedElements(uncertainProfile).Any(e => e.AutomationId == "sr6-life-path-story-saved")
                            && IssuedElements(uncertainProfile).OfType<Label>().Any(l => l.Text == PhoneStrings.Get("LifePathStoryUnknown", "missing")),
                            "Uncertain profile response refreshed, claimed success or repeated the operation: " + fault);
                        Depart(uncertainProfile);
                        core.LoseProfileResponse = false;
                        core.AlterProfileResponse = null;
                        await runtime.Presenter.LoadAsync(id, default);
                        await Read();
                        Require(runtime.Coordinator.State.Profile!.Concept == "Uncertain " + fault
                            && runtime.Coordinator.State.ContentRevision == displayBeforeFault.ContentRevision + 1
                            && (await runtime.Coordinator.LoadSr6LifePathChaptersAsync(runtime.Coordinator.State, () => true)).Value!
                                .PlayerChapters.Single().Chapter.Text == "Saved despite a lost response",
                            $"Authoritative reopen did not reconcile {fault}: outcome={core.ProfileResult?.Outcome}, blockers={string.Join(",", core.ProfileResult?.Blockers ?? [])}, "
                            + $"concept={runtime.Coordinator.State.Profile?.Concept}, revision={runtime.Coordinator.State.ContentRevision}/{displayBeforeFault.ContentRevision}, "
                            + $"chapter={(await runtime.Coordinator.LoadSr6LifePathChaptersAsync(runtime.Coordinator.State, () => true)).Value?.PlayerChapters.Single().Chapter.Text}");
                    }
                    var racedProfile = await OpenProfile("Losing edit", "Losing description", "Losing background");
                    var racedDisplay = runtime.Coordinator.State;
                    core.BeforeProfileConfirm = () =>
                    {
                        core.BeforeProfileConfirm = null;
                        var command = core.ProfileCommand! with { OperationId = Guid.NewGuid(), Profile = new("Winning edit", "", "") };
                        Require(core.ConfirmLifePathProfile(racedDisplay.DisplayOwnerContext!.Value, command).Value is not null,
                            "Competing Core profile save failed.");
                    };
                    await Click(Button(racedProfile, "sr6-life-path-story-save"));
                    Require(!IssuedElements(racedProfile).Any(e => e.AutomationId == "sr6-life-path-story-saved")
                        && runtime.Coordinator.State.ContentRevision == racedDisplay.ContentRevision,
                        "A stale Core revision was accepted or refreshed as this editor's success.");
                    Depart(racedProfile);
                    await runtime.Presenter.LoadAsync(id, default);
                    await Read();
                    Require(runtime.Coordinator.State.Profile!.Concept == "Winning edit", "Revision race overwrote the winner.");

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
                    // The controlled owner rotates stamps without raising the
                    // account service event. Rehydrate both presenters as that event does.
                    await runtime.Shell.InitializeAsync(default);
                    await runtime.Presenter.InitializeAsync(default);
                    await runtime.Presenter.LoadAsync(id, default);
                    var lateProfile = await OpenProfile("Committed before account departure", "", "Private old-account profile");
                    var privateFields = IssuedElements(lateProfile).OfType<Editor>().ToArray();
                    var lateSave = Button(lateProfile, "sr6-life-path-story-save");
                    var committed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    using var releaseResponse = new ManualResetEventSlim();
                    core.AfterProfileConfirm = () =>
                    {
                        committed.SetResult();
                        Require(releaseResponse.Wait(TimeSpan.FromSeconds(15)), "Late response test was not released.");
                    };
                    int beforeLate = core.ProfileConfirms;
                    var lateTask = ui.BeginAsyncVoid(() => ((IButtonController)lateSave).SendClicked());
                    await committed.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    try
                    {
                        owners.Set(ContactsOwnerB);
                        owners.Set(OwnerScope.LocalSingleUser);
                        Require(privateFields.All(field => field.Text == string.Empty), "Account departure retained private profile buffers.");
                    }
                    finally { releaseResponse.Set(); }
                    await lateTask.WaitAsync(TimeSpan.FromSeconds(15));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    core.AfterProfileConfirm = null;
                    await Click(lateSave);
                    Require(core.ProfileConfirms == beforeLate + 1
                        && !IssuedElements(lateProfile).Any(e => e.AutomationId == "sr6-life-path-story-saved"),
                        "A late response crossed the owner epoch or a held control resubmitted it.");
                    Depart(lateProfile);
                    await runtime.Shell.InitializeAsync(default);
                    await runtime.Presenter.InitializeAsync(default);
                    await runtime.Presenter.LoadAsync(id, default);
                    await Read();
                    Require(runtime.Coordinator.State.Profile!.Concept == "Committed before account departure"
                        && (await runtime.Coordinator.LoadSr6LifePathChaptersAsync(runtime.Coordinator.State, () => true)).Value!
                            .PlayerChapters.Single().Chapter.Text == "Saved despite a lost response",
                        "Reopen lost the original owner's committed profile or chapter after a late response.");
                    Require(books!.Reads == 0 && remote.Requests == 0 && remote.Reads == 0 && remote.Acceptances == 0,
                        "Player chapters invoked the generic book/provider lifecycle.");
                    Console.WriteLine("PASS SR6 player chapters: actual Core read/review/cancel/create/edit/reload, stale/duplicate/uncertain/account guards, both profile/chapter orders, profile receipt validation, stale revision, late owner response and no provider calls: " + language);
                    ui.AssertHealthy();
                }
                finally { CultureInfo.CurrentUICulture = previousCulture; }
            }
        });
    }
    internal static async Task RunSr6LifePathReopenAsync(string contentRoot, string directory, string workspace, string expected)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(() => VerifySr6LifePathReopenAsync(contentRoot, directory, workspace, expected));
    }

    private static async Task VerifySr6LifePathReopenAsync(string contentRoot, string directory, string workspace, string expected)
    {
        var owners = new ControlledLinkedOwner();
        var account = DispatchProxy.Create<IAndroidAccountLinkService, OriginSuccessorAccount>();
        await using var cold = new NativeRewardRuntime(contentRoot, creationBootstrap: true, productionCreationOverview: true,
            linkedOwners: owners, accountService: account, retainedStateDirectory: directory);
        var id = new Chummer.Contracts.Workspaces.CharacterWorkspaceId(workspace);
        string before = JsonSerializer.Serialize(new FileWorkspaceStore(directory).Get(id).Value);
        try { await cold.Coordinator.InitializeAsync(); }
        catch (InvalidOperationException error)
        { throw new InvalidOperationException("Fresh runtime initialization: " + cold.Presenter.State.Error, error); }
        await AccountStartupTask(cold.Coordinator);
        await cold.Presenter.LoadAsync(id, default);
        var result = await cold.Coordinator.LoadSr6LifePathChaptersAsync(cold.Coordinator.State, () => true);
        Require(result.Value is not null, "Fresh runtime Core story load: " + string.Join(", ", result.Blockers));
        Require(JsonSerializer.Serialize(result.Value) == File.ReadAllText(expected)
            && cold.Coordinator.State.WorkspaceId == id && cold.Coordinator.State.Profile!.BuildMethod == Sr6CharacterCreationBuildMethods.LifePath
            && cold.Coordinator.State.Profile.Concept == "Changed concept en"
            && cold.Coordinator.State.Profile.Description == ""
            && cold.Coordinator.State.Profile.Background == "Changed background.\nSecond paragraph."
            && JsonSerializer.Serialize(new FileWorkspaceStore(directory).Get(id).Value) == before,
            "A fresh runtime did not reopen exact profile/chapter history without mutation.");
        Console.WriteLine("PASS SR6 saved Core profile/chapter readback in process " + Environment.ProcessId);
    }

}
