using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;
using Microsoft.Maui.Controls;

public interface IDowntimeTrainingReadClient : IChummerClient, IOwnerBoundWorkspaceProjectionClient,
    IOwnerBoundWorkspaceMutationClient, IOwnerBoundWorkspacePersistenceClient,
    IOwnerBoundWorkspaceDisplayObservationClient, IOwnerBoundWorkspaceRefreshObservationClient,
    IOwnerBoundShellStateClient, IWorkspaceWizardMutationClient { }

public class DowntimeTrainingReadProxy : DispatchProxy
{
    public IChummerClient Inner = null!;
    public Func<Task<bool>>? BeforeRead;
    public int Reads;
    public int AttributeApplies, Saves, LostSaveReplies;
    public bool LoseNextSaveReply;
    public bool ReportAttributeNotFound;
    public WorkspaceWizardRequest? AttributeRequest;
    public WorkspaceWizardResult? AttributeApplyResult, AttributeLookupResult;

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == "GetWorkspaceAsync") return ReadAsync(method, args);
        if (method.Name == nameof(IWorkspaceWizardMutationClient.ApplyWizardMutationAsync)
            && args?.OfType<WorkspaceWizardRequest>().SingleOrDefault()?.Action is WorkspaceAttributeAdvance)
            return ApplyAttributeAsync(method, args!);
        if (method.Name == nameof(IWorkspaceWizardMutationClient.LookupWizardMutationAsync)
            && args?.OfType<WorkspaceWizardRequest>().SingleOrDefault()?.Action is WorkspaceAttributeAdvance)
            return LookupAttributeAsync(method, args!);
        if (method.DeclaringType == typeof(IOwnerBoundWorkspacePersistenceClient)
            && method.Name == nameof(IOwnerBoundWorkspacePersistenceClient.SaveAsync))
            return SaveAsync(method, args);
        return Forward(method, args);
    }

    private async Task<WorkspaceWizardResult> ApplyAttributeAsync(MethodInfo method, object?[] args)
    {
        AttributeApplies++;
        AttributeRequest = args.OfType<WorkspaceWizardRequest>().Single();
        var result = await (Task<WorkspaceWizardResult>)Forward(method, args)!;
        AttributeApplyResult = result;
        return result;
    }

    private async Task<WorkspaceWizardResult> LookupAttributeAsync(MethodInfo method, object?[] args)
    {
        var result = await (Task<WorkspaceWizardResult>)Forward(method, args)!;
        if (ReportAttributeNotFound) result = result with { Outcome = WorkspaceWizardOutcome.NotFound };
        AttributeLookupResult = result;
        return result;
    }

    private async Task<CommandResult<WorkspaceSaveReceipt>> SaveAsync(MethodInfo method, object?[]? args)
    {
        Saves++;
        var saved = await (Task<CommandResult<WorkspaceSaveReceipt>>)Forward(method, args)!;
        if (saved.Success && LoseNextSaveReply)
        {
            LoseNextSaveReply = false;
            LostSaveReplies++;
            throw new IOException("Simulated lost training advancement save reply.");
        }
        return saved;
    }

    private object? Forward(MethodInfo method, object?[]? args)
    {
        try { return method.Invoke(Inner, args); }
        catch (TargetInvocationException error) when (error.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }

    private async Task<CommandResult<WorkspaceDocumentSnapshot>> ReadAsync(MethodInfo method, object?[]? args)
    {
        Interlocked.Increment(ref Reads);
        if (BeforeRead is not null && !await BeforeRead())
            return new(false, null, "PRIVATE training authority failure", WorkspaceOperationOutcome.Unavailable);
        return await (Task<CommandResult<WorkspaceDocumentSnapshot>>)Forward(method, args)!;
    }
}

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task CheckTrainingRecoveryAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousCulture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
            using var account = new ActualAccountFixture();
            await account.Owner.InitializeAsync();
            await using var runtime = new NativeRewardRuntime(contentRoot, governedConsequences: true,
                linkedOwners: account.Owner, accountService: account.Account);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync();
            var workspaceStore = new FileWorkspaceStore(runtime.StateDirectory);
            var original = workspaceStore.Get(runtime.Id).Value!;
            var owner = runtime.Coordinator.State.DisplayOwnerContext!.Value;
            using var backend = new TrainingRetryBackend();
            var plans = new Sr5DowntimeTrainingStore(backend);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var client = DispatchProxy.Create<IDowntimeTrainingReadClient, DowntimeTrainingReadProxy>();
            var probe = (DowntimeTrainingReadProxy)(object)client;
            probe.Inner = runtime.Client;
            typeof(RunnerSessionCoordinator).GetField("_client", flags)!.SetValue(runtime.Coordinator, client);
            typeof(CharacterOverviewPresenter).GetField("_client", flags)!.SetValue(runtime.Presenter, client);
            var page = new Sr5DowntimeCalendarWizardPage(runtime.Coordinator);
            typeof(Sr5DowntimeCalendarWizardPage).GetField("_trainingStore", flags)!.SetValue(page, plans);
            _ = new Window(new NavigationPage(page));
            T Find<T>(string id) where T : Element =>
                IssuedElements(page).OfType<T>().Single(e => e.AutomationId == "sr5-training-" + id);
            var retry = Find<Button>("retry-read");
            var status = Find<Label>("status");
            async Task Click(Button button)
            {
                Require(MinimalVisible(page).Contains(button) && button.IsEnabled,
                    "Training recovery action must be reachable and enabled: " + button.AutomationId);
                await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
            }
            void Inputs()
            {
                Require(Find<Entry>("goal").Text == "Keep this goal"
                    && Find<Entry>("start").Text == "2080-05-01" && Find<Entry>("end").Text == "2080-05-08"
                    && Find<Entry>("authority").Text == "Keep this authority"
                    && Find<Picker>("subject").SelectedIndex == 1, "Recovery changed typed training fields.");
            }
            void Refused(string message)
            {
                Require(retry.IsVisible && retry.IsEnabled && MinimalVisible(page).Contains(retry)
                    && status.Text == Sr5CareerFlowStrings.Text(message)
                    && !Find<Button>("save").IsEnabled && !Find<Button>("review").IsEnabled,
                    $"Training recovery did not explain the refusal with an inline reload: {status.Text}; "
                    + $"expected={message}, saved={runtime.Coordinator.State.SavedRevision}, "
                    + $"binding={CalendarField<Sr5DowntimeCalendarPhoneLoadResult?>(page, "_load")?.Binding?.SavedRevision}.");
                Require(SemanticProperties.GetDescription(retry) == retry.Text,
                    "Training reload has no accessible description.");
                Inputs();
            }
            void AuthorityRefused() => Refused(runtime.Coordinator.State.SavedRevision
                == CalendarField<Sr5DowntimeCalendarPhoneLoadResult>(page, "_load").Binding!.SavedRevision
                ? "Your saved training plans could not be loaded."
                : "The saved runner changed. Reload training plans before reviewing training.");
            int advances = 0;
            async Task AdvanceRunner()
            {
                var reward = await runtime.PrepareRewardAsync();
                await reward.ConfirmAsync();
                Require(workspaceStore.Get(runtime.Id).Value!.SavedRevision == original.SavedRevision + ++advances,
                    "The actual Core save did not advance this runner.");
                Require(runtime.Coordinator.State.SavedRevision == original.SavedRevision + advances,
                    "The save fixture did not refresh the selected runner's visible revision.");
            }
            async Task RaceAuthority(Button button)
            {
                var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var resume = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                probe.BeforeRead = async () =>
                {
                    probe.BeforeRead = null;
                    started.TrySetResult();
                    return await resume.Task;
                };
                Task click = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                Task? saving = null;
                try
                {
                    await started.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    long previousRevision = workspaceStore.Get(runtime.Id).Value!.SavedRevision;
                    saving = AdvanceRunner();
                    // The save's display refresh shares the read lease. Let Core commit,
                    // then release the authority read before awaiting that refresh.
                    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    while (workspaceStore.Get(runtime.Id).Value!.SavedRevision == previousRevision)
                        await Task.Delay(5, deadline.Token);
                }
                finally { probe.BeforeRead = null; resume.TrySetResult(true); }
                if (saving is not null) await saving.WaitAsync(TimeSpan.FromSeconds(45));
                await click.WaitAsync(TimeSpan.FromSeconds(45));
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                RefreshCalendar(page);
            }

            try
            {
                IssuedPageLifecycle(page, "OnAppearing");
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                Find<Entry>("goal").Text = "Keep this goal";
                Find<Entry>("start").Text = "2080-05-01";
                Find<Entry>("end").Text = "2080-05-08";
                Find<Entry>("authority").Text = "Keep this authority";
                Find<Picker>("subject").SelectedIndex = 1;

                const string unavailable = "Your saved training plans could not be loaded.";
                const string changed = "The saved runner changed. Reload training plans before reviewing training.";
                var initialLoad = CalendarField<Sr5DowntimeCalendarPhoneLoadResult>(page, "_load");
                probe.BeforeRead = () => Task.FromResult(false);
                await Click(Find<Button>("review"));
                Refused(unavailable);
                Require(backend.Writes == 0, "A failed authority read created a training review.");
                await Click(retry);
                Refused(unavailable);
                probe.BeforeRead = null;
                await Click(retry);
                Require(initialLoad.Binding == CalendarField<Sr5DowntimeCalendarPhoneLoadResult>(page, "_load").Binding
                    && backend.Writes == 0, "A transient failure changed authority or wrote training.");
                Inputs();

                // A real save completes while the retry is checking its original authority.
                backend.FailReads = true;
                await (Task)typeof(Sr5DowntimeCalendarWizardPage).GetMethod("LoadTrainingPlansAsync", flags)!
                    .Invoke(page, new object[] { CancellationToken.None })!;
                backend.FailReads = false;
                RefreshCalendar(page);
                await RaceAuthority(retry);
                AuthorityRefused();
                var savedRunner = workspaceStore.Get(runtime.Id).Value!;
                await Click(retry);
                Require(CalendarField<Sr5DowntimeCalendarPhoneLoadResult?>(page, "_load")?.Binding?.SavedRevision
                        == savedRunner.SavedRevision && backend.Writes == 0 && !retry.IsVisible,
                    $"Inline reload did not adopt this runner's new saved authority without writes: {status.Text}; "
                    + $"saved={runtime.Coordinator.State.SavedRevision}, expected={savedRunner.SavedRevision}.");
                RequireSameRewardDocument(savedRunner, workspaceStore.Get(runtime.Id).Value!);
                Inputs();

                // Training's authority reload disables Calendar review while replacing its
                // session. Completion must release that shared UI guard without another refresh.
                var calendarReview = PageButton(page, "sr5-downtime-calendar-review");
                Require(MinimalVisible(page).Contains(calendarReview) && calendarReview.IsEnabled
                    && !Find<ActivityIndicator>("action-progress").IsRunning,
                    "Successful training authority reload stranded Calendar review disabled.");
                CalendarField<Entry>(page, "_year").Text = "2078";
                CalendarField<Entry>(page, "_week").Text = "12";
                await Click(calendarReview);
                Require(CalendarField<Sr5DowntimeCalendarJournal?>(page, "_journal")
                    is { Phase: Sr5DowntimeCalendarJournalPhase.Review },
                    "Calendar review did not accept the recovered training authority.");
                await Click(PageButton(page, "sr5-downtime-calendar-edit-review"));
                Require(CalendarField<Sr5DowntimeCalendarJournal?>(page, "_journal") is null
                    && calendarReview.IsEnabled && Find<Button>("review").IsEnabled && backend.Writes == 0,
                    "Review and discard after training reload must leave both workflows usable without training writes.");
                RequireSameRewardDocument(savedRunner, workspaceStore.Get(runtime.Id).Value!);
                Inputs();

                // A save during the asynchronous ledger read must also invalidate its result.
                backend.FailReads = true;
                await (Task)typeof(Sr5DowntimeCalendarWizardPage).GetMethod("LoadTrainingPlansAsync", flags)!
                    .Invoke(page, new object[] { CancellationToken.None })!;
                backend.FailReads = false;
                RefreshCalendar(page);
                backend.PauseNextRead();
                Task reading = ui.BeginAsyncVoid(() => ((IButtonController)retry).SendClicked());
                try
                {
                    await backend.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    await AdvanceRunner();
                }
                finally { backend.ReleaseRead(); }
                await reading.WaitAsync(TimeSpan.FromSeconds(45));
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                Refused(changed);
                await Click(retry);
                Require(backend.Writes == 0 && !retry.IsVisible, "A late ledger read granted stale authority or wrote a plan.");
                Inputs();

                // Saving an existing review against an advanced runner needs an explicit cancellation.
                await Click(Find<Button>("review"));
                var review = plans.Read(owner.Owner.NormalizedValue, runtime.Id.Value).Single();
                int writes = backend.Writes;
                await RaceAuthority(Find<Button>("save"));
                AuthorityRefused();
                await Click(retry);
                Require(!Find<Button>("save").IsEnabled && Find<Button>("cancel").IsEnabled
                    && status.Text == Sr5CareerFlowStrings.Text("The saved runner changed. Cancel this review and review a new plan.")
                    && plans.Read(owner.Owner.NormalizedValue, runtime.Id.Value).Single() == review
                    && backend.Writes == writes, "Reload discarded or confirmed a stale training review.");
                await backend.RequireOffUiAsync(() => Click(Find<Button>("cancel")), "Cancel stale review",
                    minimumReads: 2, expectedWrites: 1);
                Inputs();
                await Click(Find<Button>("review"));
                Require(plans.Read(owner.Owner.NormalizedValue, runtime.Id.Value).Single(p => p.Phase == Sr5TrainingPlanPhase.Review)
                    .Binding.SavedRevision == runtime.Coordinator.State.SavedRevision, "A new review used the old saved revision.");
                await Click(Find<Button>("cancel"));

                // A retained Calendar review remains fenced; training reload cannot discard or dispatch it.
                CalendarField<Entry>(page, "_year").Text = "2078";
                CalendarField<Entry>(page, "_week").Text = "12";
                await InvokePageActionAsync(page, "ReviewAsync");
                var journal = CalendarField<Sr5DowntimeCalendarJournal>(page, "_journal");
                await AdvanceRunner();
                RefreshCalendar(page);
                writes = backend.Writes;
                savedRunner = workspaceStore.Get(runtime.Id).Value!;
                int retainedReads = backend.Reads;
                await Click(retry);
                Require(backend.Reads == retainedReads && !Find<Button>("review").IsEnabled
                    && !Find<Button>("cancel").IsEnabled && !Find<Button>("save").IsEnabled,
                    "A retained calendar action must block training reads and edits after a runner change.");
                Require(CalendarField<Sr5DowntimeCalendarJournal>(page, "_journal") == journal
                    && backend.Writes == writes && !Find<Button>("save").IsEnabled
                    && status.Text == Sr5CareerFlowStrings.Text("A retained calendar action needs recovery. Reopen Downtime to check its status."),
                    "Training reload crossed a retained Calendar fence.");
                RequireSameRewardDocument(savedRunner, workspaceStore.Get(runtime.Id).Value!);
                Console.WriteLine("PASS training recovery: transient authority failure, revision changes during authority/ledger reads and save, latest inline reload releases Calendar review, preserved inputs, explicit stale review cancellation, retained Calendar fence.");
            }
            finally
            {
                backend.ReleaseRead();
                IssuedPageLifecycle(page, "OnDisappearing");
                CultureInfo.CurrentUICulture = previousCulture;
            }
        });
        await CheckTrainingCalendarReturnAsync(contentRoot);
        await CheckTrainingSkillGroupHandoffAsync(contentRoot);
        await CheckSavedTrainingSkillGroupAsync(contentRoot);
        await CheckTrainingScreenAfterRunnerSwitchAsync(contentRoot);
    }

    // Real saved character, installed rule sources and production presenters; recreation is
    // of pages and stores in this harness, not evidence of native process death.
    private static async Task CheckSavedTrainingSkillGroupAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var account = new ActualAccountFixture();
            await account.Owner.InitializeAsync();
            await using var runtime = new NativeRewardRuntime(contentRoot, governedConsequences: true,
                linkedOwners: account.Owner, accountService: account.Account,
                careerSkillGroups: true);
            await runtime.Coordinator.InitializeAsync();
            // Use the saved group schema and every canonical Close Combat member so
            // the owner-bound Core service can quote the saved source directly.
            await runtime.LoadRunnerAsync("""
                <character><name>Saved group training fixture</name><gameedition>SR5</gameedition>
                <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
                <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                <created>True</created><magenabled>False</magenabled><resenabled>False</resenabled><adept>False</adept><magician>False</magician>
                <newskills><skills>
                <skill><guid>93c1cf65-c6cb-4bb3-85fa-bdd7863c8b32</guid><suid>48763fa5-4b89-48c7-80ff-d0a2761de4c0</suid>
                <name>Blades</name><skillcategory>Combat Active</skillcategory><isknowledge>False</isknowledge><base>0</base><karma>0</karma><specs/></skill>
                <skill><guid>b033ae82-c149-491f-a033-5f8d166119d5</guid><suid>cd9f6bf7-fa48-464b-9a8f-c7ce26713a72</suid>
                <name>Clubs</name><skillcategory>Combat Active</skillcategory><isknowledge>False</isknowledge><base>0</base><karma>0</karma><specs/></skill>
                <skill><guid>451d5b66-c11f-4854-b3bc-b2f6d5ab431a</guid><suid>4fcd40cb-4b02-4b7e-afcb-f44d46cd5706</suid>
                <name>Unarmed Combat</name><skillcategory>Combat Active</skillcategory><isknowledge>False</isknowledge><base>0</base><karma>0</karma><specs/></skill>
                </skills><knoskills/><groups><group>
                <id>e4f3fa84-7353-4f2e-b201-c20991b89565</id><name>Close Combat</name>
                <base>2</base><karma>1</karma><isbroken>False</isbroken>
                </group></groups></newskills>
                <attributes><attribute><name>BOD</name><base>1</base><karma>0</karma><metatypemin>1</metatypemin>
                <metatypemax>6</metatypemax><metatypeaugmax>9</metatypeaugmax><totalvalue>2</totalvalue></attribute></attributes>
                <karma>40</karma><nuyen>1000</nuyen><improvements/><contacts/><expenses/></character>
                """);
            var groupId = Guid.Parse("e4f3fa84-7353-4f2e-b201-c20991b89565");
            var owner = runtime.Coordinator.State.DisplayOwnerContext!.Value;
            var documents = new FileWorkspaceStore(runtime.StateDirectory);
            var original = documents.Get(runtime.Id).Value!;
            var plans = Sr5DowntimeTrainingStore.CreateDefault(runtime.StateDirectory);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            Sr5DowntimeCalendarWizardPage calendar = null!;
            NavigationPage navigation = null!;
            Sr5DowntimeTrainingCompletionPage? completion = null;
            T Find<T>(Element root, string id) where T : Element => IssuedElements(root).OfType<T>()
                .Single(e => e.AutomationId == id);
            T Training<T>(string id) where T : Element => Find<T>(calendar, "sr5-training-" + id);
            T Completion<T>(string id) where T : Element => Find<T>(completion!, "sr5-training-completion-" + id);
            T CompletionField<T>(string name) => (T)typeof(Sr5DowntimeTrainingCompletionPage)
                .GetField(name, flags)!.GetValue(completion)!;
            Sr5DowntimeTrainingPlan Read() => plans.Read(owner.Owner.NormalizedValue, runtime.Id.Value).Single();
            async Task Drain() => await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
            async Task Click(NativePageBase page, Button button)
            {
                Require(MinimalVisible(page).Contains(button) && button.IsEnabled,
                    "Saved group training action is unavailable: " + button.AutomationId);
                // Ordinary enabled clicks must enter the real async-void handler.
                await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                await Drain();
            }
            async Task RecreateCalendar()
            {
                if (calendar is not null) IssuedPageLifecycle(calendar, "OnDisappearing");
                plans = Sr5DowntimeTrainingStore.CreateDefault(runtime.StateDirectory);
                calendar = new Sr5DowntimeCalendarWizardPage(runtime.Coordinator);
                typeof(Sr5DowntimeCalendarWizardPage).GetField("_trainingStore", flags)!.SetValue(calendar, plans);
                navigation = new NavigationPage(calendar);
                _ = new Window(navigation);
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(calendar, "OnAppearing"));
                await Drain();
            }
            async Task OpenCompletion()
            {
                await Click(calendar, Training<Button>("complete-" + Read().OperationId.ToString("D")));
                IssuedPageLifecycle(calendar, "OnDisappearing");
                completion = navigation.CurrentPage as Sr5DowntimeTrainingCompletionPage;
                Require(completion is not null, "The saved group plan did not open its completion page.");
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(completion!, "OnAppearing"));
                await Drain();
            }
            async Task LeaveCompletion()
            {
                IssuedPageLifecycle(completion!, "OnDisappearing");
                await navigation.PopAsync();
                completion = null;
                await RecreateCalendar();
            }
            async Task Review()
            {
                var editor = CompletionField<CareerSkillGroupAdvanceEditorState>("_groupEditor");
                Require(editor is not null, "The real saved source did not load a skill-group editor.");
                var quote = editor.SkillGroups.Single(q => q.Identity.InternalId == groupId);
                Require(quote.CanAdvance && quote.GroupRating == 3 && quote.AvailableKarma == 40
                    && quote.KarmaCost > 0 && quote.KarmaCost <= quote.AvailableKarma,
                    "Core must verify the exact saved Career group and affordable cost: " + quote.Blocker);
                var picker = Completion<Picker>("group");
                Require(picker.SelectedIndex == -1, "A saved plan must not infer its group from the goal text.");
                picker.SelectedIndex = Enumerable.Range(0, picker.Items.Count).Single(i =>
                    picker.Items[i].Contains(groupId.ToString("D"), StringComparison.Ordinal));
                Completion<Entry>("date").Text = "2080-01-08";
                Completion<Entry>("gm").Text = "GM approved completion";
                await Click(completion!, Completion<Button>("review"));
                var linked = Read();
                Require(linked.SkillGroupAdvancement is { Receipt: null } link && linked.IsExact()
                    && link.Checkpoint.Draft.Quote.Identity.InternalId == groupId
                    && link.Checkpoint.Draft.OwnerId == runtime.Coordinator.CreateSkillGroupCheckpointOwnerAuthority().CurrentOwnerId
                    && link.Checkpoint.TryResume(editor, out _, out _),
                    "The normal owner-bound review did not retain the exact Core group quote.");
            }
            async Task LateCallbacks(Button[] buttons, Sr5DowntimeTrainingPlan expected)
            {
                var document = documents.Get(runtime.Id).Value!;
                var currentPage = navigation.CurrentPage;
                var stack = navigation.Navigation.NavigationStack.ToArray();
                void Unchanged(string delivery, Button button)
                {
                    Require(Read().Digest == expected.Digest,
                        delivery + " changed the saved group plan or its new review: " + button.AutomationId);
                    RequireSameRewardDocument(document, documents.Get(runtime.Id).Value!);
                    Require(ReferenceEquals(navigation.CurrentPage, currentPage)
                        && navigation.Navigation.NavigationStack.SequenceEqual(stack),
                        delivery + " changed training navigation: " + button.AutomationId);
                }
                foreach (var button in buttons)
                {
                    Require(!MinimalVisible(currentPage).Contains(button) || !button.IsEnabled,
                        "SETUP: retained training action is still available in the current UI: " + button.AutomationId);
                    if (!button.IsEnabled)
                    {
                        int started = ui.AsyncVoidStarts;
                        ((IButtonController)button).SendClicked();
                        Require(ui.AsyncVoidStarts == started,
                            "Ordinary disabled training click entered a callback: " + button.AutomationId);
                    }
                    else
                    {
                        // Hidden or detached enabled controls can still dispatch a
                        // managed click; the page's appearance/visibility guard denies it.
                        await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                    }
                    await Drain();
                    Unchanged("Ordinary stale click", button);

                    // Exercise the same registered handler even when MAUI suppresses
                    // SendClicked. Never re-enable the control or call Apply/Cancel directly.
                    await ui.BeginAsyncVoid(() => RewardPropagateClick(button));
                    await Drain();
                    Unchanged("Retained Clicked callback", button);
                }
            }
            try
            {
                await RecreateCalendar();
                Training<Picker>("subject").SelectedIndex = (int)Sr5TrainingSubject.SkillGroup;
                Training<Entry>("goal").Text = "Close Combat";
                Training<Entry>("start").Text = "2080-01-01";
                Training<Entry>("end").Text = "2080-01-08";
                Training<Entry>("authority").Text = "GM approved schedule";
                await Click(calendar, Training<Button>("review"));
                await Click(calendar, Training<Button>("save"));
                var plan = Read();
                Require(plan.Phase == Sr5TrainingPlanPhase.Planned && plan.SkillGroupAdvancement is null,
                    "The fixture must exercise a saved plan, not an unsaved scheduling review.");
                await OpenCompletion();
                await Review();
                var linked = Read();
                var firstActions = new[] { Completion<Button>("apply"), Completion<Button>("cancel") };
                await LeaveCompletion();
                await LateCallbacks(firstActions, linked);
                await OpenCompletion();
                await Click(completion!, Completion<Button>("recover"));
                Require(Read().Digest == linked.Digest && Completion<Button>("apply").IsEnabled
                    && CompletionField<Sr5CareerSkillGroupCheckpointStore>("_groupCheckpoints")
                        .TryRead(out var retained, out _)
                    && JsonSerializer.Serialize(retained) == JsonSerializer.Serialize(linked.SkillGroupAdvancement!.Checkpoint),
                    "Recreation did not restore the unchanged group review from its real retained source.");
                var cancelledActions = new[] { Completion<Button>("apply"), Completion<Button>("cancel") };
                await Click(completion!, Completion<Button>("cancel"));
                Require(Read().Digest == plan.Digest
                    && !CompletionField<Sr5CareerSkillGroupCheckpointStore>("_groupCheckpoints").TryRead(out _, out _),
                    "Cancellation must preserve the saved plan and retire only its original review.");
                await LateCallbacks(cancelledActions, plan);
                RequireSameRewardDocument(original, documents.Get(runtime.Id).Value!);
                await LeaveCompletion();
                await OpenCompletion();
                Require(Read().Digest == plan.Digest && !Completion<Button>("apply").IsVisible
                    && !Completion<Button>("cancel").IsVisible
                    && CompletionField<Sr5CareerWizardBinding>("_binding") == plan.Binding,
                    "Reopening the cancelled plan changed its source or silently recreated advancement.");
                await LateCallbacks(cancelledActions, plan);
                await Review();
                var retry = Read();
                Require(retry.SkillGroupAdvancement!.Checkpoint.Draft.Plan.TransactionId
                        != linked.SkillGroupAdvancement!.Checkpoint.Draft.Plan.TransactionId
                    && retry.SkillGroupAdvancement.Binding == linked.SkillGroupAdvancement.Binding
                    && JsonSerializer.Serialize(retry.SkillGroupAdvancement.Checkpoint.Draft.Quote)
                        == JsonSerializer.Serialize(linked.SkillGroupAdvancement.Checkpoint.Draft.Quote),
                    "Explicit retry must use the same verified group/source with a new Career operation.");
                await LateCallbacks(cancelledActions, retry);
                RequireSameRewardDocument(original, documents.Get(runtime.Id).Value!);
                await Click(completion!, Completion<Button>("apply"));
                var applied = Read();
                var saved = documents.Get(runtime.Id).Value!;
                Require(applied.IsExact() && applied.SkillGroupAdvancement is { Receipt: not null } purchased
                    && purchased.Checkpoint.Draft.Plan.TransactionId == retry.SkillGroupAdvancement.Checkpoint.Draft.Plan.TransactionId
                    && purchased.Receipt.GroupRatingBefore == purchased.Checkpoint.Draft.Quote.GroupRating
                    && purchased.Receipt.GroupRatingAfter == purchased.Checkpoint.Draft.Quote.TargetGroupRating
                    && saved.ContentRevision == original.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision,
                    "Explicit owner-bound retry did not save exactly its new group operation and receipt.");
                var after = await new RunnerSessionSr5CareerSkillGroupPresenter(runtime.Coordinator).LoadSkillGroupsAsync(default);
                var advanced = after!.SkillGroups.Single(q => q.Identity.InternalId == groupId);
                Require(advanced.GroupRating == retry.SkillGroupAdvancement.Checkpoint.Draft.Quote.TargetGroupRating
                    && advanced.AvailableKarma == retry.SkillGroupAdvancement.Checkpoint.Draft.Plan.SavedCharacterKarma,
                    "The saved group identity, rating or Core Karma result differs from the explicit retry.");
                await LateCallbacks(firstActions.Concat(cancelledActions).ToArray(), applied);
                await Click(completion!, Completion<Button>("recover"));
                Require(Read().Digest == applied.Digest, "Receipt recovery replaced the saved group operation.");
                RequireSameRewardDocument(saved, documents.Get(runtime.Id).Value!);
                Console.WriteLine("PASS saved group training: real source and owner-bound review, recreation, cancellation, late callbacks, explicit retry saved once with exact SkillGroup identity.");
            }
            finally
            {
                if (completion is not null) IssuedPageLifecycle(completion, "OnDisappearing");
                if (calendar is not null) IssuedPageLifecycle(calendar, "OnDisappearing");
            }
        });
    }

    private sealed class TrainingGroupHandoffBackend : ISr5CareerCommandJournalBackend, ISr5CareerCheckpointBackend
    {
        internal string Payload = string.Empty;
        internal bool FailNextWrite, LoseNextWriteResponse, FailNextRemove;
        internal Action? BeforeNextWrite;
        public string Read() => Payload;
        public void Remove()
        {
            if (FailNextRemove)
            {
                FailNextRemove = false;
                throw new IOException("Simulated handoff delete failure.");
            }
            Payload = string.Empty;
        }
        public void Write(string payload)
        {
            var before = BeforeNextWrite;
            BeforeNextWrite = null;
            before?.Invoke();
            if (FailNextWrite)
            {
                FailNextWrite = false;
                throw new IOException("Simulated handoff write failure.");
            }
            Payload = payload;
            if (LoseNextWriteResponse)
            {
                LoseNextWriteResponse = false;
                throw new IOException("Simulated lost handoff write response.");
            }
        }
    }

    private sealed class TrainingGroupHandoffPresenter(RunnerSessionCoordinator coordinator,
        CareerSkillGroupAdvanceEditorState editor) : ISr5CareerSkillGroupPresenter
    {
        internal int Advances, Lookups;
        internal Func<CancellationToken, Task<CharacterCareerSkillGroupAdvanceResult?>>? Lookup;
        internal CharacterCareerSkillGroupAdvanceCommand? LastLookup;
        public Sr5CareerRunnerBinding Binding => new RunnerSessionSr5CareerSkillGroupPresenter(coordinator).Binding;
        public Task<CareerSkillGroupAdvanceEditorState?> LoadSkillGroupsAsync(CancellationToken token)
            => Task.FromResult<CareerSkillGroupAdvanceEditorState?>(editor);
        public Task<CharacterCareerSkillGroupAdvanceResult?> AdvanceAsync(CharacterCareerSkillGroupAdvanceCommand command,
            CancellationToken token)
        {
            Advances++;
            throw new InvalidOperationException("Recovery must never submit a skill-group advancement.");
        }
        public Task<CharacterCareerSkillGroupAdvanceResult?> LookupAsync(CharacterCareerSkillGroupAdvanceCommand command,
            CancellationToken token)
        {
            Lookups++;
            LastLookup = command;
            return Lookup?.Invoke(token) ?? Task.FromResult<CharacterCareerSkillGroupAdvanceResult?>(null);
        }
    }

    // Failure injection and page/store recreation; this is not native process-death evidence.
    private static async Task CheckTrainingSkillGroupHandoffAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var account = new ActualAccountFixture();
            await account.Owner.InitializeAsync();
            await using var runtime = new NativeRewardRuntime(contentRoot, governedConsequences: true,
                linkedOwners: account.Owner, accountService: account.Account);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync();
            var coordinator = runtime.Coordinator;
            var owner = coordinator.State.DisplayOwnerContext!.Value.Owner.NormalizedValue;
            var binding = (await new RunnerSessionSr5DowntimeCalendarAuthority(coordinator).LoadAsync(default)).Binding!;
            var documents = new FileWorkspaceStore(runtime.StateDirectory);
            var original = documents.Get(runtime.Id).Value!;
            var input = new CharacterCareerSkillGroupAdvanceInput(new(Guid.NewGuid()), Created: true,
                RulesetId: "sr5", TargetOwnedByCharacter: true, MemberProjectionIsExact: true,
                Name: "Close Combat", BasePoints: 2, KarmaPoints: 1, RatingMaximum: 6, AvailableKarma: 40,
                Disabled: false, Broken: false, Settings: new(5, 5),
                Members: [new(Guid.NewGuid(), 3, true, "Physical Active"), new(Guid.NewGuid(), 3, true, "Physical Active")],
                Modifiers: [], RawSourceState: "<skills />", RawRuleState: "<settings />");
            Require(CharacterCareerSkillGroupAdvanceRules.TryCreateQuote(input, out var quote) && quote.CanAdvance,
                "SETUP: Core must supply an exact skill-group quote.");
            var editor = new CareerSkillGroupAdvanceEditorState(runtime.Id, binding.WorkspaceRevision, [quote], 0);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var pageType = typeof(Sr5DowntimeTrainingCompletionPage);

            foreach (string failure in new[] { "checkpoint", "link-before", "link-after", "review", "pending", "leave-during-lookup", "missing", "different",
                "cancel-marker", "cancel-before", "cancel-after", "cancel-delete" })
            {
                var planBackend = new TrainingGroupHandoffBackend();
                var checkpointBackend = new TrainingGroupHandoffBackend();
                var mutationBackend = new TrainingGroupHandoffBackend();
                var plans = new Sr5DowntimeTrainingStore(planBackend);
                var plan = plans.Confirm(plans.Review(owner, binding, Sr5TrainingSubject.SkillGroup,
                    "Group handoff", new DateOnly(2080, 1, 1), new DateOnly(2080, 1, 8), "GM approved schedule"), owner, binding);
                var groupOwner = coordinator.CreateSkillGroupCheckpointOwnerAuthority();
                var presenter = new TrainingGroupHandoffPresenter(coordinator, editor);
                Sr5DowntimeTrainingCompletionPage? page = null;
                Sr5CareerSkillGroupCheckpointStore groups = null!;
                Sr5DowntimeTrainingPlan ReadPlan() => plans.Read(owner, runtime.Id.Value).Single();
                T Find<T>(string id) where T : Element => IssuedElements(page!).OfType<T>()
                    .Single(e => e.AutomationId == "sr5-training-completion-" + id);
                async Task Click(string id)
                {
                    var button = Find<Button>(id);
                    Require(button.IsEnabled && MinimalVisible(page!).Contains(button), "Handoff action is unavailable: " + id);
                    await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                }
                async Task Open()
                {
                    if (page is not null) IssuedPageLifecycle(page, "OnDisappearing");
                    plans = new Sr5DowntimeTrainingStore(planBackend);
                    page = new Sr5DowntimeTrainingCompletionPage(coordinator, plans, ReadPlan());
                    _ = new Window(new NavigationPage(page));
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                    // Use a coherent synthetic quote and a read-only presenter, with the
                    // production training authority and the actual account's owner lease.
                    pageType.GetField("_groupOwner", flags)!.SetValue(page, groupOwner);
                    pageType.GetField("_groupEditor", flags)!.SetValue(page, editor);
                    pageType.GetField("_binding", flags)!.SetValue(page, binding);
                    var authority = (ISr5CareerSkillGroupCheckpointAuthority)pageType
                        .GetMethod("CreateSkillGroupCheckpointAuthority", flags)!.Invoke(page, [presenter])!;
                    groups = new(checkpointBackend, authority, new Sr5CareerMutationOwnerStore(mutationBackend));
                    pageType.GetField("_groupCheckpoints", flags)!.SetValue(page, groups);
                    pageType.GetField("_groupCareer", flags)!.SetValue(page, new Sr5CareerSkillGroupCoordinator(presenter, authority));
                    Find<Picker>("group").ItemsSource = new[] { quote.Name };
                    Find<Picker>("group").SelectedIndex = 0;
                    Find<Entry>("date").Text = "2080-01-08";
                    Find<Entry>("gm").Text = "GM approved completion";
                    pageType.GetMethod("Refresh", flags)!.Invoke(page, null);
                }

                try
                {
                    await Open();
                    checkpointBackend.FailNextWrite = failure == "checkpoint";
                    planBackend.FailNextWrite = failure == "link-before";
                    planBackend.LoseNextWriteResponse = failure == "link-after";
                    bool linkedAfterCheckpoint = false;
                    planBackend.BeforeNextWrite = () => linkedAfterCheckpoint = groups.TryRead(out var saved, out _)
                        && saved.Phase == Sr5CareerCheckpointPhase.Reviewed && saved.Draft.OwnerId == groupOwner.CurrentOwnerId;
                    await Click("review");
                    if (failure == "checkpoint")
                    {
                        Require(ReadPlan().Digest == plan.Digest && checkpointBackend.Payload.Length == 0
                            && !linkedAfterCheckpoint, "A failed checkpoint write linked or changed the training plan.");
                        await Open();
                        await Click("review");
                    }
                    Require(linkedAfterCheckpoint && groups.TryRead(out _, out _),
                        "Training linked before its exact ordinary checkpoint was durable.");
                    Require(groups.TryRead(out var reviewed, out var blocker), blocker);
                    string reviewPayload = checkpointBackend.Payload;
                    await Open();
                    Require(checkpointBackend.Payload == reviewPayload && presenter.Advances == 0,
                        "Reopening replaced the original review or resent its advancement.");
                    if (failure == "link-before")
                    {
                        Require(ReadPlan().Digest == plan.Digest && reviewed.TryResume(editor, out _, out _),
                            "An interrupted link stranded or changed the ordinary Career review.");
                        await Click("review");
                        Require(checkpointBackend.Payload == reviewPayload && ReadPlan().Digest == plan.Digest,
                            "Another review replaced the unlinked ordinary Career operation.");
                        Require(groups.TryDeleteReviewed(Sr5CareerSkillGroupCheckpointCas.From(reviewed), out blocker), blocker);
                        continue;
                    }
                    var linked = ReadPlan();
                    Require(linked.SkillGroupAdvancement is { Receipt: null } link
                        && JsonSerializer.Serialize(link.Checkpoint) == reviewPayload,
                        "The plan did not retain the exact durable owner, operation and review.");
                    if (failure is "pending" or "leave-during-lookup")
                        Require(groups.TryBeginApply(Sr5CareerSkillGroupCheckpointCas.From(reviewed), out _, out blocker), blocker);
                    if (failure is "missing" or "different")
                    {
                        // Model an older linked plan with no matching checkpoint, without
                        // deleting the retained checkpoint from the preceding fixture.
                        checkpointBackend = new TrainingGroupHandoffBackend();
                        if (failure == "different")
                        {
                            Require(Sr5CareerSkillGroupDraft.TryCreate(editor, quote, groupOwner.CurrentOwnerId, Guid.NewGuid(),
                                new DateTime(2080, 1, 8), out var other, out blocker), blocker);
                            checkpointBackend.Payload = JsonSerializer.Serialize(Sr5CareerSkillGroupCheckpoint.FromDraft(other));
                        }
                    }
                    string retainedCheckpoint = checkpointBackend.Payload, retainedMutation = mutationBackend.Payload;
                    await Open();
                    if (failure == "leave-during-lookup")
                    {
                        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
                        var release = new TaskCompletionSource<CharacterCareerSkillGroupAdvanceResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
                        presenter.Lookup = token =>
                        {
                            started.TrySetResult(token);
                            return release.Task; // Simulate a provider returning after cancellation.
                        };
                        var status = Find<Label>("status");
                        var check = Click("recover");
                        CancellationToken lookup;
                        try
                        {
                            lookup = await started.Task.WaitAsync(TimeSpan.FromSeconds(15));
                            Require(!lookup.IsCancellationRequested, "The active recovery was cancelled prematurely.");
                            IssuedPageLifecycle(page!, "OnDisappearing");
                            status.Text = "Retired recovery";
                        }
                        finally { release.TrySetResult(null); }
                        await check.WaitAsync(TimeSpan.FromSeconds(45));
                        Require(lookup.IsCancellationRequested && status.Text == "Retired recovery"
                            && ReadPlan().Digest == linked.Digest && checkpointBackend.Payload == retainedCheckpoint
                            && mutationBackend.Payload == retainedMutation && presenter.Lookups == 1 && presenter.Advances == 0,
                            "A late group lookup published a result, retired a checkpoint or repeated an advancement.");
                        page = null; // Already disappeared while the lookup was pending.
                        Console.WriteLine("PASS retired skill-group recovery: ignored a late reply and preserved the original operation.");
                        continue;
                    }
                    await Click("recover");
                    Require(ReadPlan().Digest == linked.Digest && checkpointBackend.Payload == retainedCheckpoint
                        && mutationBackend.Payload == retainedMutation && presenter.Advances == 0,
                        "Recovery replaced an operation, changed its ownership or resent advancement.");
                    if (failure is "pending" or "missing" or "different")
                    {
                        Require(!Find<Button>("apply").IsEnabled, "An unresolved operation became available for apply.");
                        await Click("cancel");
                        Require(ReadPlan().Digest == linked.Digest && checkpointBackend.Payload == retainedCheckpoint
                            && mutationBackend.Payload == retainedMutation && presenter.Advances == 0,
                            "An absent receipt permitted cancellation or cleared the pending owner.");
                        if (failure == "pending")
                            Require(presenter.Lookups == 2 && JsonSerializer.Serialize(presenter.LastLookup)
                                == JsonSerializer.Serialize(reviewed.Draft.ToCommand()), "Recovery queried another operation.");
                    }
                    else
                    {
                        Require(Find<Button>("apply").IsEnabled && presenter.Lookups == 0,
                            "An ordinary review lost confirmation or queried an unsubmitted operation.");
                        checkpointBackend.FailNextWrite = failure == "cancel-marker";
                        checkpointBackend.FailNextRemove = failure == "cancel-delete";
                        planBackend.FailNextWrite = failure == "cancel-before";
                        planBackend.LoseNextWriteResponse = failure == "cancel-after";
                        bool cancelledBeforeUnlink = false;
                        planBackend.BeforeNextWrite = () => cancelledBeforeUnlink = groups.TryRead(out var saved, out _)
                            && saved.TrainingCancellationPlanId == plan.OperationId
                            && !saved.TryResume(editor, out _, out _);
                        await Click("cancel");
                        if (failure == "cancel-marker")
                        {
                            Require(!cancelledBeforeUnlink && ReadPlan().Digest == linked.Digest
                                && checkpointBackend.Payload == reviewPayload && mutationBackend.Payload == retainedMutation,
                                "A failed cancellation receipt write unlinked or removed the actionable review.");
                            await Open();
                            await Click("recover");
                            await Click("cancel");
                        }
                        else if (failure is "cancel-before" or "cancel-after" or "cancel-delete")
                        {
                            Require(cancelledBeforeUnlink && ReadPlan().Digest == (failure == "cancel-before" ? linked.Digest : plan.Digest)
                                && groups.TryRead(out var cancelled, out blocker)
                                && cancelled.TrainingCancellationPlanId == plan.OperationId
                                && cancelled.Draft.Plan.TransactionId == reviewed.Draft.Plan.TransactionId
                                && cancelled.Version == reviewed.Version + 1
                                && !cancelled.TryResume(editor, out _, out _),
                                "An interrupted cancellation lost its exact terminal checkpoint or changed the wrong plan.");
                            string cancellationPayload = checkpointBackend.Payload;
                            Require(groups.TryRead(out var terminal, out blocker), blocker);
                            var terminalCas = Sr5CareerSkillGroupCheckpointCas.From(terminal);
                            bool unlinkedAnotherPlan = false;
                            Require(!groups.TryBeginApply(Sr5CareerSkillGroupCheckpointCas.From(reviewed), out _, out _)
                                && !groups.TryBeginApply(terminalCas, out _, out _)
                                && !groups.TryDeleteReviewed(terminalCas, out _)
                                && !groups.TryCancelTrainingReview(terminalCas, Guid.NewGuid(), () => unlinkedAnotherPlan = true, out _)
                                && !unlinkedAnotherPlan && checkpointBackend.Payload == cancellationPayload
                                && mutationBackend.Payload == retainedMutation && presenter.Advances == 0 && presenter.Lookups == 0,
                                "A cancelled review could apply, disappear, or authorize another plan's unlink.");
                            await Open();
                            if (failure == "cancel-before")
                                await Click("recover");
                            else
                            {
                                // The unlink committed. A fresh explicit review can retire
                                // its terminal receipt, but must never revive the old action.
                                await Click("review");
                                Require(groups.TryRead(out var next, out blocker)
                                    && next.TrainingCancellationPlanId is null && next.TryResume(editor, out _, out _)
                                    && next.Draft.Plan.TransactionId != reviewed.Draft.Plan.TransactionId,
                                    "Reopening an unlinked cancellation revived the cancelled advancement.");
                                await Click("cancel");
                            }
                        }
                        Require(cancelledBeforeUnlink, "Training unlinked before its cancellation receipt was durable.");
                        Require(ReadPlan().Digest == plan.Digest && checkpointBackend.Payload.Length == 0
                            && mutationBackend.Payload.Length == 0 && presenter.Advances == 0 && presenter.Lookups == 0,
                            "The original owner could not cancel the retained review without changing the plan.");
                    }
                }
                finally
                {
                    if (page is not null) IssuedPageLifecycle(page, "OnDisappearing");
                    RequireSameRewardDocument(original, documents.Get(runtime.Id).Value!);
                }
            }
        });
    }

    private static async Task CheckTrainingCalendarReturnAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousCulture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
            using var account = new ActualAccountFixture();
            await account.Owner.InitializeAsync();
            await using var runtime = new NativeRewardRuntime(contentRoot, governedConsequences: true,
                linkedOwners: account.Owner, accountService: account.Account);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync("""
                <character><name>Calendar return fixture</name><gameedition>SR5</gameedition>
                <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
                <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                <created>True</created><magenabled>False</magenabled><resenabled>False</resenabled><adept>False</adept><magician>False</magician>
                <newskills><skills/><knoskills/></newskills>
                <attributes><attribute><name>BOD</name><base>1</base><karma>0</karma><metatypemin>1</metatypemin>
                <metatypemax>6</metatypemax><metatypeaugmax>9</metatypeaugmax><totalvalue>2</totalvalue></attribute></attributes>
                <karma>30</karma><nuyen>1000</nuyen><improvements/><contacts/><expenses/></character>
                """);
            var owner = runtime.Coordinator.State.DisplayOwnerContext!.Value;
            var workspaceStore = new FileWorkspaceStore(runtime.StateDirectory);
            var original = workspaceStore.Get(runtime.Id).Value!;
            using var backend = new TrainingRetryBackend();
            var plans = new Sr5DowntimeTrainingStore(backend);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var client = DispatchProxy.Create<IDowntimeTrainingReadClient, DowntimeTrainingReadProxy>();
            var probe = (DowntimeTrainingReadProxy)(object)client;
            probe.Inner = runtime.Client;
            typeof(RunnerSessionCoordinator).GetField("_client", flags)!.SetValue(runtime.Coordinator, client);
            typeof(CharacterOverviewPresenter).GetField("_client", flags)!.SetValue(runtime.Presenter, client);
            var page = new Sr5DowntimeCalendarWizardPage(runtime.Coordinator);
            typeof(Sr5DowntimeCalendarWizardPage).GetField("_trainingStore", flags)!.SetValue(page, plans);
            var navigation = new NavigationPage(page);
            _ = new Window(navigation);
            Sr5DowntimeTrainingCompletionPage? completion = null;
            Button? calendarCompletion = null;

            T Find<T>(Element root, string id) where T : Element =>
                IssuedElements(root).OfType<T>().Single(e => e.AutomationId == id);
            T Training<T>(string id) where T : Element => Find<T>(page, "sr5-training-" + id);
            T Completion<T>(string id) where T : Element => Find<T>(completion!, "sr5-training-completion-" + id);
            Sr5DowntimeTrainingPlan Read(Guid id) =>
                plans.Read(owner.Owner.NormalizedValue, runtime.Id.Value).Single(p => p.OperationId == id);
            async Task Click(NativePageBase root, Button button)
            {
                Require(MinimalVisible(root).Contains(button) && button.IsEnabled,
                    "Calendar return action must be reachable and enabled: " + button.AutomationId);
                await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
            }
            async Task RequireLateCalendarCompletionIgnored()
            {
                Require(calendarCompletion is not null, "Retain the issued Calendar completion control before departure.");
                var stack = navigation.Navigation.NavigationStack.ToArray();
                var current = navigation.CurrentPage;
                bool refreshPending = CalendarField<bool>(page, "_trainingRefreshPending");
                bool returning = CalendarField<bool>(page, "_returningFromDowntimeAction");
                int reads = probe.Reads, localReads = backend.Reads, writes = backend.Writes;
                await ui.BeginAsyncVoid(() => ((IButtonController)calendarCompletion!).SendClicked());
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                Require(navigation.CurrentPage == current && stack.SequenceEqual(navigation.Navigation.NavigationStack),
                    "A late Calendar completion tap pushed another Training page.");
                Require(CalendarField<bool>(page, "_trainingRefreshPending") == refreshPending
                    && CalendarField<bool>(page, "_returningFromDowntimeAction") == returning,
                    "A late Calendar completion tap changed the return refresh state.");
                Require(probe.Reads == reads && backend.Reads == localReads && backend.Writes == writes,
                    "A late Calendar completion tap replayed Calendar or training work.");
            }
            void KeepInputs()
            {
                Training<Picker>("subject").SelectedIndex = 4;
                Training<Entry>("goal").Text = "Keep next goal";
                Training<Entry>("start").Text = "2080-05-01";
                Training<Entry>("end").Text = "2080-05-08";
                Training<Entry>("authority").Text = "Keep next authority";
                Find<Entry>(page, "sr5-downtime-calendar-year").Text = "2082";
                Find<Entry>(page, "sr5-downtime-calendar-iso-week").Text = "15";
            }
            void RequireInputs()
            {
                Require(Training<Picker>("subject").SelectedIndex == 4
                    && Training<Entry>("goal").Text == "Keep next goal"
                    && Training<Entry>("start").Text == "2080-05-01"
                    && Training<Entry>("end").Text == "2080-05-08"
                    && Training<Entry>("authority").Text == "Keep next authority"
                    && Find<Entry>(page, "sr5-downtime-calendar-year").Text == "2082"
                    && Find<Entry>(page, "sr5-downtime-calendar-iso-week").Text == "15",
                    "Returning from completion changed same-workspace training or Calendar input.");
            }
            async Task OpenCompletion(Guid id, bool checkLoading = false)
            {
                calendarCompletion = Training<Button>("complete-" + id.ToString("D"));
                await Click(page, calendarCompletion);
                IssuedPageLifecycle(page, "OnDisappearing");
                completion = navigation.CurrentPage as Sr5DowntimeTrainingCompletionPage;
                Require(completion is not null, "The saved plan did not open its supported completion page.");
                await RequireLateCalendarCompletionIgnored();
                async Task Appear()
                {
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(completion!, "OnAppearing"));
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                }
                if (!checkLoading) { await Appear(); return; }

                await backend.RequireOffUiAsync(async () =>
                {
                    backend.PauseNextRead();
                    int before = backend.Reads;
                    Task pending = ui.BeginAsyncVoid(() => IssuedPageLifecycle(completion!, "OnAppearing"));
                    int reads;
                    try
                    {
                        await backend.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
                        reads = probe.Reads;
                        Require(!pending.IsCompleted && Completion<ActivityIndicator>("progress").IsRunning,
                            "The completion page must show progress while its plan is locked.");
                        IssuedPageLifecycle(completion!, "OnDisappearing");
                    }
                    finally { backend.ReleaseRead(); }
                    await pending.WaitAsync(TimeSpan.FromSeconds(15));
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(15));
                    Require(backend.Reads == before + 1 && reads == probe.Reads,
                        "A retired completion read started another lookup or advancement.");
                }, "Leave training during plan read", 1, 0);
                await backend.RequireOffUiAsync(Appear, "Reload planned training", 1, 0);
            }
            async Task ReviewCompletion(Sr5TrainingSubject subject)
            {
                if (subject == Sr5TrainingSubject.Attribute)
                {
                    var picker = Completion<Picker>("attribute");
                    picker.SelectedIndex = Enumerable.Range(0, picker.Items.Count).Single(i =>
                        picker.Items[i].Contains("BOD:", StringComparison.Ordinal));
                }
                else
                {
                    Completion<Picker>("mode").SelectedIndex = 3;
                    Completion<Entry>("name").Text = "Calendar return knowledge";
                    var category = Completion<Picker>("category");
                    Require(category.Items.Count > 0, "Core must offer a real knowledge learning category.");
                    category.SelectedIndex = 0;
                    await Click(completion!, Completion<Button>("quote"));
                    var picker = Completion<Picker>("knowledge");
                    Require(picker.Items.Count == 1, "Core did not quote the selected knowledge learning target.");
                    picker.SelectedIndex = 0;
                }
                Completion<Entry>("date").Text = "2080-01-08";
                Completion<Entry>("gm").Text = "GM approved completion";
                await Click(completion!, Completion<Button>("review"));
                Require(Completion<Button>("cancel").IsVisible && Completion<Button>("cancel").IsEnabled,
                    "The actual completion review was not retained and cancellable.");
            }
            async Task ReturnToCalendar(bool cancelAppearance = false, Sr5DowntimeTrainingPlan? reviewed = null)
            {
                Button[] retained = reviewed is null
                    ? Array.Empty<Button>()
                    : new[] { Completion<Button>("apply"), Completion<Button>("cancel") };
                Require(retained.All(button => button.IsVisible && button.IsEnabled),
                    "The review must offer both Apply and Cancel before leaving.");
                var load = CalendarField<Sr5DowntimeCalendarPhoneLoadResult>(page, "_load");
                int reads = probe.Reads, localReads = backend.Reads, writes = backend.Writes;
                if (reviewed is not null)
                {
                    var review = completion!;
                    long appearance = IssuedPageField<long>(review, "_appearanceGeneration");
                    foreach (bool modal in new[] { false, true })
                    {
                        var cover = new ContentPage();
                        if (modal) await navigation.Navigation.PushModalAsync(cover, animated: false);
                        else await navigation.PushAsync(cover, animated: false);

                        bool IsCovered() => modal
                            ? ReferenceEquals(review.Navigation.ModalStack.LastOrDefault(), cover)
                            : ReferenceEquals(review.Navigation.NavigationStack.LastOrDefault(), cover);
                        foreach (Button stale in retained)
                        {
                            Require(IsCovered() && appearance > 0
                                && IssuedPageField<long>(review, "_appearanceGeneration") == appearance
                                && IssuedPageField<int>(review, "_subscribed") != 0
                                && stale.IsVisible && stale.IsEnabled,
                                "The navigation cover must precede the review's disappearance callback.");
                            await ui.BeginAsyncVoid(() => ((IButtonController)stale).SendClicked());
                            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                            Require(IsCovered() && backend.Writes == writes && backend.Reads == localReads
                                && probe.Reads == reads && stale.IsVisible && stale.IsEnabled,
                                "A covered training action ran or changed navigation: " + stale.AutomationId);
                            RequireSameRewardDocument(original, workspaceStore.Get(runtime.Id).Value!);
                        }
                        if (modal) await navigation.Navigation.PopModalAsync(animated: false);
                        else await navigation.PopAsync(animated: false);
                        Require(navigation.CurrentPage == review && review.Navigation.ModalStack.Count == 0,
                            "Dismissing the cover must reveal the same review.");
                    }
                    Console.WriteLine($"PASS covered training review {reviewed.Subject} refused Apply and Cancel before disappearance.");
                }
                IssuedPageLifecycle(completion!, "OnDisappearing");
                await navigation.PopAsync();
                completion = null;
                foreach (Button stale in retained)
                {
                    await ui.BeginAsyncVoid(() => ((IButtonController)stale).SendClicked());
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                    Require(backend.Writes == writes && navigation.CurrentPage == page,
                        "A departed training action changed the plan or navigated away: " + stale.AutomationId);
                    RequireSameRewardDocument(original, workspaceStore.Get(runtime.Id).Value!);
                }
                if (cancelAppearance) backend.PauseNextRead();
                Task returning = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                if (cancelAppearance)
                {
                    try
                    {
                        await backend.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
                        IssuedPageLifecycle(page, "OnDisappearing");
                    }
                    finally { backend.ReleaseRead(); }
                }
                await returning.WaitAsync(TimeSpan.FromSeconds(45));
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                if (cancelAppearance)
                {
                    Require(backend.Reads == localReads + 1, "The canceled return performed redundant local reads.");
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                }
                Require(probe.Reads == reads && backend.Reads == localReads + (cancelAppearance ? 2 : 1)
                    && backend.Writes == writes
                    && ReferenceEquals(load, CalendarField<Sr5DowntimeCalendarPhoneLoadResult>(page, "_load")),
                    "A local-only return reread Calendar, replayed work or missed the training projection refresh.");
                Require(runtime.Coordinator.State.DisplayOwnerContext == owner
                    && runtime.Coordinator.State.WorkspaceId == runtime.Id,
                    "Returning from training replaced the runner or owner.");
                Require(!CalendarField<bool>(page, "_trainingRefreshPending")
                    && !CalendarField<bool>(page, "_returningFromDowntimeAction"),
                    "Returning to Calendar did not consume the training refresh state.");
                await RequireLateCalendarCompletionIgnored();
                RequireInputs();
                RequireSameRewardDocument(original, workspaceStore.Get(runtime.Id).Value!);
                if (reviewed is not null)
                    Require(Read(reviewed.OperationId).Digest == reviewed.Digest,
                        "Late Apply or Cancel changed the linked training review.");
            }

            try
            {
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                foreach (var subject in new[] { Sr5TrainingSubject.Attribute, Sr5TrainingSubject.KnowledgeOrLanguage })
                {
                    Training<Picker>("subject").SelectedIndex = (int)subject;
                    Training<Entry>("goal").Text = "Return " + subject;
                    Training<Entry>("start").Text = "2080-01-01";
                    Training<Entry>("end").Text = "2080-01-08";
                    Training<Entry>("authority").Text = "GM approved schedule";
                    await Click(page, Training<Button>("review"));
                    await Click(page, Training<Button>("save"));
                    var plan = plans.Read(owner.Owner.NormalizedValue, runtime.Id.Value)
                        .Single(p => p.Subject == subject && p.Phase == Sr5TrainingPlanPhase.Planned);
                    Require(Training<Label>("saved").Text.Contains("Status: Planned")
                        && !Training<Label>("saved").Text.Contains("Status: Advancement saved"),
                        "A plan without a purchase must remain planned.");
                    KeepInputs();
                    await OpenCompletion(plan.OperationId, checkLoading: true);
                    await ReviewCompletion(subject);
                    var linked = Read(plan.OperationId);
                    Require(linked.AttributeAdvancement is { Receipt: null }
                        || linked.KnowledgeAdvancement is { Receipt: null }, "Review did not link its original checkpoint.");
                    await ReturnToCalendar(reviewed: linked);
                    string attention = subject == Sr5TrainingSubject.Attribute
                        ? "Original attribute advancement review or outcome needs attention; reopen it, do not start another advancement."
                        : "Original advancement review or outcome needs attention; reopen it, do not start another advancement.";
                    Require(Training<Button>("complete-" + plan.OperationId.ToString("D")).Text
                            == Sr5CareerFlowStrings.Format("Review original advancement for {0}", plan.Goal)
                        && Training<Label>("saved").Text.Contains("Status: Review advancement")
                        && !Training<Label>("saved").Text.Contains("Status: Advancement saved")
                        && Training<Label>("saved").Text.Contains(Sr5CareerFlowStrings.Text(attention)),
                        "Calendar still offered a fresh completion after the local review was linked.");

                    await OpenCompletion(plan.OperationId);
                    await Click(completion!, Completion<Button>("recover"));
                    Require(Read(plan.OperationId).Digest == linked.Digest
                        && Completion<Button>("cancel").IsVisible && Completion<Button>("cancel").IsEnabled,
                        "Recovery replaced or lost the original retained review.");
                    await ReturnToCalendar();
                    Require(Training<Button>("complete-" + plan.OperationId.ToString("D")).Text
                        == Sr5CareerFlowStrings.Format("Review original advancement for {0}", plan.Goal),
                        "Returning after recovery lost the original review label.");

                    await OpenCompletion(plan.OperationId);
                    await Click(completion!, Completion<Button>("cancel"));
                    Require(Read(plan.OperationId).Digest == plan.Digest,
                        "Cancel must retain the original plan and remove only its advancement link.");
                    await ReturnToCalendar(cancelAppearance: subject == Sr5TrainingSubject.Attribute);
                    string label = subject == Sr5TrainingSubject.Attribute
                        ? "Choose an attribute for {0}" : "Choose a knowledge skill or language for {0}";
                    Require(Training<Button>("complete-" + plan.OperationId.ToString("D")).Text
                            == Sr5CareerFlowStrings.Format(label, plan.Goal)
                        && !Training<Label>("saved").Text.Contains(Sr5CareerFlowStrings.Text(attention)),
                        "Calendar retained the original-review label after cancellation and return.");
                    Require(Read(plan.OperationId).Digest == plan.Digest,
                        "Returning after cancellation recreated an advancement review.");
                }

                // A real advancement still needs the existing full Calendar refresh.
                var attributePlan = plans.Read(owner.Owner.NormalizedValue, runtime.Id.Value)
                    .Single(p => p.Subject == Sr5TrainingSubject.Attribute && p.Phase == Sr5TrainingPlanPhase.Planned);
                await OpenCompletion(attributePlan.OperationId);
                await ReviewCompletion(Sr5TrainingSubject.Attribute);
                await Click(completion!, Completion<Button>("apply"));
                var saved = workspaceStore.Get(runtime.Id).Value!;
                Require(saved.ContentRevision == original.ContentRevision + 1
                    && Read(attributePlan.OperationId).AttributeAdvancement is { Receipt: not null },
                    "The actual attribute completion must save once and retain its receipt.");
                int reads = probe.Reads, localReads = backend.Reads, writes = backend.Writes;
                IssuedPageLifecycle(completion!, "OnDisappearing");
                await navigation.PopAsync();
                completion = null;
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                var refreshed = CalendarField<Sr5DowntimeCalendarPhoneLoadResult>(page, "_load");
                Require(probe.Reads > reads && backend.Reads == localReads + 1 && backend.Writes == writes
                    && refreshed.Binding!.WorkspaceRevision == saved.ContentRevision
                    && refreshed.Binding.SavedRevision == saved.SavedRevision
                    && Training<Label>("saved").Text.Contains(Sr5CareerFlowStrings.Text("Original saved advancement:")),
                    "A changed-revision return missed Calendar/receipt refresh or replayed training.");
                string summary = Training<Label>("saved").Text ?? string.Empty;
                Require(summary.Contains("Status: Advancement saved") && summary.Contains("Status: Planned")
                    && Training<Button>("complete-" + attributePlan.OperationId.ToString("D")).Text
                        == "View saved advancement for " + attributePlan.Goal,
                    "The saved attribute and the unspent knowledge plan must have distinct statuses.");
                RequireInputs();
                RequireSameRewardDocument(saved, workspaceStore.Get(runtime.Id).Value!);

                // A canceled local read must never bind the old page to a replacement runner.
                await OpenCompletion(attributePlan.OperationId);
                IssuedPageLifecycle(completion!, "OnDisappearing");
                await navigation.PopAsync();
                completion = null;
                // The purchases reader must remain usable while another training
                // action owns the journal lock. It must not replay Calendar or Apply.
                var historyPage = new Sr5TrainingPurchasesPage(runtime.Coordinator, plans);
                await navigation.PushAsync(historyPage);
                async Task ShowHistory()
                {
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(historyPage, "OnAppearing"));
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                }
                string purchaseId = "sr5-training-purchase-" + attributePlan.OperationId.ToString("D");
                int purchaseWrites = backend.Writes, purchasesApplied = probe.AttributeApplies, saves = probe.Saves;
                await backend.RequireOffUiAsync(ShowHistory, "Read history", 1, 0);
                var formerPurchase = Find<Button>(historyPage, purchaseId);
                var formerReload = Find<Button>(historyPage, "sr5-training-purchases-reload");
                await backend.RequireOffUiAsync(async () =>
                {
                    backend.PauseNextRead();
                    int beforeTap = backend.Reads;
                    Task pending = ui.BeginAsyncVoid(() => ((IButtonController)formerPurchase).SendClicked());
                    try
                    {
                        await backend.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
                        Require(!pending.IsCompleted && navigation.CurrentPage == historyPage
                            && Find<ActivityIndicator>(historyPage, "sr5-training-purchases-progress").IsRunning,
                            "A held purchase read must show progress before navigation.");
                        ((IButtonController)formerPurchase).SendClicked();
                        ((IButtonController)formerReload).SendClicked();
                        IssuedPageLifecycle(historyPage, "OnDisappearing");
                    }
                    finally { backend.ReleaseRead(); }
                    await pending.WaitAsync(TimeSpan.FromSeconds(15));
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(15));
                    Require(backend.Reads == beforeTap + 1 && navigation.CurrentPage == historyPage,
                        "A retired purchase result navigated or a second tap repeated the read.");
                }, "Review departing purchase", 1, 0);
                await backend.RequireOffUiAsync(ShowHistory, "Reopen history", 1, 0);
                int historyReads = backend.Reads;
                ((IButtonController)formerReload).SendClicked();
                ((IButtonController)formerPurchase).SendClicked();
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(15));
                Require(historyReads == backend.Reads && navigation.CurrentPage == historyPage,
                    "Retired purchase controls performed I/O on the new appearance.");
                await backend.RequireOffUiAsync(async () =>
                {
                    await Click(historyPage, Find<Button>(historyPage, purchaseId));
                    IssuedPageLifecycle(historyPage, "OnDisappearing");
                    completion = navigation.CurrentPage as Sr5DowntimeTrainingCompletionPage;
                    Require(completion is not null && typeof(Sr5DowntimeTrainingCompletionPage).GetField("_receiptOnly", flags)!.GetValue(completion) is true,
                        "Training history must navigate to the read-only purchase.");
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(completion!, "OnAppearing"));
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                }, "Open and revalidate the saved purchase", 3, 0);
                string historyStatus = Completion<Label>("status").Text ?? "";
                Require((historyStatus.Contains(Sr5CareerFlowStrings.Text("Original purchase saved. Checking has changed nothing."))
                        || historyStatus.Contains(Sr5CareerFlowStrings.Text("This training plan matches a past purchase.")))
                    && backend.Writes == purchaseWrites && probe.AttributeApplies == purchasesApplied && probe.Saves == saves,
                    "Inspecting the retained purchase lost the receipt or changed saved state.");
                RequireSameRewardDocument(saved, workspaceStore.Get(runtime.Id).Value!);
                IssuedPageLifecycle(completion!, "OnDisappearing");
                await navigation.PopAsync();
                completion = null;
                await navigation.PopAsync();

                backend.PauseNextRead();
                int departingReads = backend.Reads;
                Task departing = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                try
                {
                    await backend.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await runtime.LoadRunnerAsync();
                }
                finally { backend.ReleaseRead(); }
                await departing.WaitAsync(TimeSpan.FromSeconds(45));
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                var replacement = runtime.Id;
                var replacementDocument = workspaceStore.Get(replacement).Value!;
                int replacementReads = probe.Reads;
                writes = backend.Writes;
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                Require(runtime.Coordinator.State.WorkspaceId == replacement
                    && runtime.Coordinator.State.DisplayOwnerContext == owner
                    && probe.Reads == replacementReads && backend.Reads == departingReads + 1
                    && backend.Writes == writes && Training<Label>("saved").Text == string.Empty
                    && !Find<Border>(page, "sr5-downtime-training-card").IsVisible,
                    "An old Calendar return adopted or published the replacement runner's training.");
                RequireSameRewardDocument(replacementDocument, workspaceStore.Get(replacement).Value!);
                Console.WriteLine("PASS Calendar training return: actual attribute/knowledge review, recovery and cancellation labels; retained plans and inputs; canceled appearance retries local projection without Calendar reads, writes or replay; saved advancement still refreshes Calendar; replacement runner stays fenced.");
            }
            finally
            {
                backend.ReleaseRead();
                if (completion is not null) IssuedPageLifecycle(completion, "OnDisappearing");
                IssuedPageLifecycle(page, "OnDisappearing");
                CultureInfo.CurrentUICulture = previousCulture;
            }
        });
        await CheckLegacyTrainingAttributeRecoveryAsync(contentRoot);
    }

    private static async Task CheckLegacyTrainingAttributeRecoveryAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousCulture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
            using var account = new ActualAccountFixture();
            await account.Owner.InitializeAsync();
            await using var runtime = new NativeRewardRuntime(contentRoot, governedConsequences: true,
                linkedOwners: account.Owner, accountService: account.Account);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync("""
                <character><name>Legacy training recovery fixture</name><gameedition>SR5</gameedition>
                <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
                <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                <created>True</created><magenabled>False</magenabled><resenabled>False</resenabled><adept>False</adept><magician>False</magician>
                <newskills><skills/><knoskills/></newskills>
                <attributes><attribute><name>BOD</name><base>1</base><karma>0</karma><metatypemin>1</metatypemin>
                <metatypemax>6</metatypemax><metatypeaugmax>9</metatypeaugmax><totalvalue>2</totalvalue></attribute></attributes>
                <karma>30</karma><nuyen>1000</nuyen><improvements/><contacts/><expenses/></character>
                """);
            var owner = runtime.Coordinator.State.DisplayOwnerContext!.Value;
            var workspaceStore = new FileWorkspaceStore(runtime.StateDirectory);
            var original = workspaceStore.Get(runtime.Id).Value!;
            using var backend = new TrainingRetryBackend();
            var plans = new Sr5DowntimeTrainingStore(backend);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var client = DispatchProxy.Create<IDowntimeTrainingReadClient, DowntimeTrainingReadProxy>();
            var probe = (DowntimeTrainingReadProxy)(object)client;
            probe.Inner = runtime.Client;
            typeof(RunnerSessionCoordinator).GetField("_client", flags)!.SetValue(runtime.Coordinator, client);
            typeof(CharacterOverviewPresenter).GetField("_client", flags)!.SetValue(runtime.Presenter, client);
            Sr5DowntimeCalendarWizardPage page = null!;
            NavigationPage navigation = null!;
            Sr5DowntimeTrainingCompletionPage? completion = null;

            T Find<T>(Element root, string id) where T : Element =>
                IssuedElements(root).OfType<T>().Single(e => e.AutomationId == id);
            T Training<T>(string id) where T : Element => Find<T>(page, "sr5-training-" + id);
            T Completion<T>(string id) where T : Element => Find<T>(completion!, "sr5-training-completion-" + id);
            Sr5DowntimeTrainingPlan Read(Guid id) =>
                plans.Read(owner.Owner.NormalizedValue, runtime.Id.Value).Single(p => p.OperationId == id);
            Sr5CareerAttributeCheckpointStore Checkpoints() =>
                typeof(Sr5DowntimeTrainingCompletionPage).GetField("_attributeCheckpoints", flags)
                    ?.GetValue(completion!) as Sr5CareerAttributeCheckpointStore
                ?? throw new InvalidOperationException("Training completion checkpoint store is missing.");
            async Task Click(NativePageBase root, Button button)
            {
                Require(MinimalVisible(root).Contains(button) && button.IsEnabled,
                    "Legacy training recovery action must be reachable and enabled: " + button.AutomationId);
                await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked())
                    .WaitAsync(TimeSpan.FromSeconds(45));
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
            }
            async Task RetainedClick(Button button, Action requireUnchanged)
            {
                Require(!MinimalVisible(completion!).Contains(button) || !button.IsEnabled,
                    "Retained Legacy training action must be disabled, hidden or detached: " + button.AutomationId);
                if (!button.IsEnabled)
                {
                    int started = ui.AsyncVoidStarts;
                    ((IButtonController)button).SendClicked();
                    Require(ui.AsyncVoidStarts == started,
                        "Ordinary disabled Legacy training click entered a callback: " + button.AutomationId);
                }
                else
                {
                    await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked())
                        .WaitAsync(TimeSpan.FromSeconds(45));
                }
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                requireUnchanged();

                // Deliver the registered handler even when MAUI suppresses SendClicked;
                // retain the control state and require the page's own guards to refuse it.
                await ui.BeginAsyncVoid(() => RewardPropagateClick(button)).WaitAsync(TimeSpan.FromSeconds(45));
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                requireUnchanged();
            }
            async Task OpenCalendar()
            {
                page = new Sr5DowntimeCalendarWizardPage(runtime.Coordinator);
                typeof(Sr5DowntimeCalendarWizardPage).GetField("_trainingStore", flags)!.SetValue(page, plans);
                navigation = new NavigationPage(page);
                _ = new Window(navigation);
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"))
                    .WaitAsync(TimeSpan.FromSeconds(45));
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
            }
            async Task OpenCompletion(Guid id)
            {
                await Click(page, Training<Button>("complete-" + id.ToString("D")));
                IssuedPageLifecycle(page, "OnDisappearing");
                completion = navigation.CurrentPage as Sr5DowntimeTrainingCompletionPage;
                Require(completion is not null, "Calendar must issue the actual attribute completion page.");
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(completion!, "OnAppearing"))
                    .WaitAsync(TimeSpan.FromSeconds(45));
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
            }

            try
            {
                await OpenCalendar();
                Training<Picker>("subject").SelectedIndex = (int)Sr5TrainingSubject.Attribute;
                Training<Entry>("goal").Text = "Recover original Body training";
                Training<Entry>("start").Text = "2080-01-01";
                Training<Entry>("end").Text = "2080-01-08";
                Training<Entry>("authority").Text = "GM approved schedule";
                await Click(page, Training<Button>("review"));
                await Click(page, Training<Button>("save"));
                var plan = plans.Read(owner.Owner.NormalizedValue, runtime.Id.Value).Single();
                await OpenCompletion(plan.OperationId);
                var picker = Completion<Picker>("attribute");
                picker.SelectedIndex = Enumerable.Range(0, picker.Items.Count).Single(i =>
                    picker.Items[i].Contains("BOD:", StringComparison.Ordinal));
                Completion<Entry>("date").Text = "2080-01-08";
                Completion<Entry>("gm").Text = "GM approved completion";
                await Click(completion!, Completion<Button>("review"));
                var linkedReview = Read(plan.OperationId);
                var link = linkedReview.AttributeAdvancement!;
                Require(link is { Receipt: null }, "The original training review must have no purchase receipt.");
                // Exercise the non-Legacy branch using the existing client proxy. The
                // runner has no purchase; only the lookup classification is injected.
                Require(Checkpoints().TryBeginApply(Sr5CareerAttributeCheckpointCas.From(link.Checkpoint),
                    out var pendingLookup, out var pendingBlocker), pendingBlocker);
                string pendingPayload = JsonSerializer.Serialize(pendingLookup);
                int lookupWrites = backend.Writes, lookupApplies = probe.AttributeApplies, lookupSaves = probe.Saves;
                probe.ReportAttributeNotFound = true;
                var lookupStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var resumeLookup = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                int lookupReads = 0;
                probe.BeforeRead = async () =>
                {
                    if (Interlocked.Increment(ref lookupReads) != 2) return true;
                    lookupStarted.TrySetResult();
                    return await resumeLookup.Task;
                };
                var lookupStatus = Completion<Label>("status");
                Task departingLookup = Click(completion!, Completion<Button>("recover"));
                string? departedLookupStatus = null;
                try
                {
                    await lookupStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    Require(probe.AttributeLookupResult is { Outcome: WorkspaceWizardOutcome.NotFound, Receipt: null },
                        "The paused independent resolution must follow a non-Legacy explicit lookup.");
                    IssuedPageLifecycle(completion!, "OnDisappearing");
                    departedLookupStatus = lookupStatus.Text;
                }
                finally
                {
                    probe.BeforeRead = null;
                    resumeLookup.TrySetResult(true);
                    await departingLookup.WaitAsync(TimeSpan.FromSeconds(45));
                }
                Require(lookupStatus.Text == departedLookupStatus
                    && Checkpoints().TryReadForDisplay(out var stillPending, out _)
                    && JsonSerializer.Serialize(stillPending) == pendingPayload
                    && Read(plan.OperationId).Digest == linkedReview.Digest && backend.Writes == lookupWrites
                    && probe.AttributeApplies == lookupApplies && probe.Saves == lookupSaves,
                    "Departed explicit lookup changed status, checkpoint, link or character.");
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(completion!, "OnAppearing"))
                    .WaitAsync(TimeSpan.FromSeconds(45));
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                Require(Checkpoints().TryReadForDisplay(out stillPending, out _)
                    && JsonSerializer.Serialize(stillPending) == pendingPayload,
                    "Reentry must observe the pending operation without resolving it.");
                await Click(completion!, Completion<Button>("recover"));
                Require(Checkpoints().TryReadForDisplay(out var resumedReview, out _)
                    && resumedReview.Phase == Sr5CareerCheckpointPhase.Reviewed
                    && JsonSerializer.Serialize(resumedReview.Draft) == JsonSerializer.Serialize(link.Checkpoint.Draft)
                    && Read(plan.OperationId).Digest == linkedReview.Digest && backend.Writes == lookupWrites
                    && probe.AttributeApplies == lookupApplies && probe.Saves == lookupSaves,
                    "Fresh explicit recovery must resolve only the original operation without replay.");
                RequireSameRewardDocument(original, workspaceStore.Get(runtime.Id).Value!);
                probe.ReportAttributeNotFound = false;
                Console.WriteLine("PASS non-Legacy explicit attribute lookup: departure during independent resolution, unchanged pending checkpoint and status, safe reentry and no mutation replay (injected NotFound).");
                int saves = probe.Saves;
                probe.LoseNextSaveReply = true;
                await Click(completion!, Completion<Button>("apply"));
                var saved = workspaceStore.Get(runtime.Id).Value!;
                Require(probe.AttributeApplies == 1 && probe.AttributeApplyResult is
                        { Outcome: WorkspaceWizardOutcome.Legacy, Receipt: null }
                    && probe.AttributeRequest?.Action is WorkspaceAttributeAdvance action
                    && action.ExpenseId == link.Checkpoint.Draft.Plan.ExpenseId
                    && probe.LostSaveReplies == 1 && probe.Saves == saves + 1,
                    "This regression requires a real Legacy attribute dispatch and a lost successful save reply.");
                Require(saved.ContentRevision == original.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision
                    && saved.Document.AuxiliaryState.WorkspaceWizardReceipts?.Any() != true
                    && Read(plan.OperationId).Digest == linkedReview.Digest,
                    "The actual Legacy save must precede training receipt linking.");
                Require(Checkpoints().TryReadForDisplay(out var applying, out _)
                    && applying.Phase == Sr5CareerCheckpointPhase.Applying
                    && JsonSerializer.Serialize(applying.Draft) == JsonSerializer.Serialize(link.Checkpoint.Draft),
                    "The actual save must precede receipt linking and retain the same Applying checkpoint.");
                string applyingPayload = JsonSerializer.Serialize(applying);
                int writes = backend.Writes;

                // Recreate pages and the training store over retained data; this is not native process-death evidence.
                IssuedPageLifecycle(completion!, "OnDisappearing");
                await navigation.PopAsync();
                completion = null;
                IssuedPageLifecycle(page, "OnDisappearing");
                await runtime.Presenter.LoadAsync(runtime.Id, default);
                plans = new Sr5DowntimeTrainingStore(backend);
                await OpenCalendar();
                Require(Training<Label>("saved").Text.Contains("Status: Review advancement")
                    && !Training<Label>("saved").Text.Contains("Status: Advancement saved"),
                    "A cold Calendar return must retain the unresolved original advancement.");
                await OpenCompletion(plan.OperationId);
                var retainedCheckpoints = Checkpoints();
                void RequirePending()
                {
                    Require(Read(plan.OperationId).Digest == linkedReview.Digest && backend.Writes == writes
                        && retainedCheckpoints.TryReadForDisplay(out var retained, out _)
                        && JsonSerializer.Serialize(retained) == applyingPayload
                        && !Completion<Button>("apply").IsEnabled
                        && probe.AttributeApplies == 1 && probe.Saves == saves + 1,
                        "Unproven recovery relinked, acknowledged, replaced or replayed the Applying purchase.");
                    RequireSameRewardDocument(saved, workspaceStore.Get(runtime.Id).Value!);
                }
                RequirePending();

                async Task ReloadAfterReadFailure(Action requireUnchanged)
                {
                    var failed = runtime.Coordinator.State;
                    long activation = runtime.Coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration;
                    Require(failed.Error is not null && !failed.IsDirty && !failed.IsBusy,
                        "The failed proof read must leave a runner error before recovery can resume.");
                    int failedReadCount = probe.Reads;
                    probe.AttributeLookupResult = null;
                    await Click(completion!, Completion<Button>("recover"));
                    Require(runtime.Coordinator.State.Error is not null && probe.Reads == failedReadCount
                        && probe.AttributeLookupResult is null,
                        "An outstanding runner error must refuse purchase recovery before fresh proof or lookup.");
                    requireUnchanged();

                    // Clearing the injected fault does not clear the presenter's error.
                    // Reload the actual saved runner before the next independent fault case.
                    await runtime.Presenter.LoadAsync(runtime.Id, default);
                    var reloaded = runtime.Coordinator.State;
                    Require(probe.Reads > failedReadCount && reloaded.Error is null
                        && !reloaded.IsDirty && !reloaded.IsBusy && reloaded.ConflictState is null
                        && reloaded.WorkspaceId == runtime.Id && reloaded.DisplayOwnerContext == owner
                        && reloaded.Session.OwnerContext == owner
                        && reloaded.ContentRevision == saved.ContentRevision && reloaded.SavedRevision == saved.SavedRevision
                        && runtime.Coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration == activation,
                        "Recovery must resume only after a real read of the same owner, selection and saved runner revisions.");
                    requireUnchanged();
                }

                // Prove the saved outcome independently of the completion page and its ledger lookup.
                var presenter = new RunnerSessionSr5CareerAttributePresenter(runtime.Coordinator);
                var editor = (await presenter.LoadAttributesAsync(default))!;
                var authority = new Sr5CareerAttributeLiveCheckpointAuthority(
                    new PreferencesSr5CareerCheckpointOwnerAuthority(), editor, () => presenter.Binding, runtime.Coordinator);
                int reads = probe.Reads;
                var resolution = await new Sr5CareerAttributeCoordinator(presenter, authority).ResolveAsync(applying);
                var receipt = resolution.Receipt!;
                var draft = applying.Draft;
                Require(probe.Reads > reads && resolution.Status == Sr5CareerAttributeRecoveryStatus.AppliedVerified
                    && receipt is not null && Sr5CareerAttributeCoordinator.ReceiptMatchesDraft(draft, receipt)
                    && editor.RecoverableReceipts.Count(r => r.TransactionId == draft.Plan.ExpenseId
                        || r.ExpenseId == draft.Plan.ExpenseId) == 1
                    && editor.Attributes.Single(q => q.Identity == draft.Quote.Identity).EffectiveValue == draft.Quote.TargetValue
                    && editor.Attributes.Single(q => q.Identity == draft.Quote.Identity).AvailableKarma == draft.Plan.SavedCharacterKarma
                    && System.Xml.Linq.XDocument.Parse(saved.Document.Content).Root!.Element("expenses")!.Elements("expense").Count() == 1,
                    "Fresh Core projections must independently prove the original advancement and exactly one expense.");
                // The imported runner has Body only. At the immediately saved revision,
                // unrelated missing quotes must not hide this independently verified receipt.
                Require(editor.ContentRevision == draft.ExpectedContentRevision + 1
                    && editor.OmittedAttributeCount > 0 && editor.OmittedReceiptCount == 0,
                    "Expected the original revision with omitted attribute quotes and a complete expense ledger.");
                var match = typeof(Sr5DowntimeTrainingCompletionPage).GetMethod(
                    "HasExactAttributeRecoveryExpense", BindingFlags.NonPublic | BindingFlags.Static)!;
                bool ExactExpense(CareerAttributeAdvanceEditorState evidence)
                    => match.Invoke(null, new object[] { evidence, draft, receipt! }) is true;
                Require(ExactExpense(editor)
                    && !ExactExpense(editor with { ContentRevision = editor.ContentRevision + 1 })
                    && !ExactExpense(editor with { OmittedReceiptCount = 1 })
                    && !ExactExpense(editor with { RecoverableReceipts = [receipt!, receipt!] }),
                    "A partial quote list permits only the immediately saved revision with one exact receipt.");
                RequirePending();

                foreach (var evidence in new[]
                {
                    editor with { RecoverableReceipts = [] },
                    editor with { RecoverableReceipts = [receipt with { ExpenseId = Guid.NewGuid() }] }
                })
                {
                    var refused = Sr5CareerAttributeCoordinator.Resolve(applying, presenter.Binding, evidence);
                    Require(refused.Status == Sr5CareerAttributeRecoveryStatus.OutcomeUnknown && refused.Receipt is null
                        && !retainedCheckpoints.TryRecordAuthoritativeResolution(Sr5CareerAttributeCheckpointCas.From(applying),
                            refused, out _, out _)
                        && !plans.RetainReceipt(plan.OwnerId, () => true, applying, receipt),
                        "Missing or mismatched saved evidence must not authorize a receipt link or checkpoint acknowledgment.");
                    RequirePending();
                }
                probe.BeforeRead = () => Task.FromResult(false);
                await Click(completion!, Completion<Button>("recover"));
                RequirePending();
                probe.BeforeRead = null;
                await RetainedClick(Completion<Button>("apply"), RequirePending);
                await ReloadAfterReadFailure(RequirePending);

                probe.AttributeLookupResult = null;
                // Commit the receipt link, then interrupt before Applied acknowledgment.
                backend.LoseNextWriteResponse = true;
                reads = probe.Reads;
                await Click(completion!, Completion<Button>("recover"));
                var recovered = Read(plan.OperationId);
                var acknowledgementCheckpoints = Sr5CareerAttributeCheckpointStore.CreateDefault(authority);
                bool retainedCheckpoint = acknowledgementCheckpoints.TryReadForDisplay(out var interrupted, out var checkpointBlocker);
                // The unavailable status also follows the intentional lost write reply.
                // Report read-only phase/counter evidence, never provider errors or runner data.
                string recoveryDiagnostic = $"lookup={probe.AttributeLookupResult?.Outcome.ToString() ?? "none"}; "
                    + $"lookupReceipt={probe.AttributeLookupResult?.Receipt is not null}; freshReads={probe.Reads - reads}; "
                    + $"linkWrites={backend.Writes - writes}; lostLinkReplyPending={backend.LoseNextWriteResponse}; "
                    + $"originalReceipt={recovered.AttributeAdvancement?.Receipt == receipt}; "
                    + $"checkpoint={(retainedCheckpoint ? interrupted.Phase.ToString() : "missing")}; "
                    + $"checkpointBlocked={!string.IsNullOrWhiteSpace(checkpointBlocker)}; "
                    + $"omittedQuotes={editor.OmittedAttributeCount}; omittedReceipts={editor.OmittedReceiptCount}; "
                    + $"receiptOnly={typeof(Sr5DowntimeTrainingCompletionPage).GetField("_receiptOnly", flags)!.GetValue(completion)}; "
                    + $"runnerBusy={runtime.Coordinator.State.IsBusy}; runnerDirty={runtime.Coordinator.State.IsDirty}; "
                    + $"runnerError={runtime.Coordinator.State.Error is not null}";
                Require(probe.AttributeLookupResult is { Outcome: WorkspaceWizardOutcome.Legacy, Receipt: null }
                    && recovered.OperationId == plan.OperationId && recovered.AttributeAdvancement is { } recoveredLink
                    && recoveredLink.Receipt == receipt
                    && JsonSerializer.Serialize(recoveredLink with { Receipt = null }) == JsonSerializer.Serialize(link)
                    && plans.HasLinkedReceipt(recovered),
                    "Explicit Legacy purchase checking must link the independently verified original receipt: "
                        + Completion<Label>("status").Text + " " + recoveryDiagnostic);

                Require(retainedCheckpoint
                    && !backend.LoseNextWriteResponse && backend.Writes == writes + 1
                    && interrupted.Phase == Sr5CareerCheckpointPhase.Applied
                    && interrupted.Version == applying.Version + 1
                    && JsonSerializer.Serialize(interrupted.Draft) == JsonSerializer.Serialize(applying.Draft),
                    "A lost durable link response must retain the exact Applied checkpoint before acknowledgment. "
                        + recoveryDiagnostic);
                string interruptedPayload = JsonSerializer.Serialize(interrupted);
                writes = backend.Writes;
                var departedRecover = Completion<Button>("recover");

                void RequireAcknowledgementPending()
                {
                    Require(Read(plan.OperationId).Digest == recovered.Digest && backend.Writes == writes
                        && acknowledgementCheckpoints.TryReadForDisplay(out var retained, out _)
                        && JsonSerializer.Serialize(retained) == interruptedPayload
                        && probe.AttributeApplies == 1 && probe.Saves == saves + 1,
                        "Observation or stale proof relinked, acknowledged or replayed the saved attribute purchase.");
                    RequireSameRewardDocument(saved, workspaceStore.Get(runtime.Id).Value!);
                }
                async Task ReopenRecoveredPurchase()
                {
                    IssuedPageLifecycle(completion!, "OnDisappearing");
                    await navigation.PopAsync();
                    completion = null;
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await runtime.Presenter.LoadAsync(runtime.Id, default);
                    plans = new Sr5DowntimeTrainingStore(backend);
                    await OpenCalendar();
                    Require(Training<Label>("saved").Text.Contains("Status: Advancement saved"),
                        "Calendar observation must retain the durably linked original receipt.");
                    RequireAcknowledgementPending();
                    await OpenCompletion(plan.OperationId);
                    Require(!Completion<Button>("apply").IsVisible && !Completion<Button>("apply").IsEnabled
                        && !Completion<Button>("review").IsVisible,
                        "A linked purchase awaiting acknowledgment must not expose another advancement.");
                    RequireAcknowledgementPending();
                }

                void ReselectSameRunner() =>
                    typeof(RunnerSessionCoordinator).GetMethod("AdvanceAfterRunRewardSelection", flags)!
                        .Invoke(runtime.Coordinator, null);

                // An ordinary Career receipt can acknowledge the same Applied
                // checkpoint. Returning to the identical saved runner must leave it
                // intact, even if the linked receipt was verified before the return.
                int retentionCalls = 0;
                bool verifiedLink = false;
                bool currentAfterReturn = true;
                var staleAcknowledgement = Sr5TrainingReceiptRetention.Capture(runtime.Coordinator,
                    (store, retainedOwner, current) =>
                    {
                        retentionCalls++;
                        verifiedLink = current() && retainedOwner == recovered.OwnerId && store.HasLinkedReceipt(recovered);
                        ReselectSameRunner();
                        currentAfterReturn = current();
                        return verifiedLink;
                    }, plans);
                var appliedCas = Sr5CareerAttributeCheckpointCas.From(interrupted);
                Require(!acknowledgementCheckpoints.TryDeleteApplied(appliedCas, receipt, out _, staleAcknowledgement)
                    && retentionCalls == 1 && verifiedLink && !currentAfterReturn,
                    "Runner reselection during receipt retention released the original checkpoint.");
                RequireAcknowledgementPending();
                Require(!acknowledgementCheckpoints.TryDeleteApplied(appliedCas, receipt, out _, staleAcknowledgement)
                    && retentionCalls == 1,
                    "The expired receipt accessed training again after runner reselection.");
                RequireAcknowledgementPending();

                // Recreate over retained synthetic training data, without claiming native process death.
                await ReopenRecoveredPurchase();
                reads = probe.Reads;
                await RetainedClick(departedRecover, () =>
                {
                    Require(probe.Reads == reads, "A departed recovery action requested fresh purchase proof.");
                    RequireAcknowledgementPending();
                });

                probe.BeforeRead = () => Task.FromResult(false);
                await Click(completion!, Completion<Button>("recover"));
                probe.BeforeRead = null;
                RequireAcknowledgementPending();
                await ReloadAfterReadFailure(RequireAcknowledgementPending);

                // An in-flight read from an expired appearance cannot authorize acknowledgment.
                reads = probe.Reads;
                probe.BeforeRead = () =>
                {
                    probe.BeforeRead = null;
                    IssuedPageLifecycle(completion!, "OnDisappearing");
                    return Task.FromResult(true);
                };
                await Click(completion!, Completion<Button>("recover"));
                Require(probe.Reads > reads, "The stale appearance control must interrupt a fresh proof read.");
                RequireAcknowledgementPending();
                await ReopenRecoveredPurchase();

                // Let the display proof finish, then depart during the independent
                // coordinator proof before it can acknowledge the Applied checkpoint.
                var secondProofStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var resumeSecondProof = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                int proofReads = 0;
                reads = probe.Reads;
                probe.AttributeLookupResult = null;
                probe.BeforeRead = async () =>
                {
                    if (Interlocked.Increment(ref proofReads) != 2) return true;
                    secondProofStarted.TrySetResult();
                    return await resumeSecondProof.Task;
                };
                var recoveringButton = Completion<Button>("recover");
                var departedStatus = Completion<Label>("status");
                Require(MinimalVisible(completion!).Contains(recoveringButton) && recoveringButton.IsEnabled,
                    "Second-proof recovery must enter through the issued enabled action.");
                Task secondProof = ui.BeginAsyncVoid(() => ((IButtonController)recoveringButton).SendClicked());
                string? statusAtDeparture = null;
                try
                {
                    await secondProofStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    Require(proofReads == 2 && probe.Reads == reads + 2
                        && probe.AttributeLookupResult is { Outcome: WorkspaceWizardOutcome.Legacy, Receipt: null },
                        "Departure must interrupt the second independent expense proof after the real Legacy display lookup.");
                    RequireAcknowledgementPending();
                    IssuedPageLifecycle(completion!, "OnDisappearing");
                    statusAtDeparture = departedStatus.Text;
                    RequireAcknowledgementPending();
                }
                finally
                {
                    probe.BeforeRead = null;
                    resumeSecondProof.TrySetResult(true);
                    await secondProof.WaitAsync(TimeSpan.FromSeconds(45));
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                }
                Require(departedStatus.Text == statusAtDeparture
                    && !Completion<Button>("apply").IsVisible && !Completion<Button>("review").IsVisible,
                    "The departed second proof must not publish stale recovery status or expose another advancement.");
                RequireAcknowledgementPending();

                reads = probe.Reads;
                probe.AttributeLookupResult = null;
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(completion!, "OnAppearing"))
                    .WaitAsync(TimeSpan.FromSeconds(45));
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                Require(probe.Reads > reads
                    && probe.AttributeLookupResult is { Outcome: WorkspaceWizardOutcome.Legacy, Receipt: null }
                    && Completion<Label>("status").Text.Contains("This training plan matches a past purchase.")
                    && Completion<Button>("recover").IsEnabled
                    && !Completion<Button>("apply").IsVisible && !Completion<Button>("review").IsVisible,
                    "The next appearance must freshly observe the original purchase and offer explicit recovery without acknowledgment.");
                RequireAcknowledgementPending();

                reads = probe.Reads;
                probe.AttributeLookupResult = null;
                await Click(completion!, Completion<Button>("recover"));
                Require(probe.Reads > reads
                    && probe.AttributeLookupResult is { Outcome: WorkspaceWizardOutcome.Legacy, Receipt: null }
                    && Read(plan.OperationId).Digest == recovered.Digest && backend.Writes == writes
                    && probe.AttributeApplies == 1 && probe.Saves == saves + 1,
                    "Fresh explicit proof must resume acknowledgment without relinking, saving or applying again.");
                Require(!Sr5CareerAttributeCheckpointStore.CreateDefault(authority).TryReadForDisplay(out _, out var blocker)
                    && string.IsNullOrEmpty(blocker),
                    "Only fresh explicit proof of the durable original receipt link may acknowledge the retained Applied checkpoint.");
                writes = backend.Writes;
                await Click(completion!, Completion<Button>("recover"));
                Require(Read(plan.OperationId).Digest == recovered.Digest && backend.Writes == writes
                    && probe.AttributeApplies == 1 && probe.Saves == saves + 1,
                    "Repeated original-purchase checking relinked or replayed the saved advancement.");
                IssuedPageLifecycle(completion!, "OnDisappearing");
                await navigation.PopAsync();
                completion = null;
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"))
                    .WaitAsync(TimeSpan.FromSeconds(45));
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                Require(Training<Label>("saved").Text.Contains("Status: Advancement saved")
                    && Read(plan.OperationId).Digest == recovered.Digest && backend.Writes == writes
                    && probe.AttributeApplies == 1 && probe.Saves == saves + 1,
                    "Calendar return did not show the recovered original purchase without redispatch.");
                RequireSameRewardDocument(saved, workspaceStore.Get(runtime.Id).Value!);

                // Exercise a new selection of the same runner. The presenter and both
                // revisions stay identical, so comparing only the display would pass.
                await OpenCompletion(plan.OperationId);
                var staleRecovery = Completion<Button>("recover");
                Require(staleRecovery.IsVisible && staleRecovery.IsEnabled,
                    "The saved purchase must offer an original-result check before reselection.");
                int readsBeforeReselection = backend.Reads;
                reads = probe.Reads;
                var displayed = runtime.Coordinator.State;
                var priorSelection = runtime.Coordinator.CaptureAfterRunRewardBinding(Guid.Empty);
                ReselectSameRunner();
                Require(runtime.Coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration
                        > priorSelection.ActivationGeneration && ReferenceEquals(displayed, runtime.Coordinator.State),
                    "The same runner must have a new activation and an unchanged display.");
                await ui.BeginAsyncVoid(() => ((IButtonController)staleRecovery).SendClicked())
                    .WaitAsync(TimeSpan.FromSeconds(15));
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(15));
                Require(completion!.Content?.AutomationId == "sr5-training-completion-expired"
                    && backend.Reads == readsBeforeReselection && probe.Reads == reads
                    && backend.Writes == writes && probe.AttributeApplies == 1 && probe.Saves == saves + 1,
                    "A previous training page survived reselection or accessed the purchase after it expired.");
                RequireSameRewardDocument(saved, workspaceStore.Get(runtime.Id).Value!);
                Console.WriteLine("PASS Legacy attribute training lost save and link replies: cold Calendar returns, independent saved proof, missing/mismatched evidence and stale appearance refusal, second-proof departure and fresh appearance, explicit original receipt linkage and resumed Applied acknowledgment, one expense and no replay.");
            }
            finally
            {
                probe.BeforeRead = null;
                if (completion is not null) IssuedPageLifecycle(completion, "OnDisappearing");
                if (page is not null) IssuedPageLifecycle(page, "OnDisappearing");
                CultureInfo.CurrentUICulture = previousCulture;
            }
        });
    }
}
