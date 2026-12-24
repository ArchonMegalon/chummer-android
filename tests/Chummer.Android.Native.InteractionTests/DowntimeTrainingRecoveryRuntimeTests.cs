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

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == "GetWorkspaceAsync") return ReadAsync(method, args);
        return Forward(method, args);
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
                Console.WriteLine("PASS training recovery: transient authority failure, revision changes during authority/ledger reads and save, latest inline reload, preserved inputs, explicit stale review cancellation, retained Calendar fence.");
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
            return Task.FromResult<CharacterCareerSkillGroupAdvanceResult?>(null);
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

            foreach (string failure in new[] { "checkpoint", "link-before", "link-after", "review", "pending", "missing", "different",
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
                    if (failure == "pending")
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
            async Task OpenCompletion(Guid id)
            {
                calendarCompletion = Training<Button>("complete-" + id.ToString("D"));
                await Click(page, calendarCompletion);
                IssuedPageLifecycle(page, "OnDisappearing");
                completion = navigation.CurrentPage as Sr5DowntimeTrainingCompletionPage;
                Require(completion is not null, "The saved plan did not open its supported completion page.");
                await RequireLateCalendarCompletionIgnored();
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(completion!, "OnAppearing"));
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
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
                    await OpenCompletion(plan.OperationId);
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
    }
}
