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
    IOwnerBoundWorkspaceDisplayObservationClient, IOwnerBoundWorkspaceRefreshObservationClient,
    IOwnerBoundShellStateClient, IWorkspaceWizardMutationClient { }

public class DowntimeTrainingReadProxy : DispatchProxy
{
    public IChummerClient Inner = null!;
    public Func<Task<bool>>? BeforeRead;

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
        await CheckTrainingScreenAfterRunnerSwitchAsync(contentRoot);
    }
}
