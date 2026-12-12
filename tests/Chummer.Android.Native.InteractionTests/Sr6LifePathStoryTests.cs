using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.LifeModules;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.LifeModules;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunSr6LifePathStoryAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (string language in new[] { "en", "de", "es" })
            {
                var previousCulture = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                try
                {
                    async Task Step(string name, Func<Task> action)
                    {
                        Console.WriteLine($"STEP Life Path {language}: {name}");
                        try { await action().WaitAsync(TimeSpan.FromSeconds(30)); }
                        catch (TimeoutException error) { throw new TimeoutException($"Life Path {language}: {name}", error); }
                    }
                    Task Appear(NativePageBase page) => Step("appear " + page.AutomationId,
                        () => ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    Task Click(Button button) => Step("click " + button.AutomationId, async () =>
                    {
                        if (button.IsEnabled)
                            await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                        else
                        {
                            // MAUI suppresses Clicked on a disabled control, so
                            // there is no async-void receipt to await. Still send
                            // the gesture and drain any dispatched work before
                            // asserting that the saved revision did not change.
                            ((IButtonController)button).SendClicked();
                            await ui.DrainDispatchedAsyncVoidAsync();
                        }
                    });
                    static Button FindButton(Page page, string id) => IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == id);
                    static void Depart(NativePageBase page) => IssuedPageLifecycle(page, "OnDisappearing");

                    var owners = new ControlledLinkedOwner();
                    var account = DispatchProxy.Create<IAndroidAccountLinkService, OriginSuccessorAccount>();
                    var remote = (OriginSuccessorAccount)account;
                    LifePathBookReadProbe? books = null;
                    await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                        productionCreationOverview: true, linkedOwners: owners, accountService: account,
                        lifeBookDecorator: actual => books = new(actual));
                    await Step("initialize", () => runtime.Coordinator.InitializeAsync());
                    await Step("account startup", () => AccountStartupTask(runtime.Coordinator));
                    async Task Create(string name)
                    {
                        await runtime.Coordinator.CreateRunnerAsync();
                        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterRulesetId", "sr6", default);
                        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterName", name, default);
                        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterBuildMethod", Sr6CharacterCreationBuildMethods.LifePath, default);
                        await runtime.Coordinator.ExecuteDialogActionAsync("create_character");
                    }
                    await Step("create fresh runner", () => Create("Life Path player " + language));
                    Require(runtime.Coordinator.IsCurrentSr6LifePathDraft() && !runtime.Coordinator.CanOpenSr6LifePathStory(),
                        "A newly created Life Path runner must be saved before opening its story.");
                    var build = new BuildPage(runtime.Coordinator);
                    // A managed host has no platform ScrollView handler. Complete
                    // the actual request; otherwise the UI's async-void receipt hangs.
                    var scroll = (IScrollViewController)(ScrollView)build.Content!;
                    int scrollReceipts = 0;
                    scroll.ScrollToRequested += (_, _) => { scrollReceipts++; scroll.SendScrollFinished(); };
                    var navigation = new NavigationPage(build);
                    _ = new Window(navigation);
                    await Appear(build);
                    var disabled = FindButton(build, "sr6-life-path-story-open");
                    string saveFirst = language switch
                    {
                        "de" => "Speichere diesen Runner, um seine Geschichte zu lesen.",
                        "es" => "Guarda este personaje para leer su historia.",
                        _ => "Save this runner to read its story."
                    };
                    Require(!disabled.IsEnabled && IssuedElements(build).OfType<Label>().Any(l => l.Text == saveFirst),
                        "Fresh runner must show a localized save-first message and disabled story entry.");
                    await Step("save exact runner", () => runtime.Coordinator.SaveAsync());
                    await Step("drain saved dashboard", () => ui.DrainDispatchedAsyncVoidAsync());
                    RefreshLifePathBuild(build);
                    var initial = runtime.Coordinator.State;
                    Require(initial.Rules?.Settings == Sr6CharacterCreationBootstrapProfiles.LifePath
                        && runtime.Coordinator.CanOpenSr6LifePathStory() && !runtime.Coordinator.CanOpenSr6Foundation()
                        && !runtime.Coordinator.CanReadRetainedOriginBook() && scrollReceipts > 0,
                        "Saved Life Path bootstrap, method ownership or real scroll receipt failed.");
                    var id = initial.WorkspaceId!.Value;
                    string Stored() => JsonSerializer.Serialize(new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value);
                    var open = FindButton(build, "sr6-life-path-story-open");
                    Require(open.IsEnabled && !IssuedElements(build).Any(e => e.AutomationId == "sr6-foundation-open"),
                        "Saved Life Path must open its own route, not Priority.");
                    await Click(open);
                    Require(navigation.CurrentPage is Sr6LifePathStoryPage, "Life Path did not navigate to its own reader.");
                    var page = (Sr6LifePathStoryPage)navigation.CurrentPage;
                    Depart(build);
                    await Appear(page);
                    Require(IssuedElements(page).Any(e => e.AutomationId == "sr6-life-path-story-empty"),
                        "A new Life Path runner acquired a fabricated story.");
                    Require(IssuedElements(page).OfType<Label>().Any(l => l.AutomationId == "sr6-life-path-story-scope"
                        && l.Text == PhoneStrings.Get("LifePathStoryScope", "missing")), "Missing localized capability limit.");
                    Require(!runtime.Coordinator.CanOpenStandaloneOriginDossier(initial)
                        && runtime.Coordinator.StandaloneOriginDossierBlockReason(initial) is not null,
                        "Generic paid Origin must remain disabled for Life Path.");
                    string before = Stored();
                    var p = initial.Profile!;
                    await Step("reject generic Origin edit", () => runtime.Coordinator.ApplyOriginDossierEditAsync(new(p.Name, p.Alias,
                        p.PlayerName, p.Sex, p.Age, p.Height, p.Weight, p.Hair, p.Eyes, p.Skin, "forbidden", "forbidden", "forbidden")));
                    Require(before == Stored() && runtime.Coordinator.State.ContentRevision == initial.ContentRevision,
                        "Generic Origin bypassed Life Path ownership.");
                    Console.WriteLine("PASS Life Path localized save-first, exact saved route and generic Origin rejection: " + language);

                    // Actual player-visible cancel leaves the saved runner unchanged.
                    await Click(FindButton(page, "sr6-life-path-story-edit"));
                    var cancelled = (Sr6LifePathStoryEditorPage)navigation.CurrentPage;
                    Depart(page);
                    await Appear(cancelled);
                    var cancelledInput = IssuedElements(cancelled).OfType<Editor>().First();
                    cancelledInput.Text = "Discard this unsaved player text";
                    var cancelledSave = FindButton(cancelled, "sr6-life-path-story-save");
                    await Click(FindButton(cancelled, "sr6-life-path-story-cancel"));
                    Depart(cancelled);
                    await Click(cancelledSave);
                    Require(before == Stored() && cancelledInput.Text == string.Empty,
                        "Cancel or a held cancelled control wrote text or retained a private buffer.");
                    await Appear(page);
                    await Click(FindButton(page, "sr6-life-path-story-edit"));
                    var editor = (Sr6LifePathStoryEditorPage)navigation.CurrentPage;
                    Depart(page);
                    await Appear(editor);
                    var story = language switch
                    {
                        "de" => new[] { "Mein Konzept", "Meine Beschreibung", "Mein Hintergrund.\nZweiter Absatz." },
                        "es" => new[] { "Mi concepto", "Mi descripción", "Mi trasfondo.\nSegundo párrafo." },
                        _ => new[] { "My concept", "My description", "My background.\nSecond paragraph." }
                    };
                    foreach (var (field, text) in new[] { ("concept", story[0]), ("description", story[1]), ("background", story[2]) })
                        IssuedElements(editor).OfType<Editor>().Single(e => e.AutomationId == "sr6-life-path-story-" + field + "-input").Text = text;
                    var save = FindButton(editor, "sr6-life-path-story-save");
                    var writtenInputs = IssuedElements(editor).OfType<Editor>().ToArray();
                    string saveLabel = language switch { "de" => "Geschichte speichern", "es" => "Guardar historia", _ => "Save story" };
                    Require(save.Text == saveLabel, "Story save did not use this language's resource.");
                    await Click(save);
                    var saved = runtime.Coordinator.State;
                    Require(saved.WorkspaceId == id && saved.DisplayOwnerContext == initial.DisplayOwnerContext
                        && saved.Profile?.Background == story[2] && saved.ContentRevision == initial.ContentRevision + 1
                        && runtime.Coordinator.CanOpenSr6LifePathStory()
                        && IssuedElements(editor).Any(e => e.AutomationId == "sr6-life-path-story-saved"),
                        $"Player story save failed: revision={saved.ContentRevision}, saved={saved.SavedRevision}, error={saved.Error}");
                    string after = Stored();
                    await Click(save);
                    Require(!await runtime.Coordinator.SaveSr6LifePathStoryAsync(initial, "replayed", "replayed", "replayed", () => true)
                        && after == Stored() && runtime.Coordinator.State.ContentRevision == saved.ContentRevision
                        && writtenInputs.All(input => input.Text == string.Empty),
                        "A repeated save gesture replayed the mutation.");
                    RefreshLifePath(page);
                    Require(IssuedElements(page).Any(e => e.AutomationId == "sr6-life-path-story-reopen")
                        && !IssuedElements(page).Any(e => e.AutomationId == "sr6-life-path-story-background"),
                        "A superseded page silently adopted the later revision.");
                    Depart(editor);
                    await navigation.PopAsync();
                    await navigation.PopAsync();
                    await Appear(build);
                    await Click(FindButton(build, "sr6-life-path-story-open"));
                    var reader = (Sr6LifePathStoryPage)navigation.CurrentPage;
                    Depart(build);
                    await Appear(reader);
                    AssertSavedStory(reader, story);
                    Depart(reader);
                    Require(!IssuedElements(reader).OfType<Label>().Any(), "Departed reader retained visible private text.");
                    await Step("reload exact saved runner", () => runtime.Presenter.LoadAsync(id, default));
                    Require(!runtime.Coordinator.CanOpenSr6LifePathStory(saved), "Reload retained the old display capability.");
                    var reopened = runtime.Coordinator.State;
                    var coldReader = new Sr6LifePathStoryPage(runtime.Coordinator, reopened);
                    await Appear(coldReader);
                    AssertSavedStory(coldReader, story);
                    Require(after == Stored(), "Reading or reopening changed the saved runner.");
                    Console.WriteLine("PASS Life Path player edit, cancellation, one save, exact text and persisted reopen: " + language);

                    // Invalid projections may not read or write, even if a stale control is held.
                    var stateProperty = runtime.Presenter.GetType().GetProperty("State")!;
                    foreach (var invalid in new[]
                    {
                        reopened with { Profile = null },
                        reopened with { Profile = reopened.Profile! with { Created = true } },
                        reopened with { Profile = reopened.Profile! with { BuildMethod = CharacterCreationBuildMethods.LifeModules } },
                        reopened with { Profile = reopened.Profile! with { BuildMethod = Sr6CharacterCreationBuildMethods.Priority } },
                        reopened with { Rules = reopened.Rules! with { GameEdition = "SR5" } },
                        reopened with { Rules = reopened.Rules! with { Settings = Sr6CharacterCreationBootstrapProfiles.Priority } },
                        reopened with { WorkspaceId = new CharacterWorkspaceId("another-runner") },
                        reopened with { DisplayOwnerContext = null }, reopened with { IsBusy = true },
                        reopened with { Error = "unavailable" },
                        reopened with { Session = reopened.Session with { OpenWorkspaces = reopened.Session.OpenWorkspaces
                            .Select(w => w.Id == id ? w with { SavedRevision = reopened.ContentRevision - 1 } : w).ToArray() } }
                    })
                    {
                        stateProperty.SetValue(runtime.Presenter, invalid);
                        Require(!runtime.Coordinator.CanOpenSr6LifePathStory(invalid), "Invalid method/edition/owner/workspace was admitted.");
                        Require(!await runtime.Coordinator.SaveSr6LifePathStoryAsync(reopened, "stale", "stale", "stale", () => true),
                            "Stale editor wrote a changed projection.");
                        RefreshLifePath(coldReader);
                        Require(!IssuedElements(coldReader).Any(e => e.AutomationId == "sr6-life-path-story-background"),
                            "A stale page exposed the prior runner's text.");
                    }
                    stateProperty.SetValue(runtime.Presenter, reopened);
                    using (var cancellation = new CancellationTokenSource())
                    {
                        cancellation.Cancel();
                        try
                        {
                            await runtime.Coordinator.SaveSr6LifePathStoryAsync(reopened, "cancelled", "cancelled", "cancelled", () => true, cancellation.Token);
                            throw new InvalidOperationException("Cancelled save was admitted.");
                        }
                        catch (OperationCanceledException) { }
                    }
                    Require(after == Stored(), "Rejected or cancelled edit changed the persisted runner.");
                    Depart(coldReader);
                    var staleEditor = new Sr6LifePathStoryEditorPage(runtime.Coordinator, reopened);
                    await Appear(staleEditor);
                    var staleSave = FindButton(staleEditor, "sr6-life-path-story-save");
                    Depart(staleEditor);
                    await Step("switch to fresh runner", () => Create("Different Life Path player " + language));
                    Require(runtime.Coordinator.State.WorkspaceId != id && !runtime.Coordinator.CanOpenSr6LifePathStory(),
                        "Fresh switched runner borrowed the saved story capability.");
                    await Click(staleSave);
                    Require(!await runtime.Coordinator.SaveSr6LifePathStoryAsync(reopened, "wrong runner", "wrong runner", "wrong runner", () => true)
                        && after == Stored() && runtime.Coordinator.State.Profile?.Background != story[2],
                        "A stale editor modified the fresh runner or old saved story.");
                    await Step("return to saved runner", () => runtime.Coordinator.SwitchWorkspaceAsync(
                        runtime.Coordinator.State.Session.OpenWorkspaces.Single(workspace => workspace.Id == id)));
                    Require(runtime.Coordinator.State.WorkspaceId != id && runtime.Coordinator.State.IsDirty,
                        "Switching away from a fresh unsaved runner bypassed Core's save/discard guard.");
                    await Step("save fresh runner before switching", () => runtime.Coordinator.SaveAsync());
                    await Step("return through saved roster", () => runtime.Coordinator.SwitchWorkspaceAsync(
                        runtime.Coordinator.State.Session.OpenWorkspaces.Single(workspace => workspace.Id == id)));
                    var beforeOwnerChange = runtime.Coordinator.State;
                    var queuedEditor = new Sr6LifePathStoryEditorPage(runtime.Coordinator, beforeOwnerChange);
                    await Appear(queuedEditor);
                    var queuedInputs = IssuedElements(queuedEditor).OfType<Editor>().ToArray();
                    Require(queuedInputs.Length == 3 && runtime.Coordinator.CanOpenSr6LifePathStory(beforeOwnerChange),
                        $"Returning through the roster did not restore the saved runner's exact story scope. "
                        + $"fields={queuedInputs.Length}, workspace={runtime.Coordinator.State.WorkspaceId}, expected={id}, "
                        + $"active={runtime.Coordinator.State.Session.ActiveWorkspaceId}, busy={runtime.Coordinator.State.IsBusy}, "
                        + $"revision={runtime.Coordinator.State.ContentRevision}/{runtime.Coordinator.State.SavedRevision}, "
                        + $"current={runtime.Coordinator.CanOpenSr6LifePathStory()}, sameProfile={ReferenceEquals(beforeOwnerChange.Profile, runtime.Coordinator.State.Profile)}, "
                        + $"method={runtime.Coordinator.State.Profile?.BuildMethod}, settings={runtime.Coordinator.State.Rules?.Settings}, "
                        + $"error={runtime.Coordinator.State.Error}");
                    queuedInputs[0].Text = "Private text waiting for admission";
                    var queuedSave = FindButton(queuedEditor, "sr6-life-path-story-save");
                    var activation = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_workspaceActivationGate",
                        BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
                    await activation.WaitAsync();
                    Task waiting;
                    try
                    {
                        waiting = ui.BeginAsyncVoid(() => ((IButtonController)queuedSave).SendClicked());
                        Require(!waiting.IsCompleted && queuedInputs.All(input => input.Text == string.Empty)
                            && !IssuedElements(queuedEditor).OfType<InputView>().Any(),
                            "Waiting save retained visible private input or bypassed the activation gate.");
                        owners.Set(ContactsOwnerB); owners.Set(OwnerScope.LocalSingleUser);
                    }
                    finally { activation.Release(); }
                    await Step("reject queued save after account change", () => waiting);
                    Require(!IssuedElements(queuedEditor).Any(e => e.AutomationId == "sr6-life-path-story-saved"),
                        "A queued save claimed success after its original account changed.");
                    Depart(queuedEditor);
                    RefreshLifePath(coldReader);
                    Require(!runtime.Coordinator.CanOpenSr6LifePathStory(beforeOwnerChange)
                        && !await runtime.Coordinator.SaveSr6LifePathStoryAsync(beforeOwnerChange, "owner", "owner", "owner", () => true)
                        && !IssuedElements(coldReader).Any(e => e.AutomationId == "sr6-life-path-story-background") && after == Stored(),
                        "Owner A to B to A revived an old story capability.");
                    Require(books!.Reads == 0 && remote.Requests == 0 && remote.Reads == 0 && remote.Acceptances == 0,
                        "The SR6 player-story route entered the SR5 book service or a provider lifecycle.");
                    Console.WriteLine("PASS Life Path revision/edition/runner/account/cancellation guards and zero book/provider calls: " + language);
                    ui.AssertHealthy();
                }
                finally { CultureInfo.CurrentUICulture = previousCulture; }
            }
        }).WaitAsync(TimeSpan.FromMinutes(4));
    }

    private static void RefreshLifePath(Sr6LifePathStoryPage page)
        => typeof(Sr6LifePathStoryPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
    private static void RefreshLifePathBuild(BuildPage page)
        => typeof(BuildPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);

    private static void AssertSavedStory(Sr6LifePathStoryPage page, string[] story)
    {
        var elements = IssuedElements(page).ToArray();
        Require(elements.OfType<Label>().Single(l => l.AutomationId == "sr6-life-path-story-concept").Text == story[0]
            && elements.OfType<Label>().Single(l => l.AutomationId == "sr6-life-path-story-description").Text == story[1]
            && elements.OfType<Label>().Single(l => l.AutomationId == "sr6-life-path-story-background").Text == story[2],
            "Saved player text was rewritten or lost.");
        Require(!elements.OfType<InputView>().Any() && !elements.OfType<Picker>().Any()
            && elements.OfType<Button>().All(b => b.AutomationId == "sr6-life-path-story-edit"
                || b.AutomationId == "sr6-life-path-chapter-new" || b.AutomationId?.StartsWith("sr6-life-path-chapter-edit-", StringComparison.Ordinal) == true),
            "Player story reader exposed unsupported module choices or generation.");
    }

    private sealed class LifePathBookReadProbe(IOwnerBoundLifeModuleBookService actual) : IOwnerBoundLifeModuleBookService
    {
        internal int Reads;
        public LifeModuleOriginDossierResult<OriginStoryArcSeed> Load(OwnerContextStamp owner,
            CharacterWorkspaceId workspace, long revision, long savedRevision)
        { Reads++; return actual.Load(owner, workspace, revision, savedRevision); }
    }
}
