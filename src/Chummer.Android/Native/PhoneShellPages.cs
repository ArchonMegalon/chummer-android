using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

/// <summary>
/// Phone-only runner library host. The existing HomePage remains the tablet Home destination.
/// </summary>
public sealed class RunnersPage : HomePage
{
    public RunnersPage(RunnerSessionCoordinator coordinator)
        : this(coordinator, PhoneShellRoutes.RunnerAbsolute)
    {
    }

    internal RunnersPage(RunnerSessionCoordinator coordinator, string runnerRoute)
        : base(
            coordinator,
            runnerRoute,
            PhoneStrings.Get("ShellRunners", "Runners"))
    {
        AutomationId = "phone-runners";
    }
}

/// <summary>
/// Private Origin entry for the selected runner, not the unavailable public archive.
/// Listing this destination neither reads provider jobs nor starts book generation.
/// </summary>
public sealed class PhoneStoriesPage : NativePageBase
{
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40), Spacing = 16
    };

    public PhoneStoriesPage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        Title = PhoneStrings.Get("ShellStories", "Stories");
        AutomationId = "phone-private-stories";
        Content = new ScrollView { Content = _body };
    }

    protected override void OnAppearing()
    {
        // A cached tab must not flash the previous account's runner before admission.
        _body.Clear();
        base.OnAppearing();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _body.Clear();
    }

    protected override void Refresh()
    {
        _body.Clear();
        _body.Add(NativeTheme.Title(Title));
        var display = Coordinator.State;
        long appearance = CaptureAppearanceGeneration();
        if (Coordinator.CanReadRetainedOriginBook(display))
        {
            string? name = display.Profile?.Alias;
            if (string.IsNullOrWhiteSpace(name)) name = display.Profile?.Name;
            _body.Add(NativeTheme.Title(string.IsNullOrWhiteSpace(name)
                ? PhoneStrings.Get("RunnerFallback", "Runner") : name, 22));
            _body.Add(NativeTheme.Body(PhoneStrings.Get("StoriesPrivateDetail",
                "Read your runner’s Origin chapters and illustrations. Finished chapters can be saved as a book."), NativeTheme.Muted));
            var read = NativeTheme.ReadingButton(AndroidSurfaceStrings.Resolve(
                System.Globalization.CultureInfo.CurrentUICulture.Name)["Origin.ReadBook"]);
            read.AutomationId = "phone-stories-read-book";
            read.Clicked += async (_, _) => await RunAsync(async () =>
            {
                if (IsCurrentAppearanceGeneration(appearance) && Coordinator.CanReadRetainedOriginBook(display))
                    await Navigation.PushAsync(new RetainedOriginBookPage(Coordinator, async () =>
                    {
                        await Navigation.PopAsync();
                        await Shell.Current.GoToAsync(PhoneShellRoutes.RunnerAbsolute);
                    }));
            });
            _body.Add(read);
        }
        else
        {
            var message = NativeTheme.Body(PhoneStrings.Get("StoriesChooseRunnerDetail",
                "Open an SR5 Life Modules runner to read its Origin book. Your book stays with that runner."), NativeTheme.Muted);
            message.AutomationId = "phone-stories-choose-runner-message";
            _body.Add(message);
        }
        var choose = NativeTheme.SecondaryButton(PhoneStrings.Get("StoriesChooseRunner", "Choose a runner"));
        choose.AutomationId = "phone-stories-choose-runner";
        choose.Clicked += async (_, _) => await RunAsync(async () =>
        {
            if (IsCurrentAppearanceGeneration(appearance))
                await Shell.Current.GoToAsync(PhoneShellRoutes.RunnersAbsolute);
        });
        _body.Add(choose);
    }
}

/// <summary>
/// The current phone candidate has no replayable event-backed Play authority. Keeping the
/// destination fail-closed prevents the former absolute-value scratchpad from implying proof.
/// </summary>
public sealed class PhonePlayPage : NativePageBase
{
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 16
    };

    public PhonePlayPage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        Title = "Play";
        AutomationId = "phone-play-unavailable";
        Content = new ScrollView { Content = _body };
    }

    protected override void Refresh()
    {
        _body.Clear();
        _body.Add(NativeTheme.Title(PhoneStrings.Get("PlayUnavailable", "Play is unavailable here")));
    }
}

internal sealed class Sr5AfterRunEntryFeedback : VerticalStackLayout
{
    private readonly View _entry;
    private readonly Func<View> _pendingEntry;
    private readonly string _automationId;

