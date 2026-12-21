using System.Globalization;
using System.Reflection;
using Chummer.Android.Native;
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
        await CheckTrainingScreenAfterRunnerSwitchAsync(contentRoot);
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
                await Click(page, Training<Button>("complete-" + id.ToString("D")));
                IssuedPageLifecycle(page, "OnDisappearing");
                completion = navigation.CurrentPage as Sr5DowntimeTrainingCompletionPage;
                Require(completion is not null, "The saved plan did not open its supported completion page.");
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