    internal Sr5AfterRunEntryFeedback(string title, string detail, Func<Task> selected, string automationId)
    {
        _automationId = automationId;
        Spacing = 8;
        Task SelectAsync() => IsPreparing ? Task.CompletedTask : selected();
        _entry = NativeTheme.NavigationRow(title, detail, SelectAsync, automationId: automationId);
        _pendingEntry = () => NativeTheme.NavigationRow(title, PreparingText(), SelectAsync,
            enabled: false, automationId: automationId);
        Add(_entry);
    }

    internal bool IsPreparing { get; private set; }

    private static string PreparingText() => WizardStrings.Get("Career.PreparingAction",
        "Loading current choices and sources… You can go back to cancel.");

    internal void SetPreparing(bool preparing)
    {
        IsPreparing = preparing;
        Clear();
        Add(preparing ? _pendingEntry() : _entry);
        if (!preparing) return;
        Add(new ActivityIndicator { IsRunning = true, AutomationId = _automationId + "-loading" });
        Label progress = NativeTheme.Body(PreparingText(), NativeTheme.Muted);
        progress.AutomationId = _automationId + "-progress";
        Add(progress);
    }
}

/// <summary>
/// Phone table-use-case chooser. It exposes only currently typed SR5 authorities: the typed
/// Before Run Edge flow, atomic After Run flow, governed Downtime Calendar flow, and typed
/// Playtime Edge/ammo flow. Missing authorities stay
/// explicit and disabled rather than falling back to generic edits.
/// </summary>
public sealed class PhoneTablePage : NativePageBase
{
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 16
    };

    private CancellationTokenSource? _reloadLifetime;

    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        EndReloadLifetime();
        _reloadLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        return Task.CompletedTask;
    }

    protected override void OnDisappearing()
    {
        EndReloadLifetime();
        base.OnDisappearing();
    }

    private void EndReloadLifetime()
    {
        var lifetime = _reloadLifetime;
        _reloadLifetime = null;
        lifetime?.Cancel();
        lifetime?.Dispose();
    }

    public PhoneTablePage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        Title = Text("Table");
        AutomationId = "phone-table";
        Content = new ScrollView { Content = _body };
    }

    protected override void Refresh()
    {
        _body.Clear();
        _body.Add(NativeTheme.Title(Title));
        bool hasExactSr5CareerAuthority = Coordinator.State.Profile?.Created == true
            && Sr5CareerWizardCatalog.IsSr5CareerRunner(
                characterCreated: true,
                Coordinator.State.Rules?.GameEdition)
            && Coordinator.State.WorkspaceId is not null
            && Coordinator.State.ContentRevision > 0
            && Coordinator.State.SavedRevision == Coordinator.State.ContentRevision
            && !Coordinator.State.IsDirty
            && Coordinator.State.Error is null;

        View beforeRun = NativeTheme.NavigationRow(
            Text("Before Run"),
            Text("Prepare gear, check wounds and review contacts."),
            () => Navigation.PushAsync(new Sr5TableWizardPage(
                Coordinator,
                Sr5TableWizardLane.BeforeRun)),
            automationId: "phone-table-before-run");
        beforeRun.IsEnabled = hasExactSr5CareerAuthority;
        _body.Add(beforeRun);
        var original = Coordinator.State;
        long appearance = CaptureAppearanceGeneration();
        // Navigation selection only; checkpoint ownership is read inside RunAsync.
        var afterRunRunner = Coordinator.CaptureAfterRunRewardBinding(Guid.Empty);
        CancellationToken afterRunCancellation = _reloadLifetime?.Token ?? new CancellationToken(canceled: true);
        bool AfterRunEntryCurrent() => !afterRunCancellation.IsCancellationRequested
            && IsCurrentAppearanceGeneration(appearance)
            && Coordinator.IsCreationFinalizationDisplayCurrent(original)
            && Coordinator.CaptureAfterRunRewardBinding(Guid.Empty).SameSelection(afterRunRunner)
            && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
        Sr5AfterRunEntryFeedback afterRun = null!;
        afterRun = new Sr5AfterRunEntryFeedback(
            Text("After Run"),
            Text("Record rewards and settle the run."),
            () => RunWithConditionalRefreshAsync(async () =>
            {
                if (!AfterRunEntryCurrent()) throw new OperationCanceledException(afterRunCancellation);
                Sr5AfterRunSettlementCoordinator authority = new(
                    new RunnerSessionSr5AfterRunSettlementPresenter(Coordinator),
                    new PreferencesSr5CareerCheckpointOwnerAuthority());
                afterRun.SetPreparing(true);
                try
                {
                    await Task.Yield(); // Paint feedback before catalog and recovery reads.
                    if (!AfterRunEntryCurrent()) throw new OperationCanceledException(afterRunCancellation);
                    Sr5AfterRunSettlementEditorState editor;
                    try
                    {
                        editor = await authority.PrepareAsync(afterRunCancellation);
                    }
                    catch (InvalidOperationException) when (
                        Coordinator.State.DisplayOwnerContext != original.DisplayOwnerContext
                        || Coordinator.State.Session.OwnerContext != original.Session.OwnerContext)
                    {
                        // An owner switch invalidates the old projection during the catalog read.
                        throw new OperationCanceledException(afterRunCancellation);
                    }
                    if (!AfterRunEntryCurrent()) throw new OperationCanceledException(afterRunCancellation);
                    Page destination;
                    try
                    {
                        destination = await Sr5AfterRunSettlementWizardPage
                            .CreateEntryDestinationAsync(Coordinator, editor, afterRunCancellation);
                    }
                    catch (InvalidOperationException) when (!AfterRunEntryCurrent())
                    {
                        throw new OperationCanceledException(afterRunCancellation);
                    }
                    if (!AfterRunEntryCurrent()) throw new OperationCanceledException(afterRunCancellation);
                    await Navigation.PushAsync(destination);
                    return false;
                }
                catch (Exception) when (!AfterRunEntryCurrent())
                {
                    throw new OperationCanceledException(afterRunCancellation);
                }
                finally
                {
                    // This feedback belongs only to this row, including after replacement.
                    afterRun.SetPreparing(false);
                }
            }),
            automationId: "phone-table-after-run");
        afterRun.IsEnabled = hasExactSr5CareerAuthority;
        _body.Add(afterRun);
        if (Sr5CareerWizardPage.SavedRunnerReloadRow(Coordinator,
                () => IsCurrentAppearanceGeneration(appearance) && Navigation.ModalStack.Count == 0
                    && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this),
                RunAsync, _reloadLifetime?.Token ?? new CancellationToken(canceled: true)) is { } reload)
        {
            afterRun.IsEnabled = false;
            _body.Add(reload);
        }
        View downtime = NativeTheme.NavigationRow(
            Text("Downtime calendar"),
            Text("Plan, edit or remove calendar entries."),
            () => Navigation.PushAsync(new Sr5DowntimeCalendarWizardPage(Coordinator)),
            automationId: "phone-table-downtime");
        downtime.IsEnabled = hasExactSr5CareerAuthority;
        _body.Add(downtime);
        View playtime = NativeTheme.NavigationRow(
            Text("Playtime"),
            Sr5QuickActionsText.Text("Roll favorites with current pools or review other Play actions. Use After Run to save ammunition and wounds to the runner."),
            () => Navigation.PushAsync(new Sr5TableWizardPage(
                Coordinator,
                Sr5TableWizardLane.Playtime)),
            automationId: "phone-table-playtime");
        playtime.IsEnabled = hasExactSr5CareerAuthority;
        _body.Add(playtime);
        if (!hasExactSr5CareerAuthority)
        {
            string reason = Coordinator.State.Profile?.Created != true
                || !Sr5CareerWizardCatalog.IsSr5CareerRunner(true, Coordinator.State.Rules?.GameEdition)
                ? Text("Open an SR5 runner in Career to use the table.")
                : Coordinator.State.IsDirty
                    ? Text("Save your runner to continue.")
                    : Text("Reopen your saved runner to continue.");
            Label blocker = NativeTheme.Body(reason, NativeTheme.Muted);
            blocker.AutomationId = "phone-table-unavailable-authorities";
            _body.Add(blocker);
        }
    }
}

/// <summary>
/// Phone More deliberately omits the generic unrestricted command catalog. Typed lifecycle
/// routes remain the only phone mutation entry points.
/// </summary>
public sealed class PhoneMorePage : MorePage
{
    public PhoneMorePage(RunnerSessionCoordinator coordinator)
        : base(
            coordinator,
            showUnrestrictedActions: false,
            runnerRouteAfterOpen: PhoneShellRoutes.RunnerAbsolute)
    {
        AutomationId = "phone-more";
    }
}
