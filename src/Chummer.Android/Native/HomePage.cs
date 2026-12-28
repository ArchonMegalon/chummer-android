using Chummer.Application.Owners;
using Chummer.Android.Platform;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Networking;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
using Chummer.Android.Proof;
#endif

namespace Chummer.Android.Native;

public class HomePage : NativePageBase, IPlayReviewSafeSurface
{
    private readonly string _runnerRoute;
    private const int OnlineRunnersPerPage = 6;
    private int _onlineRunnerPage;
    private WeakReference<IReadOnlyList<AndroidOnlineCharacter>>? _onlineRoster;
    private VerticalStackLayout? _onlineRunnerRows;
    private Action<int>? _showOnlineRunnerPage;
    internal Task SavedRunnerOnlineReviewNavigation { get; private set; } = Task.CompletedTask;
    private CancellationTokenSource? _portableReadCancellation;
    private object? _portableImportOperation;
    private NativePortableRunnerReview? _portableConfirmationReview;
    private sealed class PortableOpening(NativePortableRunnerReview review)
    {
        internal NativePortableRunnerReview Review { get; } = review;
        internal string Name { get; } = PhoneStrings.RunnerName(review.Core.Character?.Name, review.Core.Character?.Alias);
        internal Task<NativeWorkspaceContinuationOpenResult>? Completion { get; set; }
        internal int NavigationClaimed;
    }
    private PortableOpening? _portableOpening;
    private View? _portableSavedRunnerRow;
    private CancellationTokenSource? _savedRestoreReadCancellation;
    private Task _savedRestoreReadTask = Task.CompletedTask;
    private Button? _savedRestoreButton;
    private Button? _onlineRunnersRefreshButton;
    private CancellationTokenSource? _automaticRosterRead;
    private OwnerContextStamp? _rosterAttempt;
    private OwnerContextStamp? _failedRosterOwner;
    private readonly IConnectivity? _rosterConnectivity;
    private object? _rosterConnectivitySubscription;
    private Action? _detachRosterConnectivity;
    private bool _rosterReconnectRetried;
    private bool _openingRunner;
    private Button? _runnerToolsButton;
    private Button? _rosterRecovery;
    internal Task AutomaticRosterLoad { get; private set; } = Task.CompletedTask;
    private readonly VerticalStackLayout _runnerTools = new() { Spacing = 8 };
    private bool _toolsExpanded;
    private Action? _clearSavedImportFeedback;
    private object? _onlineRunnerRender;
    private OnlineRunnerReviewProgress? _onlineReviewProgress;
    private CancellationTokenSource? _onlineReviewReadCancellation;
    private Action? _clearOnlineReviewFeedback;
    private bool _startupFailed;
    private NativeStartupInitialization? _startupInitialization;
    private NativeStartupRunner? _startupRunner;
    private Button? _startupOpenButton;
    private readonly LoadingVideoView _loadingVideo = new()
    {
        AutomationId = "home-loading-video", InputTransparent = true, IsVisible = false
    };
    private Grid _contentLayout = null!;
    private readonly ScrollView _homeScroll = new();
    private readonly ActivityIndicator _startupProgress = NativeTheme.WithColors(new ActivityIndicator()
    {
        AutomationId = "home-startup-progress",
        Color = NativeTheme.Text,
        HeightRequest = 32
    }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 20, 20, 36),
        Spacing = 18
    };
    private readonly Dictionary<Button, bool> _runnerActionButtons = [];

    private readonly VerticalStackLayout _feedback = new()
    {
        AutomationId = "home-action-feedback",
        Padding = new Thickness(20, 12),
        Spacing = 8,
        IsVisible = false
    };

    public HomePage(RunnerSessionCoordinator coordinator) : this(coordinator, "//tablet-build", "Home")
    {
    }

    internal HomePage(RunnerSessionCoordinator coordinator, IConnectivity connectivity) : this(coordinator)
    {
        _rosterConnectivity = connectivity;
    }

    protected HomePage(
        RunnerSessionCoordinator coordinator,
        string runnerRoute,
        string title) : base(coordinator)
    {
        _runnerRoute = runnerRoute;
        Title = title;
        // Action feedback must remain in view even when the roster is long or
        // scrolled. In particular, a refused switch must not look like a no-op.
        var layout = new Grid
        {
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) }
        };
        layout.Add(_feedback);
        _homeScroll.Content = _body;
        layout.Add(_homeScroll, 0, 1);
        _contentLayout = layout;
        NativeTheme.BindColor(layout, VisualElement.BackgroundColorProperty, NativeTheme.Paper);
        var screen = new Grid();
        screen.Add(_loadingVideo);
        screen.Add(layout);
        Content = screen;
        ShowStartupProgress();
    }

    protected override void OnAppearing()
    {
        // The first frame must not wait for local owner/workspace restoration.
        // The base lifecycle retains full initialization. Its Home progress hook
        // can show only an already-admitted, owner-bound selected runner meanwhile.
        RetireRosterLoad();
        _startupFailed = false;
        _startupInitialization = null;
        _startupRunner = null;
        _startupOpenButton = null;
        ShowStartupProgress();
        base.OnAppearing();
    }

    protected override void OnDisappearing()
    {
        RetireRosterLoad();
        _toolsExpanded = false;
        _savedRunnerOpening = null;
        _savedRunnerFeedback = null;
        RetirePortableSavedRunnerRow();
        RetireOnlineReview();
        _onlineRunnerRows = null;
        _portableReadCancellation?.Cancel();
        _portableExportPreparation?.Cancel();
        _startupInitialization = null;
        _startupRunner = null;
        _startupOpenButton = null;
        RetireSavedRestoreRead();
        _startupProgress.IsRunning = false;
        SetLoadingVideo(false);
        RetireRunnerActionButtons();
        ClearFeedback();
        base.OnDisappearing();
    }

    protected override async Task InitializeForAppearanceAsync(CancellationToken cancellationToken)
    {
        long appearance = CaptureAppearanceGeneration();
        NativeStartupInitialization startup = Coordinator.BeginStartupInitialization();
        _startupInitialization = startup;
        void RetireStaleProgress(object? sender, EventArgs args)
        {
            Dispatcher.Dispatch(() =>
            {
                if (IsCurrentAppearanceGeneration(appearance)
                    && ReferenceEquals(_startupInitialization, startup)
                    && _startupRunner is { } runner && !Coordinator.IsStartupRunnerCurrent(runner))
                {
                    _startupRunner = null;
                    _startupOpenButton = null;
                    ShowStartupProgress();
                }
            });
        }
        Coordinator.Changed += RetireStaleProgress;
        try
        {
            NativeStartupRunner? runner = await startup.RestoringRunner;
            if (!startup.Completion.IsCompleted && runner is not null
                && !cancellationToken.IsCancellationRequested && IsCurrentAppearanceGeneration(appearance)
                && ReferenceEquals(_startupInitialization, startup) && Coordinator.IsStartupRunnerCurrent(runner))
                ShowRestoringRunner(startup, runner, appearance, cancellationToken);
            // Preserve full auto-restoration and error observation, including when
            // the page departed. The progress action joins this same task.
            await startup.Completion;
        }
        catch
        {
            // A progress-render error must not abandon the existing initialization.
            try { await startup.Completion; } catch { }
            throw;
        }
        finally
        {
            Coordinator.Changed -= RetireStaleProgress;
            if (ReferenceEquals(_startupInitialization, startup))
            {
                _startupInitialization = null;
                _startupRunner = null;
                _startupOpenButton = null;
            }
        }
    }

    private void ShowRestoringRunner(NativeStartupInitialization startup, NativeStartupRunner runner,
        long appearance, CancellationToken appearanceToken)
    {
        RetireSavedRestoreRead();
        ClearFeedback();
        RetireRunnerActionButtons();
        _body.Clear();
        _startupRunner = runner;
        _body.Add(NativeTheme.Eyebrow("Chummer"));
        _body.Add(NativeTheme.Title(PhoneStrings.RunnerName(runner.Workspace.Name, runner.Workspace.Alias)));
        var status = NativeTheme.Body(PhoneStrings.Get("HomeRestoringRunner",
            "Restoring your saved runner and rules…"), NativeTheme.Muted);
        status.AutomationId = "home-runner-restoration-status";
        _body.Add(status);
        _startupProgress.IsRunning = true;
        _body.Add(_startupProgress);
        var open = NativeTheme.PrimaryButton(PhoneStrings.Get("HomeOpenWhenReady", "Open runner when ready"));
        open.AutomationId = "home-open-restoring-runner";
        _startupOpenButton = open;
        open.Clicked += async (_, _) =>
        {
            if (!IsCurrentAppearanceGeneration(appearance) || !ReferenceEquals(_startupOpenButton, open)
                || !ReferenceEquals(_startupRunner, runner) || !Coordinator.IsStartupRunnerCurrent(runner)) return;
            await RunAsync(async () =>
            {
                if (!IsCurrentAppearanceGeneration(appearance) || !Coordinator.IsStartupRunnerCurrent(runner)) return;
                open.IsEnabled = false;
                open.Text = PhoneStrings.Get("HomeOpeningRunner", "Opening runner…");
                await startup.Completion.WaitAsync(appearanceToken);
                if (IsCurrentAppearanceGeneration(appearance) && Coordinator.CanOpenStartupRunner(runner))
                    await Shell.Current.GoToAsync(_runnerRoute);
            });
        };
        _body.Add(open);
        SetLoadingVideo(true);
    }

    private async Task ImportPortableRunnerAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        using var cancellation = new CancellationTokenSource();
        _portableReadCancellation = cancellation;
        var selection = Coordinator.State.Session;
        NativePortableRunnerAccountLink? accountLink = null;
        var progress = NativeTheme.WithColors(new ActivityIndicator
        {
            AutomationId = "home-portable-import-progress",
            IsRunning = true,
            Color = NativeTheme.Text,
            HeightRequest = 28
        }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
        var status = NativeTheme.Body(PhoneStrings.Get("HomePortableImportReviewing", "Choose a portable runner file…"));
        status.AutomationId = "home-portable-import-status";
        bool readOnly = false, retired = false;
        var cancel = NativeTheme.ReadingButton(PhoneStrings.Get("Cancel", "Cancel"));
        cancel.AutomationId = "home-portable-import-cancel";
        cancel.IsVisible = false;
        ClearFeedback();
        _feedback.Add(status);
        _feedback.Add(progress);
        _feedback.Add(cancel);
        _feedback.IsVisible = true;
        void RetireProgress()
        {
            retired = true;
            readOnly = false;
            progress.IsRunning = false;
            // Membership belongs to this operation. A late callback must not
            // clear a notice or progress rendered by another appearance.
            _feedback.Remove(status);
            _feedback.Remove(progress);
            _feedback.Remove(cancel);
            if (_feedback.Children.Count == 0) _feedback.IsVisible = false;
        }
        bool CurrentRead() => !retired && ReferenceEquals(_portableReadCancellation, cancellation)
            && !cancellation.IsCancellationRequested && _feedback.Contains(progress)
            && IsCurrentAppearanceGeneration(appearance)
            && ReferenceEquals(Coordinator.State.Session, selection);
        cancel.Clicked += (_, _) =>
        {
            if (!readOnly || !CurrentRead()) return;
            cancellation.Cancel();
            RetireProgress();
        };
        void ShowReadStage(RunnerSessionCoordinator.PortableRunnerReadStage stage)
        {
            bool resolving = stage == RunnerSessionCoordinator.PortableRunnerReadStage.ResolvingOriginal;
            // Withdraw cancellation before settling an earlier original, even
            // when the visual update must be queued onto the UI dispatcher.
            if (resolving)
            {
                readOnly = false;
                if (ReferenceEquals(_portableReadCancellation, cancellation)) _portableReadCancellation = null;
            }
            void Apply()
            {
                if (retired || cancellation.IsCancellationRequested || !_feedback.Contains(progress)
                    || !IsCurrentAppearanceGeneration(appearance)
                    || !ReferenceEquals(Coordinator.State.Session, selection)) return;
                // An older queued read stage cannot enable Cancel after settlement
                // starts or after the coordinator delivers its review.
                if (!resolving && !CurrentRead()) return;
                readOnly = !resolving;
                cancel.IsVisible = readOnly;
                status.Text = stage switch
                {
                    RunnerSessionCoordinator.PortableRunnerReadStage.DecodingFile => PhoneStrings.Get("HomePortableImportDecoding", "Decoding the runner file…"),
                    RunnerSessionCoordinator.PortableRunnerReadStage.ResolvingOriginal => PhoneStrings.Get("HomePortableImportResolvingOriginal", "Resolving the existing original import… Keep this device’s data; do not import the file again."),
                    _ => PhoneStrings.Get("HomePortableImportValidating", "Checking the character and its frozen rules…")
                };
                SemanticProperties.SetDescription(status, status.Text);
            }
            // The picker normally resumes on the UI thread. Publish this phase
            // before starting validation; queued callbacks must recheck ownership.
            if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(Apply);
            else Apply();
        }
        void OnImportChanged(object? sender, EventArgs args)
        {
            QueuePortableConfirmationStatus();
            if (accountLink is not null) Coordinator.IsPortableRunnerAccountLinkCurrent(accountLink);
            if (IsCurrentAppearanceGeneration(appearance)
                && ReferenceEquals(Coordinator.State.Session, selection)) return;
            // Retirement is one-way, including an owner A -> B -> A transition.
            // This only retires feedback; Coordinator retains all admission guards.
            Dispatcher.Dispatch(RetireProgress);
        }
        Coordinator.Changed += OnImportChanged;
        try
        {
            // Publish feedback before picker dispatch or synchronous validation
            // setup, using the same UI scheduling pattern as online rule review.
            await Task.Yield();
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            NativePortableRunnerReview? issued;
            try { issued = await Coordinator.ReviewPortableRunnerAsync(cancellation.Token, null, ShowReadStage); }
            finally { if (ReferenceEquals(_portableReadCancellation, cancellation)) _portableReadCancellation = null; }
            using var review = issued;
            if (cancellation.IsCancellationRequested) return;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            if (review is null) return;
            if (!review.IsCurrent)
            {
                Api36ProofStatePublisher.TryRecordPortableStage(review.ProofOperation, "home-review-retired");
                return;
            }
            if (!IsCurrentAppearanceGeneration(appearance))
            {
                Api36ProofStatePublisher.TryRecordPortableStage(review.ProofOperation, "home-appearance-retired");
                return;
            }
            Api36ProofStatePublisher.TryRecordPortableStage(review.ProofOperation, "home-review-ready");
#else
            if (review is null || !review.IsCurrent || !IsCurrentAppearanceGeneration(appearance)) return;
#endif
            // Every file first shows character/owner/source identity; updates then use
            // the existing full comparison page and its explicit adoption decision.
            RetireProgress();
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            Api36ProofStatePublisher.TryRecordPortableStage(review.ProofOperation, "home-show-entry");
#endif
            // PopModalAsync may finish before Home receives OnAppearing. The explicit
            // decision belongs to the issued owner/selection-bound review, not the
            // Home appearance subscription. Keep display/navigation guards below;
            // do not silently discard a confirmed decision during modal return.
            bool confirmed = await PortableRunnerReviewPage.ShowAsync(Navigation, review);
            if (!review.IsCurrent) return;
            if (confirmed && review.Continuation.RuleUpdatePreview is not null)
                confirmed = await RuleUpdateReviewPage.ShowAsync(Navigation, review.Continuation, review);
            if (!review.IsCurrent) return;
            if (!review.CanConfirm) return;
            NativeWorkspaceContinuationOpenResult opened;
            var opening = new PortableOpening(review);
            try
            {
                if (confirmed)
                {
                    _portableConfirmationReview = review;
                    _portableOpening = opening;
                    if (IsCurrentAppearanceGeneration(CaptureAppearanceGeneration())) RefreshFeedback();
                }
                opening.Completion = Coordinator.ConfirmPortableRunnerAsync(review, confirmed);
                QueuePortableConfirmationStatus();
                opened = await opening.Completion;
            }
            finally
            {
                if (ReferenceEquals(_portableConfirmationReview, review))
                {
                    _portableConfirmationReview = null;
                    _portableOpening = null;
                    RetirePortableSavedRunnerRow();
                    if (IsCurrentAppearanceGeneration(CaptureAppearanceGeneration())) RefreshFeedback();
                }
            }
            if (!confirmed || !Coordinator.IsPortableOwnerCurrent(review)
                || !IsCurrentAppearanceGeneration(CaptureAppearanceGeneration())) return;
            if (opened.Restore.Outcome is not (WorkspaceContinuationRestoreOutcome.Applied
                or WorkspaceContinuationRestoreOutcome.Recovered or WorkspaceContinuationRestoreOutcome.AlreadyCurrent))
                await DisplayAlertAsync(PhoneStrings.Get("PortableRunnerTitle", "Portable runner"), PortableRunnerRecoveryPresentation.Message(opened.Restore, true), PhoneStrings.Get("Ok", "OK"));
            await NavigatePortableOpeningAsync(opening, opened, CaptureAppearanceGeneration());
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (InvalidDataException error) when (Coordinator.TryGetPortableRunnerAccountLink(error, out var recovery))
        {
            RetireProgress();
            accountLink = recovery;
            if (cancellation.IsCancellationRequested || !IsCurrentAppearanceGeneration(appearance)
                || !Coordinator.IsPortableRunnerAccountLinkCurrent(recovery)) return;
            bool link = await DisplayAlertAsync(
                PhoneStrings.Get("PortableRunnerTitle", "Portable runner"),
                PhoneStrings.Get("PortableImportLinkOriginalAccount", "This file is linked to an account. Link this installation to the file's original account, then choose the file again. Nothing has been imported or saved."),
                PhoneStrings.Get("PortableImportLinkInstallation", "Link this installation"),
                PhoneStrings.Get("Cancel", "Cancel"));
            if (!link || !IsCurrentAppearanceGeneration(appearance)
                || !Coordinator.IsPortableRunnerAccountLinkCurrent(recovery)) return;
            recovery.Retired = true;
            status.Text = PhoneStrings.Get("AccountLinking", "Linking your account…");
            progress.IsRunning = true;
            ClearFeedback();
            _feedback.Add(status);
            _feedback.Add(progress);
            _feedback.IsVisible = true;
            // Normal explicit account route only. The rejected document is gone;
            // linking never retries, adopts or saves it. Pick it again afterward.
            await Coordinator.BeginAccountLinkAsync(cancellation.Token);
        }
        finally
        {
            Coordinator.Changed -= OnImportChanged;
            if (accountLink is not null) accountLink.Retired = true;
            if (ReferenceEquals(_portableReadCancellation, cancellation)) _portableReadCancellation = null;
            RetireProgress();
        }
    }


    private void QueuePortableConfirmationStatus()
    {
        if (_portableConfirmationReview is not { } review) return;
        long appearance = CaptureAppearanceGeneration();
        // RunAsync defers full refresh while confirmation owns the action gate.
        // Only update the current label; retain its spinner and action ownership.
        Dispatcher.Dispatch(() =>
        {
            if (!IsCurrentAppearanceGeneration(appearance)
                || !ReferenceEquals(_portableConfirmationReview, review)) return;
            if (!Coordinator.IsPortableOwnerCurrent(review))
            {
                RetirePortableSavedRunnerRow();
                return;
            }
            ShowPortableSavedRunnerRow();
            var status = _feedback.Children.OfType<Label>()
                .FirstOrDefault(value => value.AutomationId == "home-portable-confirm-status");
            if (status is not null)
                status.Text = review.ConfirmationStatus + "\n" + PhoneStrings.Get("HomePortableImportWait", "Do not import the file again while this finishes.");
        });
    }

    private void RetirePortableSavedRunnerRow()
    {
        if (_portableSavedRunnerRow is not { } row) return;
        _feedback.Remove(row);
        _portableSavedRunnerRow = null;
    }

    private void ShowPortableSavedRunnerRow()
    {
        if (_portableOpening is not { Completion: { } completion } opening
            || !Coordinator.IsPortableSavedRunnerCurrent(opening.Review))
        {
            RetirePortableSavedRunnerRow();
            return;
        }
        if (_portableSavedRunnerRow is { } existing && _feedback.Contains(existing)) return;
        long appearance = CaptureAppearanceGeneration();
        var review = opening.Review;
        var content = new VerticalStackLayout { Spacing = 8 };
        content.Add(NativeTheme.Title(opening.Name));
        var status = NativeTheme.Body(PhoneStrings.Get("HomePortableSavedOpening",
            "Saved on this device. Opening with its frozen rules is still in progress."));
        status.AutomationId = "home-portable-saved-runner-status";
        content.Add(status);
        var open = NativeTheme.ReadingButton(PhoneStrings.Get("HomePortableOpenSaved", "Open saved runner"));
        open.AutomationId = "home-open-portable-saved-runner";
        content.Add(open);
        var row = NativeTheme.Card(content);
        row.AutomationId = "home-portable-saved-runner";
        _portableSavedRunnerRow = row;
        // This is a display of the durable acknowledgement, not an admitted
        // workspace. Keep it separate from State.OpenWorkspaces until Core opens it.
        // Home's fixed feedback area stays visible even with a scrolled roster.
        _feedback.Insert(0, row);
        _feedback.IsVisible = true;
        open.Clicked += async (_, _) =>
        {
            if (!IsCurrentAppearanceGeneration(appearance) || !_feedback.Contains(row)
                || !ReferenceEquals(_portableOpening, opening)
                || !Coordinator.IsPortableSavedRunnerCurrent(review) || !open.IsEnabled) return;
            open.IsEnabled = false;
            open.Text = PhoneStrings.Get("HomeOpeningRunner", "Opening runner…");
            try
            {
                // Join the one confirmation/activation already holding the gate.
                // RunAsync or SwitchWorkspaceAsync here would queue a second open.
                var opened = await completion;
                await NavigatePortableOpeningAsync(opening, opened, appearance);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                // The original import owns its outcome/notice. A navigation
                // failure must not trigger another confirmation or activation.
                if (IsCurrentAppearanceGeneration(appearance) && Coordinator.IsPortableOwnerCurrent(review))
                {
                    _homeTransferFeedback = PhoneStrings.Get("PortableImportStored",
                        "The runner is stored locally. Open it from Home to continue with its latest save; do not repeat the import.");
                    RefreshFeedback();
                }
            }
        };
    }

    private async Task NavigatePortableOpeningAsync(PortableOpening opening,
        NativeWorkspaceContinuationOpenResult opened, long appearance)
    {
        if (!IsCurrentAppearanceGeneration(appearance)
            || !Coordinator.IsPortableOwnerCurrent(opening.Review)
            || !Coordinator.IsWorkspaceActivationCurrent(opened.Activation, NativeWorkspaceActivationKind.LocalFile)
            || Interlocked.CompareExchange(ref opening.NavigationClaimed, 1, 0) != 0) return;
        await Shell.Current.GoToAsync(_runnerRoute);
    }

    private void ShowStartupProgress()
    {
        RetireSavedRestoreRead();
        ClearFeedback();
        RetireRunnerActionButtons();
        _body.Clear();
        var status = NativeTheme.Title(PhoneStrings.Get("HomeLoading", "Opening your runners…"));
        status.AutomationId = "home-startup-status";
        _body.Add(status);
        _startupProgress.IsRunning = true;
        _body.Add(_startupProgress);
        SetLoadingVideo(true);
    }

    private void SetLoadingVideo(bool loading)
    {
        _loadingVideo.IsPlaying = loading;
        _loadingVideo.IsVisible = loading;
        // Keep the video visible through the loading panel without fading its text.
        // Restore the opaque roster background when loading finishes.
        _contentLayout.SetAppThemeColor(VisualElement.BackgroundColorProperty,
            loading ? NativeTheme.Paper.WithAlpha(0.70f) : NativeTheme.Paper,
            loading ? NativeTheme.DarkPaper.WithAlpha(0.70f) : NativeTheme.DarkPaper);
        _contentLayout.RowDefinitions[1].Height = loading ? GridLength.Auto : GridLength.Star;
        _contentLayout.VerticalOptions = loading ? LayoutOptions.End : LayoutOptions.Fill;
    }

    protected override bool TryShowInitializationFailure()
    {
        _startupFailed = true;
        ShowStartupFailure();
        return true;
    }

    private void ShowStartupFailure()
    {
        SetLoadingVideo(false);
        RetireSavedRestoreRead();
        ClearFeedback();
        _startupProgress.IsRunning = false;
        RetireRunnerActionButtons();
        _body.Clear();
        var status = NativeTheme.Title(PhoneStrings.Get("HomeLoadFailed", "Your runners could not be opened."));
        status.AutomationId = "home-startup-error";
        _body.Add(status);
        _body.Add(NativeTheme.Body(PhoneStrings.Get("HomeLoadRetryDetail",
            "Try loading again here. Your saved runners will not be replaced.")));
        long appearance = CaptureAppearanceGeneration();
        var retry = NativeTheme.PrimaryButton(PhoneStrings.Get("HomeLoadRetry", "Try again"));
        retry.AutomationId = "home-startup-retry";
        retry.Clicked += async (_, _) =>
        {
            // Discard events from a replaced control, departure, or an old
            // appearance. RunAsync also rejects overlapping admitted actions.
            if (!IsCurrentAppearanceGeneration(appearance) || !_body.Contains(retry)) return;
            await RunAsync(async () =>
            {
                ShowStartupProgress();
                try
                {
                    await Coordinator.InitializeAsync();
                    if (IsCurrentAppearanceGeneration(appearance)) _startupFailed = false;
                }
                catch
                {
                    if (IsCurrentAppearanceGeneration(appearance)) ShowStartupFailure();
                    throw;
                }
            });
        };
        _body.Add(retry);
    }

#if DEBUG
    protected override Task PrepareForAppearanceRefreshAsync(
        CancellationToken cancellationToken)
        => Coordinator.RefreshDebugWorkspaceAuthorityForPageAppearanceAsync(
            cancellationToken);
#endif

    protected override void Refresh()
    {
        RetireOnlineReview();
        _onlineRunnerRows = null;
        SetLoadingVideo(false);
        RetireSavedRestoreRead();
        if (_startupFailed)
        {
            ShowStartupFailure();
            return;
        }
        _startupProgress.IsRunning = false;
        RetireRunnerActionButtons();
        _body.Clear();
        AddRunnerHeader();

        OpenWorkspaceState[] otherRunners = Coordinator.State.OpenWorkspaces
            .Where(workspace => workspace.Id != Coordinator.State.WorkspaceId).ToArray();
        string runner = Coordinator.State.Profile is { } profile
            ? PhoneStrings.RunnerName(profile.Name, profile.Alias)
            : PhoneStrings.Get("HomeNoRunner", "No runner open");
        string detail = Coordinator.State.Profile is null
            ? PhoneStrings.Get(
                "HomeStartDetail",
                "Open a file, link your account, or start a runner.")
            : string.Join(" · ", new[]
            {
                Coordinator.State.Profile.Metatype,
                Coordinator.State.Rules?.GameEdition
            }.Where(static value => !string.IsNullOrWhiteSpace(value)));

        VerticalStackLayout current = new() { Spacing = 9 };
        current.Add(NativeTheme.Eyebrow(PhoneStrings.Get("HomeCurrent", "Current")));
        current.Add(NativeTheme.Title(runner, 22));
        current.Add(NativeTheme.Body(detail, NativeTheme.Muted));
        if (Coordinator.State.Profile is not null)
        {
            Button continueButton = NativeTheme.PrimaryButton(
                Coordinator.State.Profile.Created
                    ? PhoneStrings.Get("HomeOpenRunner", "Open runner")
                    : PhoneStrings.Get("HomeContinue", "Continue building"));
            continueButton.AutomationId = "home-open-current-runner";
            continueButton.Clicked += async (_, _) => await Shell.Current.GoToAsync(_runnerRoute);
            current.Add(continueButton);
            if (Coordinator.State.WorkspaceId is { } rulesId)
            {
                Button alternatives = NativeTheme.SecondaryButton("Saved rule alternatives");
                alternatives.AutomationId = "home-saved-rule-alternatives";
                alternatives.Clicked += async (_, _) =>
                {
                    alternatives.IsEnabled = false;
                    alternatives.Text = "Reading saved alternatives…";
                    try
                    {
                        await RunAsync(async () =>
                        {
                            await Task.Yield();
                            var branches = await Coordinator.ListSavedRuleAlternativesAsync(rulesId);
                            if (branches.Count == 0)
                            {
                                await DisplayAlertAsync("Saved rule alternatives", "No preserved rule-update branches are available for this runner.", "OK");
                                return;
                            }
                            string[] labels = branches.Select((branch, choice) => $"Saved choice {choice + 1} · revision {branch.Binding.ContentRevision} · {branch.PreservedAtUtc:yyyy-MM-dd HH:mm}").ToArray();
                            string? selected = await DisplayActionSheetAsync("Review a preserved branch", "Cancel", null, labels);
                            int index = Array.IndexOf(labels, selected);
                            if (index < 0) return;
                            using var review = await Coordinator.ReviewSavedRuleAlternativeAsync(rulesId, branches[index].OperationId);
                            if (review?.RuleUpdatePreview is null)
                            {
                                await DisplayAlertAsync("Saved rule alternative", review is null
                                    ? "This branch cannot be restored now. Resume interrupted import for any pending change, then review the current runner again."
                                    : RuleEnvironmentRecoveryPresentation.Message(review.Result), "Keep current");
                                return;
                            }
                            bool confirmed = await RuleUpdateReviewPage.ShowAsync(Navigation, review);
                            if (!review.CanConfirm) return;
                            var restored = await Coordinator.ConfirmOnlineAsync(review, confirmed);
                            if (confirmed)
                                await DisplayAlertAsync("Saved rule alternative", RunnerSessionCoordinator.RuleUpdateResultMessage(restored.Restore), "OK");
                        });
                    }
                    finally { alternatives.IsEnabled = true; alternatives.Text = "Saved rule alternatives"; }
                };
                current.Add(alternatives);
            }
            if (Coordinator.State.WorkspaceId is { } currentId
                && Coordinator.State.Session.FindWorkspace(currentId) is { } currentWorkspace)
                current.Add(CreateDeleteButton(currentWorkspace, "home-delete-current-runner"));
        }
        if (Coordinator.State.Profile is not null)
            _body.Add(NativeTheme.Card(current));
        else if (otherRunners.Length == 0 && !Coordinator.Account.IsLinked)
        {
            _body.Add(NativeTheme.Title(runner, 22));
            _body.Add(NativeTheme.Body(detail, NativeTheme.Muted));
        }

        if (otherRunners.Length > 0)
        {
            _body.Add(NativeTheme.Eyebrow(PhoneStrings.Get("OpenNow", "Open now")));
            foreach (OpenWorkspaceState workspace in otherRunners)
                AddSavedRunnerRow(workspace);
        }

#if DEBUG
        AddDebugWorkspaceAuthority();
#endif

        Grid quick = new()
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star)
            },
            ColumnSpacing = 10,
            RowSpacing = 10
        };
        Button open = Coordinator.State.Profile is null
            ? NativeTheme.PrimaryButton(PhoneStrings.Get("OpenChum5File", "Open character XML (.chum5)"))
            : NativeTheme.SecondaryButton(PhoneStrings.Get("OpenChum5File", "Open character XML (.chum5)"));
        open.AutomationId = "home-open-file";
        TrackRunnerAction(open);
        open.Clicked += async (_, _) => await RunAsync(async () =>
        {
            NativeWorkspaceActivationReceipt? activation = await Coordinator.OpenLocalAsync();
            if (activation?.Matches(
                    Coordinator.State,
                    NativeWorkspaceActivationKind.LocalFile) == true)
            {
                await Shell.Current.GoToAsync(_runnerRoute);
            }
        });
        Button create = NativeTheme.SecondaryButton(PhoneStrings.Get("NewRunner", "New runner"));
        create.AutomationId = "home-new-runner";
        TrackRunnerAction(create);
        long creationAppearance = CaptureAppearanceGeneration();
        create.Clicked += async (_, _) =>
        {
            if (!IsCurrentAppearanceGeneration(creationAppearance) || !_runnerActionButtons.ContainsKey(create)) return;
            await RunAsync(async () =>
            {
                _openingRunner = true;
                RefreshFeedback();
                try
                {
                    await Coordinator.CreateRunnerAsync();
                    if (IsCurrentAppearanceGeneration(creationAppearance) && Coordinator.State.ActiveDialog is null)
                    {
                        string message = Coordinator.LocalRunnerAdoptionRecoveryState == NativeLocalRunnerAdoptionRecoveryState.PendingTransfer
                            ? PhoneStrings.Get("LocalRunnerAdoptionPending", "Your original runner is safe. Resume the move to your account.")
                            : PhoneStrings.Get("HomeLoadFailed", "Your runners could not be opened.");
                        await DisplayAlertAsync(create.Text, message, "OK");
                    }
                }
                finally { _openingRunner = false; }
            });
        };
        quick.Add(open);
        quick.Add(create, 1);
        _body.Add(quick);

        AddOnlineSection();
        AddSavedRestoreSection();
        Coordinator.CheckUploadInBackground();
        var portableImport = NativeTheme.SecondaryButton(PhoneStrings.Get("HomePortableImport", "Import runner with rules"));
        portableImport.AutomationId = "home-import-portable-runner";
        portableImport.IsEnabled = _portableImportOperation is null;
        long portableAppearance = CaptureAppearanceGeneration();
        portableImport.Clicked += async (_, _) =>
        {
            if (!IsCurrentAppearanceGeneration(portableAppearance) || !_runnerTools.Contains(portableImport)) return;
            object operation = new();
            try
            {
                await RunAsync(async () =>
                {
                    if (!IsCurrentAppearanceGeneration(portableAppearance) || !_runnerTools.Contains(portableImport)) return;
                    _portableImportOperation = operation;
                    portableImport.IsEnabled = false;
                    await ImportPortableRunnerAsync();
                });
            }
            finally
            {
                if (ReferenceEquals(_portableImportOperation, operation))
                {
                    _portableImportOperation = null;
                    // The actual gate has released. Render current state rather
                    // than re-enabling a retained control from an old appearance.
                    await RefreshAfterBackgroundReadAsync(CaptureAppearanceGeneration());
                }
            }
        };
        _runnerTools.Add(portableImport);
        var portableExport = NativeTheme.SecondaryButton(PhoneStrings.Get("HomePortableExport", "Export runner with rules"));
        _portableExportButton = portableExport;
        portableExport.AutomationId = "home-export-portable-runner";
        portableExport.Clicked += async (_, _) => await ExportPortableRunnerFromHomeAsync(portableExport, portableAppearance);
        _runnerTools.Add(portableExport);
        if (Coordinator.State.WorkspaceId is not null)
        {
            var projection = NativeTheme.SecondaryButton(PhoneStrings.Get("HomeExportJson", "Export runner data (JSON)"));
            projection.AutomationId = "home-export-projection";
            TrackRunnerAction(projection);
            projection.Clicked += async (_, _) => await RunAsync(() => Coordinator.ExportAsync());
            _runnerTools.Add(projection);
            var original = NativeTheme.SecondaryButton(PhoneStrings.Get("DownloadOriginalCharacter", "Download original file"));
            original.AutomationId = "home-download-original-character";
            TrackRunnerAction(original);
            original.Clicked += async (_, _) => await RunAsync(() => Coordinator.DownloadOriginalCharacterAsync());
            _runnerTools.Add(original);
            _runnerTools.Add(NativeTheme.Body(PhoneStrings.Get("CharacterJsonPhoneRoundTripHelp",
                RunnerSessionCoordinator.CharacterJsonPhoneRoundTripGuidance), NativeTheme.Muted));
        }

        Button applicationSettings = NativeTheme.SecondaryButton(
            PhoneStrings.Get("ApplicationSettings", "Settings"));
        applicationSettings.AutomationId = "home-application-settings";
        applicationSettings.Clicked += async (_, _) =>
            await Navigation.PushAsync(new ApplicationSettingsPage(Coordinator));
        _runnerTools.Add(applicationSettings);

        if (Coordinator.CanAdoptLocalRunner)
        {
            var local = NativeTheme.SecondaryButton(PhoneStrings.Get("LocalRunnerAdoptionTitle", "Move an unlinked runner to my account"));
            local.AutomationId = "home-local-runner-adoption";
            local.Clicked += async (_, _) => await Navigation.PushAsync(new LocalRunnerAdoptionPage(Coordinator, _runnerRoute));
            _runnerTools.Add(local);
        }
        _rosterRecovery = null;
        if (Coordinator.CanRetryLocalRunnerAdoption)
        {
            var retry = NativeTheme.SecondaryButton(LocalRunnerAdoptionPage.RecoveryAction(Coordinator));
            retry.AutomationId = "home-local-runner-adoption-retry";
            _rosterRecovery = retry;
            var retryOwner = Coordinator.LinkedRosterOwner;
            retry.Clicked += async (_, _) =>
            {
                if (!IsCurrentAppearanceGeneration(portableAppearance) || !_body.Contains(retry)
                    || !Coordinator.CanRetryLocalRunnerAdoption || Coordinator.LinkedRosterOwner != retryOwner) return;
                await RunAsync(() => Coordinator.RetryLocalRunnerAdoptionsAsync());
            };
            _body.Add(retry);
        }

        if (Coordinator.State.WorkspaceId is not null)
        {
            Button favorites = NativeTheme.SecondaryButton(
                PhoneStrings.Get("RosterMetadata", "Favorites and recent runners"));
            favorites.AutomationId = "home-roster-favorites";
            favorites.Clicked += async (_, _) => await Navigation.PushAsync(new RosterFavoritesPage(Coordinator));
            _runnerTools.Add(favorites);
        }

        Button refreshLocal = NativeTheme.SecondaryButton(
            PhoneStrings.Get("HomeRefreshLocalRunners", "Refresh device list"));
        _localRefreshButton = refreshLocal;
        refreshLocal.AutomationId = "home-refresh-local-runners";
        refreshLocal.Clicked += async (_, _) =>
        {
            if (!IsCurrentAppearanceGeneration(portableAppearance) || !_runnerTools.Contains(refreshLocal)) return;
            await RunAsync(async () =>
            {
                _savedRunnerFeedback = null;
                _portableExportRetry = false;
                var runner = Coordinator.State;
                if (runner.IsDirty || runner.ConflictState is not null)
                {
                    _homeTransferFeedback = runner.ConflictState is not null
                        ? PhoneStrings.Get("HomeRefreshRunnerConflict", "Resolve this runner’s sync conflict, then refresh the runner list.")
                        : PhoneStrings.Get("HomeRefreshUnsavedRunner", "Save your changes to this runner, then refresh the runner list.");
                    RefreshFeedback();
                    return;
                }
                _homeTransferFeedback = null;
                _localRefreshInProgress = true;
                UpdateHomeTransferControls();
                RefreshFeedback();
                try
                {
                    await Coordinator.RefreshLocalRunnersAsync();
                }
                catch (OperationCanceledException)
                {
                    if (IsCurrentAppearanceGeneration(portableAppearance))
                        _homeTransferFeedback = PhoneStrings.Get("HomeRefreshCanceled", "Refresh canceled. You can refresh the runner list again.");
                    throw;
                }
                catch
                {
                    if (IsCurrentAppearanceGeneration(portableAppearance))
                        _homeTransferFeedback = PhoneStrings.Get("HomeRefreshFailed", "The runner list could not be refreshed. Tap Refresh device list to try again.");
                    throw;
                }
                finally
                {
                    _localRefreshInProgress = false;
                }
            });
        };
        _runnerTools.Add(refreshLocal);


        UpdateHomeTransferControls();
        RefreshFeedback();
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        PublishApi36ProofState();
#endif
    }

    private void AddSavedRunnerRow(OpenWorkspaceState workspace)
    {
        Button button = NativeTheme.ReadingButton(PhoneStrings.RunnerName(workspace.Name, workspace.Alias));
        // Target the actual clickable control without names or other display data.
        button.AutomationId = "home-open-runner-" + Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(workspace.Id.Value))).ToLowerInvariant();
        long appearance = CaptureAppearanceGeneration();
        var rosterOwner = Coordinator.State.Session.OwnerContext;
        bool CurrentScope() => IsCurrentAppearanceGeneration(appearance)
            && Coordinator.State.Session.OwnerContext == rosterOwner;
        bool CurrentRow() => CurrentScope() && IsCurrentRosterButton(button)
            && Coordinator.State.OpenWorkspaces.Any(row => ReferenceEquals(row, workspace));
        void ShowOutcome(string message)
        {
            if (!CurrentScope() || !IsCurrentRosterButton(button)) return;
            _savedRunnerFeedback = new(CurrentScope, message);
            RefreshFeedback();
        }
        string Failed() => PhoneStrings.Get("HomeSavedRunnerOpenFailed",
            "Couldn’t open this runner. Under More runner actions, refresh the device list and try again.");
        string Changed() => PhoneStrings.Get("HomeSavedRunnerChanged",
            "Your runners changed. Under More runner actions, refresh the device list and try again.");

        button.Clicked += async (_, _) =>
        {
            if (!CurrentRow())
            {
                // A detached/old-owner control stays inert. If this button is
                // still on screen but its bound row was replaced, explain recovery.
                if (CurrentScope() && IsCurrentRosterButton(button)) ShowOutcome(Changed());
                return;
            }
            // RunAsync declines a claimed gate without invoking its callback.
            // A real row tap must still have an immediate, actionable outcome.
            if (IsPageActionRunning || Coordinator.State.IsBusy)
            {
                ShowOutcome(PhoneStrings.Get("HomeSavedRunnerBusy",
                    "Another action is running. Wait for it to finish, then tap the runner again."));
                return;
            }
            await RunAsync(async () =>
            {
                if (!CurrentRow())
                {
                    if (CurrentScope() && IsCurrentRosterButton(button)) ShowOutcome(Changed());
                    return;
                }
                using var progress = new NativeSavedRunnerOpenProgress();
                using var progressCancellation = new CancellationTokenSource();
                var opening = new SavedRunnerStatus(CurrentScope, Progress: progress);
                _savedRunnerOpening = opening;
                _savedRunnerFeedback = null;
                RefreshFeedback();
                Task progressUpdates = UpdateSavedRunnerProgressAsync(opening, progressCancellation.Token);
                try
                {
                    await Task.Yield();
                    if (!CurrentScope() || !IsCurrentRosterButton(button)) return;
                    if (!CurrentRow())
                    {
                        ShowOutcome(Changed());
                        return;
                    }
                    NativeWorkspaceActivationReceipt? activation;
                    string? refusal;
                    try
                    {
                        activation = await Coordinator.SwitchWorkspaceAsync(workspace);
                        refusal = activation is null ? PhoneStrings.RunnerDisplayRefusal(Coordinator.State.Error) : null;
                    }
                    catch (InvalidOperationException error) when (PhoneStrings.RunnerDisplayRefusal(error.Message) is { } reason)
                    {
                        activation = null;
                        refusal = reason;
                    }
                    if (!CurrentScope() || !IsCurrentRosterButton(button)) return;
                    if (activation?.Matches(Coordinator.State, NativeWorkspaceActivationKind.WorkspaceSwitch) == true
                        && string.Equals(activation.WorkspaceId.Value, workspace.Id.Value, StringComparison.Ordinal))
                    {
                        // Keep opening feedback until navigation itself completes.
                        using (NativeSavedRunnerOpenProgress.BeginStage("saved-open-navigation"))
                            await Shell.Current.GoToAsync(_runnerRoute);
                        if (CurrentScope() && ReferenceEquals(Shell.Current.CurrentPage, this))
                            ShowOutcome(Failed());
                    }
                    else
                    {
                        ShowOutcome(refusal ?? (Failed() + "\n" + SavedRunnerOpeningMessage(progress, failed: true)));
                        if (refusal is not null)
                        {
                            bool settings = await DisplayAlertAsync(
                                PhoneStrings.Get("RunnerDisplayUnavailableTitle", "Runner unavailable"), refusal,
                                PhoneStrings.Get("ApplicationSettings", "Settings"),
                                PhoneStrings.Get("RunnerDisplayBack", "Back to saved runners"));
                            if (settings && CurrentScope())
                                await Navigation.PushAsync(new ApplicationSettingsPage(Coordinator));
                        }
                    }
                }
                catch
                {
                    if (!CurrentScope() || !IsCurrentRosterButton(button)) return;
                    // Includes canceled or failed navigation. RunAsync retains its
                    // existing exception handling; the roster keeps a recovery step.
                    ShowOutcome(Failed() + "\n" + SavedRunnerOpeningMessage(progress, failed: true));
                    throw;
                }
                finally
                {
                    progressCancellation.Cancel();
                    await progressUpdates;
                    // A late completion must not clear a newer appearance's work.
                    if (ReferenceEquals(_savedRunnerOpening, opening))
                        _savedRunnerOpening = null;
                    if (CurrentScope()) RefreshFeedback();
                }
            });
        };
        var row = new VerticalStackLayout { Spacing = 6 };
        row.Add(button);
        row.Add(CreateDeleteButton(workspace, "home-delete-runner"));
        _body.Add(NativeTheme.Card(row));
    }

    private bool IsCurrentRosterButton(Button button)
    {
        Element? current = button;
        while (current is not null && !ReferenceEquals(current, _body)) current = current.Parent;
        return ReferenceEquals(current, _body);
    }

    private void ClearFeedback()
    {
        foreach (var progress in _feedback.OfType<ActivityIndicator>()) progress.IsRunning = false;
        _feedback.Clear();
        _feedback.IsVisible = false;
    }

    private void RetireSavedRestoreRead()
    {
        _clearSavedImportFeedback?.Invoke();
        _clearSavedImportFeedback = null;
        _savedRestoreReadCancellation?.Cancel();
        _savedRestoreReadCancellation?.Dispose();
        _savedRestoreReadCancellation = null;
        if (_savedRestoreButton is { } button) button.IsEnabled = false;
        _savedRestoreButton = null;
    }

    private void AddSavedRestoreSection()
    {
        var section = new VerticalStackLayout { Spacing = 8, AutomationId = "home-saved-restore" };
        section.IsVisible = false;
        _body.Add(section);
        var cancellation = new CancellationTokenSource();
        _savedRestoreReadCancellation = cancellation;
        _savedRestoreReadTask = ReadSavedRestoreSectionAsync(section, cancellation.Token, CaptureAppearanceGeneration());
    }

    private async Task ReadSavedRestoreSectionAsync(VerticalStackLayout section, CancellationToken ct, long appearance)
    {
        bool Current() => !ct.IsCancellationRequested && IsCurrentAppearanceGeneration(appearance) && _body.Contains(section);
        try
        {
            var availability = await Coordinator.ReadSavedRestoreAvailabilityAsync(ct);
            if (!Current() || !Coordinator.IsSavedRestoreAvailabilityCurrent(availability)) return;
            section.Clear();
            section.IsVisible = true;
            bool canSyncSaved = Coordinator.ShouldOfferSavedRunnerSync;
            if (canSyncSaved)
                AddSavedRunnerSyncControl(section, availability, Current, ct);
            foreach (var original in availability.SavedImports)
                AddSavedImportCheck(section, availability, original, Current, ct);
            if (availability.HasPending == false)
            {
                section.IsVisible = canSyncSaved || availability.SavedImports.Count > 0;
                return;
            }
            if (availability.HasPending is null)
            {
                var restore = new VerticalStackLayout { Spacing = 8 };
                section.Add(restore);
                ShowSavedRestoreUnavailable(restore, Current);
                return;
            }
            var detail = NativeTheme.Body(PhoneStrings.Get("HomeImportRecoveryDetail",
                "Continue the original import from this device's saved data, or check whether an earlier restore finished."), NativeTheme.Muted);
            detail.AutomationId = "home-saved-restore-detail";
            section.Add(detail);
            var check = NativeTheme.SecondaryButton(PhoneStrings.Get("ResumeInterruptedImport", "Resume interrupted import"));
            check.AutomationId = "home-check-saved-restore";
            _savedRestoreButton = check;
            check.Clicked += async (_, _) =>
            {
                if (!Current() || !ReferenceEquals(_savedRestoreButton, check)
                    || !Coordinator.IsSavedRestoreAvailabilityCurrent(availability)) return;
                await RunAsync(async () =>
                {
                    if (!Current() || !ReferenceEquals(_savedRestoreButton, check)
                        || !Coordinator.IsSavedRestoreAvailabilityCurrent(availability)) return;
                    check.IsEnabled = false;
                    check.Text = PhoneStrings.Get("ResumingInterruptedImport", "Resuming interrupted import…");
                    var progress = NativeTheme.WithColors(new ActivityIndicator
                    {
                        AutomationId = "home-saved-restore-progress",
                        IsRunning = true,
                        Color = NativeTheme.Text,
                        HeightRequest = 28
                    }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
                    var status = NativeTheme.Body(PhoneStrings.Get("HomeImportRecoveryChecking",
                        "Checking your saved runner and its rules…\nThis may take a while."));
                    status.AutomationId = "home-saved-restore-status";
                    ClearFeedback();
                    _feedback.Add(status);
                    _feedback.Add(progress);
                    _feedback.IsVisible = true;
                    void RetireProgress()
                    {
                        progress.IsRunning = false;
                        // A late completion removes only its own controls. Other
                        // feedback may already belong to a newer action or view.
                        bool ownedFeedback = _feedback.Contains(progress) || _feedback.Contains(status);
                        _feedback.Remove(progress);
                        _feedback.Remove(status);
                        if (ownedFeedback && _feedback.Children.Count == 0) _feedback.IsVisible = false;
                    }
                    void OnRecoveryChanged(object? sender, EventArgs args)
                    {
                        if (IsCurrentAppearanceGeneration(appearance)
                            && Coordinator.IsSavedRestoreAvailabilityCurrent(availability)) return;
                        Dispatcher.Dispatch(RetireProgress);
                    }
                    Coordinator.Changed += OnRecoveryChanged;
                    try
                    {
                        // Show pinned feedback before recovery setup can occupy this frame.
                        await Task.Yield();
                        if (!Current() || !ReferenceEquals(_savedRestoreButton, check)
                            || !Coordinator.IsSavedRestoreAvailabilityCurrent(availability)) return;
                        // This existing route reconciles original outcomes and may finish
                        // the original interrupted import from retained data.
                        await Coordinator.CheckSavedPortableImportsAsync(ct);
                    }
                    finally
                    {
                        Coordinator.Changed -= OnRecoveryChanged;
                        RetireProgress();
                    }
                });
            };
            section.Add(check);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (Current()) { section.IsVisible = true; ShowSavedRestoreUnavailable(section, Current); }
        }
    }

    private void AddSavedImportCheck(VerticalStackLayout section, NativeSavedRestoreAvailability availability,
        Chummer.Android.Platform.AndroidRuleEnvironmentTransferJournal.PendingRestore original,
        Func<bool> current, CancellationToken ct)
    {
        var proof = original.PortableImport;
        string? checkedMessage = Coordinator.SavedPortableImportCheckMessage(availability, original);
        string description = proof is null
            ? PhoneStrings.Get("SavedImportLegacy", "An earlier import has no exact saved review binding. Keep this device’s data and the original file for support. Do not import it again.")
            : checkedMessage is not null ? proof.Name
            : PhoneStrings.Format("SavedImportSelection", "{0} · Local save unconfirmed",
                proof.Name);
        var detail = NativeTheme.Body(description, NativeTheme.Muted);
        detail.AutomationId = "home-saved-import-detail-" + original.OperationId.ToString("N");
        section.Add(detail);
        var reference = NativeTheme.Body(PhoneStrings.Format("SavedImportReference", "Import reference: {0}", original.OperationId), NativeTheme.Muted);
        section.Add(reference);
        // Keep the result beside the exact import, outside the shared headline
        // that may currently explain an unrelated export or runner blocker.
        if (checkedMessage is not null)
        {
            var result = NativeTheme.Body(checkedMessage);
            result.AutomationId = "home-saved-import-result-" + original.OperationId.ToString("N");
            SemanticProperties.SetDescription(result, description + ". " + reference.Text + ". " + checkedMessage);
            section.Add(result);
        }
        long appearance = CaptureAppearanceGeneration();
        var check = NativeTheme.SecondaryButton(PhoneStrings.Get("SavedImportCheck", "Check if this runner was saved"));
        Button? resume = null;
        Button? acknowledge = null;
        if (Coordinator.CanAcknowledgeSavedPortableImport(availability, original))
        {
            acknowledge = NativeTheme.SecondaryButton(PhoneStrings.Get("SavedImportAcknowledge", "Acknowledge verified import"));
            acknowledge.AutomationId = "home-acknowledge-saved-import-" + original.OperationId.ToString("N");
            SemanticProperties.SetDescription(acknowledge, acknowledge.Text + ". " + description + ". " + reference.Text);
            section.Add(acknowledge);
            var acknowledgeButton = acknowledge;
            acknowledge.Clicked += async (_, _) => await RunImportActionAsync(acknowledgeButton, resuming: false, acknowledging: true);
        }
        if (Coordinator.CanResumeSavedPortableImport(availability, original))
        {
            resume = NativeTheme.SecondaryButton(PhoneStrings.Get("SavedImportResumeOriginal", "Resume only this original import"));
            resume.AutomationId = "home-resume-original-import-" + original.OperationId.ToString("N");
            SemanticProperties.SetDescription(resume, resume.Text + ". " + description + ". " + reference.Text);
            section.Add(resume);
            var resumeButton = resume;
            resume.Clicked += async (_, _) => await RunImportActionAsync(resumeButton, resuming: true);
        }
        check.AutomationId = "home-check-saved-import-" + original.OperationId.ToString("N");
        SemanticProperties.SetDescription(check, check.Text + ". " + description + ". " + reference.Text);
        section.Add(check);
        check.Clicked += async (_, _) => await RunImportActionAsync(check, resuming: false);

        bool CurrentRow(Button button) => !ct.IsCancellationRequested && current()
            && IsCurrentAppearanceGeneration(appearance) && section.Contains(button)
            && Coordinator.IsSavedRestoreAvailabilityCurrent(availability);

        async Task RunImportActionAsync(Button button, bool resuming, bool acknowledging = false)
        {
            if (!CurrentRow(button) || !button.IsEnabled) return;
            await RunAsync(async () =>
            {
                // A refused page-gate claim must leave the controls unchanged.
                if (!CurrentRow(button) || !button.IsEnabled
                    || resuming && !Coordinator.CanResumeSavedPortableImport(availability, original)
                    || acknowledging && !Coordinator.CanAcknowledgeSavedPortableImport(availability, original)) return;
                string idleText = button.Text;
                string idleDescription = SemanticProperties.GetDescription(button);
                check.IsEnabled = false;
                if (resume is not null) resume.IsEnabled = false;
                if (acknowledge is not null) acknowledge.IsEnabled = false;
                if (acknowledging) button.Text = PhoneStrings.Get("SavedImportAcknowledging", "Acknowledging this verified import…");
                else if (resuming) button.Text = PhoneStrings.Get("SavedImportResuming", "Resuming only this original import…");
                SemanticProperties.SetDescription(button, button.Text + ". " + description + ". " + reference.Text);
                var status = NativeTheme.Body(acknowledging
                    ? PhoneStrings.Get("SavedImportAcknowledging", "Acknowledging this verified import…")
                    : resuming
                    ? PhoneStrings.Get("SavedImportResumeProgress", "Continuing only this original import using this device’s saved data…\nThis may take a while. Do not import the file again.")
                    : PhoneStrings.Get("SavedImportChecking", "Checking whether this runner was saved on this device…"));
                status.AutomationId = acknowledging ? "home-acknowledge-saved-import-status-" + original.OperationId.ToString("N")
                    : resuming ? "home-resume-original-import-status-" + original.OperationId.ToString("N")
                    : "home-saved-import-status";
                SemanticProperties.SetDescription(status, status.Text + ". " + reference.Text);
                var progress = NativeTheme.WithColors(new ActivityIndicator
                {
                    AutomationId = acknowledging ? "home-acknowledge-saved-import-progress-" + original.OperationId.ToString("N")
                        : resuming ? "home-resume-original-import-progress-" + original.OperationId.ToString("N")
                        : "home-saved-import-progress",
                    IsRunning = true, Color = NativeTheme.Text, HeightRequest = 28
                }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
                // Keep working feedback beside the tapped action, independent of
                // the shared headline and its unrelated runner/export notices.
                var feedback = new VerticalStackLayout { Spacing = 8 };
                feedback.Add(status); feedback.Add(progress);
                section.Insert(section.Children.IndexOf(button) + 1, feedback);
                void RetireProgress()
                {
                    progress.IsRunning = false;
                    section.Remove(feedback);
                    if (_clearSavedImportFeedback == RetireProgress) _clearSavedImportFeedback = null;
                }
                _clearSavedImportFeedback = RetireProgress;
                void Changed(object? sender, EventArgs args)
                {
                    if (CurrentRow(button)) return;
                    Dispatcher.Dispatch(RetireProgress);
                }
                Coordinator.Changed += Changed;
                using var cancellation = ct.Register(() => Dispatcher.Dispatch(RetireProgress));
                try
                {
                    // Paint the admitted state before recovery setup occupies the frame.
                    await Task.Yield();
                    if (!CurrentRow(button)) return;
                    if (acknowledging) await Coordinator.AcknowledgeSavedPortableImportAsync(availability, original, ct);
                    else if (resuming) await Coordinator.ResumeSavedPortableImportAsync(availability, original, ct);
                    else await Coordinator.CheckSavedPortableImportAsync(availability, original, ct);
                }
                finally
                {
                    Coordinator.Changed -= Changed;
                    RetireProgress();
                    if (CurrentRow(check))
                    {
                        button.Text = idleText;
                        SemanticProperties.SetDescription(button, idleDescription);
                        check.IsEnabled = true;
                        // Eligibility is consumed by the coordinator. Cancellation
                        // before admission may retain it; an uncertain dispatch cannot.
                        if (resume is not null) resume.IsEnabled = Coordinator.CanResumeSavedPortableImport(availability, original);
                        if (acknowledge is not null) acknowledge.IsEnabled = Coordinator.CanAcknowledgeSavedPortableImport(availability, original);
                    }
                }
            });
        }
    }

    private void AddSavedRunnerSyncControl(VerticalStackLayout section, NativeSavedRestoreAvailability availability,
        Func<bool> current, CancellationToken ct)
    {
        var sync = NativeTheme.SecondaryButton(PhoneStrings.Get("SyncSavedRunner", "Sync saved runner"));
        sync.AutomationId = "home-sync-saved-runner";
        var original = Coordinator.State;
        long activation = Coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration;
        bool Current() => current() && sync.IsEnabled && section.Contains(sync)
            && Coordinator.ShouldOfferSavedRunnerSync && Coordinator.IsSavedRestoreAvailabilityCurrent(availability)
            && Coordinator.State.WorkspaceId == original.WorkspaceId
            && Coordinator.State.ContentRevision == original.ContentRevision
            && Coordinator.State.SavedRevision == original.SavedRevision
            && Coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration == activation;
        sync.Clicked += async (_, _) =>
        {
            if (!Current()) return;
            await RunAsync(async () =>
            {
                if (!Current()) return;
                sync.IsEnabled = false;
                await Coordinator.SyncSavedRunnerAsync(ct);
            });
        };
        section.Add(sync);

        if (Coordinator.CurrentSavedRunnerSyncConflict is not { } conflict) return;
        var review = NativeTheme.SecondaryButton(PhoneStrings.Get("SyncReviewOnline", "Review online update"));
        review.AutomationId = "home-sync-review-online";
        long appearance = CaptureAppearanceGeneration();
        bool CurrentConflict() => current() && !ct.IsCancellationRequested && section.Contains(review)
            && IsCurrentAppearanceGeneration(appearance) && Coordinator.IsSavedRestoreAvailabilityCurrent(availability)
            && Coordinator.IsSavedRunnerSyncConflictCurrent(conflict);
        review.Clicked += (_, _) =>
        {
            if (CurrentConflict() && review.IsEnabled && !IsPageActionRunning)
                SavedRunnerOnlineReviewNavigation = NavigateAsync();
        };
        section.Add(review);

        async Task NavigateAsync()
        {
            RunnerSessionCoordinator.SavedRunnerOnlineReviewTarget? target = null;
            await RunAsync(async () =>
            {
                if (!CurrentConflict() || !review.IsEnabled) return;
                review.IsEnabled = false;
                review.Text = PhoneStrings.Get("SyncReviewOnlineLoading", "Checking the online update…");
                var result = await Coordinator.LoadSavedRunnerOnlineReviewAsync(conflict, CurrentConflict, ct);
                if (!CurrentConflict()) return;
                target = result.Target;
                if (target is null)
                    await DisplayAlertAsync("Chummer", result.Failure ?? RunnerSessionCoordinator.SavedRunnerOnlineReviewUnavailable, "OK");
            });
            // RunAsync has rendered the newly admitted ordinary roster. Only
            // locate its existing row; the user must start and confirm its review.
            if (target is not null) await FocusSavedRunnerOnlineReviewAsync(target, appearance);
        }
    }

    private async Task FocusSavedRunnerOnlineReviewAsync(
        RunnerSessionCoordinator.SavedRunnerOnlineReviewTarget target, long appearance)
    {
        bool Current() => IsCurrentAppearanceGeneration(appearance) && !IsPageActionRunning && target.IsCurrent();
        if (!Current()) return;
        int index = -1;
        for (int candidate = 0; candidate < target.Roster.Count; candidate++)
            if (ReferenceEquals(target.Roster[candidate], target.Character)) { index = candidate; break; }
        if (index >= 0) _showOnlineRunnerPage?.Invoke(index / OnlineRunnersPerPage);
        var rows = _onlineRunnerRows;
        var render = _onlineRunnerRender;
        var matches = rows?.Children.OfType<Button>().Where(candidate =>
            candidate.AutomationId == "home-online-rule-review-" + target.Character.WorkspaceId).Take(2).ToArray();
        var button = matches is { Length: 1 } ? matches[0] : null;
        if (!Current()) return;
        if (index < 0 || button is not { IsEnabled: true })
        {
            await DisplayAlertAsync("Chummer", RunnerSessionCoordinator.SavedRunnerOnlineReviewUnavailable, "OK");
            return;
        }
        bool CurrentRow() => Current() && ReferenceEquals(_onlineRunnerRows, rows)
            && ReferenceEquals(_onlineRunnerRender, render) && IsCurrentRosterButton(button) && button.IsEnabled;
        await Task.Yield();
        if (!CurrentRow()) return;
        try
        {
            if (_homeScroll.Handler is not null)
                await _homeScroll.ScrollToAsync(button, ScrollToPosition.Center, animated: false);
            if (!CurrentRow()) return;
            button.Focus();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (CurrentRow())
                await DisplayAlertAsync("Chummer", RunnerSessionCoordinator.SavedRunnerOnlineReviewUnavailable, "OK");
        }
    }


    private void ShowSavedRestoreUnavailable(VerticalStackLayout section, Func<bool> current)
    {
        section.Clear();
        var status = NativeTheme.Body(PhoneStrings.Get("HomeRestoreUnavailable",
            "Could not check for unfinished imports or restores. Your saved data is unchanged."), NativeTheme.Muted);
        status.AutomationId = "home-saved-restore-unavailable";
        section.Add(status);
        var retry = NativeTheme.SecondaryButton(PhoneStrings.Get("HomeRestoreReload", "Reload restore status"));
        retry.AutomationId = "home-reload-restore-status";
        retry.Clicked += async (_, _) =>
        {
            if (current()) await RunAsync(() => Task.CompletedTask);
        };
        section.Add(retry);
    }

    private Button? _portableExportButton;
    private Button? _localRefreshButton;
    private bool _portableExportInProgress;
    private CancellationTokenSource? _portableExportPreparation;
    private NativePortableExportStage _portableExportStage;
    private bool _localRefreshInProgress;
    private sealed record SavedRunnerStatus(Func<bool> IsCurrent, string? Message = null,
        NativeSavedRunnerOpenProgress? Progress = null);

    private async Task UpdateSavedRunnerProgressAsync(SavedRunnerStatus opening, CancellationToken token)
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), token);
                if (!ReferenceEquals(_savedRunnerOpening, opening) || !opening.IsCurrent()) return;
                // Update only the existing status. Do not rebuild roster/import controls
                // or allow a late callback to touch a different appearance/owner/open.
                Label? label = _feedback.Children.OfType<Label>()
                    .FirstOrDefault(item => item.AutomationId == "home-opening-runner-status");
                if (label is null || opening.Progress is null) continue;
                string message = SavedRunnerOpeningMessage(opening.Progress);
                label.Text = message;
                SemanticProperties.SetDescription(label, message);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private static string SavedRunnerOpeningMessage(NativeSavedRunnerOpenProgress progress, bool failed = false)
    {
        var snapshot = progress.Snapshot();
        string phase = snapshot.Phase switch
        {
            "rules" => PhoneStrings.Get("SavedRunnerOpenRules", "Checking this runner's frozen rules…"),
            "history" => PhoneStrings.Get("SavedRunnerOpenHistory", "Checking saved character history…"),
            "verification" => PhoneStrings.Get("SavedRunnerOpenVerification", "Verifying the saved runner is still current…"),
            "controls" => PhoneStrings.Get("SavedRunnerOpenControls", "Preparing runner controls…"),
            "play" => PhoneStrings.Get("SavedRunnerOpenPlay", "Restoring play settings…"),
            "navigation" => PhoneStrings.Get("SavedRunnerOpenNavigation", "Opening the runner sheet…"),
            "reading" => PhoneStrings.Get("SavedRunnerOpenReading", "Reading the saved runner…"),
            _ => PhoneStrings.Get("SavedRunnerOpenWaiting", "Waiting to open the saved runner…")
        };
        string detail = string.Format(System.Globalization.CultureInfo.CurrentCulture,
            PhoneStrings.Get("SavedRunnerOpenElapsed", "{0} ({1} s elapsed)"), phase, snapshot.Seconds);
        if (failed)
            return string.Format(System.Globalization.CultureInfo.CurrentCulture,
                PhoneStrings.Get("SavedRunnerOpenLastStep", "Last opening step: {0}"), detail);
        if (snapshot.Slow)
            detail += "\n" + PhoneStrings.Get("SavedRunnerOpenSlow",
                "Still working. Keep the app open and wait for this check to finish; do not tap the runner again.");
        return PhoneStrings.Get("OpeningSavedRunner", "Opening saved runner…") + "\n" + detail;
    }
    private SavedRunnerStatus? _savedRunnerOpening;
    private SavedRunnerStatus? _savedRunnerFeedback;
    private bool _portableExportRetry;
    private string? _homeTransferFeedback;
    private string? _announcedTransferFeedback;

    protected override void OnPageActionAvailabilityChanged()
    {
        if (!IsCurrentAppearanceGeneration(CaptureAppearanceGeneration())
            || _portableExportButton is null || !_runnerTools.Contains(_portableExportButton)) return;
        UpdateHomeTransferControls();
        RefreshFeedback();
    }

    private void UpdateHomeTransferControls()
    {
        bool available = !IsPageActionRunning && !Coordinator.State.IsBusy;
        if (_rosterRecovery is { } retry)
            retry.IsVisible = available && Coordinator.CanRetryLocalRunnerAdoption;
        foreach (var (button, eligible) in _runnerActionButtons)
            button.IsEnabled = available && eligible;
        if (_portableExportButton is { } export)
        {
            export.IsEnabled = available && Coordinator.CanExportPortableRunner;
            export.Text = _portableExportInProgress ? PhoneStrings.Get("HomePortableExportPreparing", "Preparing export…") : PhoneStrings.Get("HomePortableExport", "Export runner with rules");
        }
        if (_localRefreshButton is { } refresh)
        {
            refresh.IsEnabled = available;
            refresh.Text = _localRefreshInProgress ? PhoneStrings.Get("HomeRefreshLocalRunnersProgress", "Refreshing local runners…")
                : PhoneStrings.Get("HomeRefreshLocalRunners", "Refresh device list");
        }
    }

    private string? PortableTransferStatusMessage()
    {
        if (_openingRunner) return PhoneStrings.Get("HomeLoading", "Opening your runners…");
        string? transfer = _portableExportInProgress
            ? PortableExportProgressMessage()
            : _localRefreshInProgress
                ? PhoneStrings.Get("HomeRefreshLocalRunnersExportWait", "Refreshing local runners… Export will be available when the refresh finishes.")
                : IsPageActionRunning || Coordinator.State.IsBusy
                    ? PhoneStrings.Get("HomePortableExportBusy", "Another action is in progress. Finish it before exporting a portable runner.")
                    : _homeTransferFeedback;
        if (_toolsExpanded && Coordinator.State.WorkspaceId is not null && !IsPageActionRunning && !Coordinator.State.IsBusy
            && Coordinator.PortableRunnerExportUnavailableReason is { } unavailable)
            transfer = string.IsNullOrWhiteSpace(transfer) ? unavailable : transfer + "\n\n" + unavailable;
        return transfer;
    }

    private string PortableExportProgressMessage()
    {
        if (_portableExportPreparation is null)
            return PhoneStrings.Get("HomePortableExportDestination", "Saving through Android Files…");
        if (_portableExportPreparation.IsCancellationRequested)
            return PhoneStrings.Get("HomePortableExportStopping", "Canceling export preparation…");
        return _portableExportStage switch
        {
            NativePortableExportStage.WaitingForRunner => PhoneStrings.Get("HomePortableExportWaitingForRunner", "Waiting for the current runner operation to finish…"),
            NativePortableExportStage.PreparingFile => PhoneStrings.Get("HomePortableExportPreparingFile", "Preparing the runner file… Android Files will open when it is ready."),
            _ => PhoneStrings.Get("HomePortableExportPreparingRules", "Checking the saved runner and collecting frozen rules… Large rule sets can take several minutes. You can cancel preparation.")
        };
    }

    private async Task ExportPortableRunnerFromHomeAsync(Button button, long appearance)
    {
        if (!IsCurrentAppearanceGeneration(appearance) || !_runnerTools.Contains(button)) return;
        await RunAsync(async () =>
        {
            using var preparation = new CancellationTokenSource();
            _portableExportPreparation = preparation;
            _portableExportStage = NativePortableExportStage.WaitingForRunner;
            _portableExportInProgress = true;
            _savedRunnerFeedback = null;
            _portableExportRetry = false;
            _homeTransferFeedback = null;
            UpdateHomeTransferControls();
            RefreshFeedback();
            try
            {
                // Let the progress text render before local export preparation starts.
                var selected = new NativePortableExportSelection(Coordinator.State);
                await Task.Yield();
                if (!IsCurrentAppearanceGeneration(appearance)) return;
                if (!selected.Matches(Coordinator.State))
                    throw new OperationCanceledException("The original export context changed.");
                // Progress posts back to this UI context. Ignore late reports after
                // cancellation, navigation, a successor export, or picker dispatch.
                var progress = new Progress<NativePortableExportStage>(stage =>
                {
                    if (!IsCurrentAppearanceGeneration(appearance)
                        || !ReferenceEquals(_portableExportPreparation, preparation)
                        || preparation.IsCancellationRequested || !selected.Matches(Coordinator.State)
                        || _portableExportStage == stage) return;
                    _portableExportStage = stage;
                    Label? status = _feedback.Children.OfType<Label>()
                        .FirstOrDefault(item => item.AutomationId == "home-portable-export-status");
                    if (status is null || PortableTransferStatusMessage() is not { } message) return;
                    status.Text = message;
                    SemanticProperties.SetDescription(status, message);
                });
                bool exported = await Coordinator.ExportPortableRunnerAsync(() =>
                {
                    if (!IsCurrentAppearanceGeneration(appearance))
                        preparation.Cancel();
                    preparation.Token.ThrowIfCancellationRequested();
                    _portableExportPreparation = null;
                    RefreshFeedback();
                }, preparation.Token, progress);
                if (IsCurrentAppearanceGeneration(appearance))
                {
                    _homeTransferFeedback = ReadableNotice;
                    _portableExportRetry = !exported;
                }
            }
            catch (OperationCanceledException) when (preparation.IsCancellationRequested)
            {
                if (IsCurrentAppearanceGeneration(appearance))
                    _homeTransferFeedback = PhoneStrings.Get("HomePortableExportStopped", "Export preparation canceled.");
            }
            catch (OperationCanceledException)
            {
                if (IsCurrentAppearanceGeneration(appearance))
                {
                    _homeTransferFeedback = PhoneStrings.Get("HomePortableExportCanceled", "Portable export canceled or the runner changed. Check the selected file before trying again.");
                    _portableExportRetry = true;
                }
                throw;
            }
            catch
            {
                if (IsCurrentAppearanceGeneration(appearance))
                {
                    _homeTransferFeedback = PhoneStrings.Get("HomePortableExportFailed", "Could not complete portable export. Check the selected file, then try exporting again. If the runner changed, reopen it first.");
                    _portableExportRetry = true;
                }
                throw;
            }
            finally
            {
                _portableExportPreparation = null;
                _portableExportInProgress = false;
            }
        });
    }

    private void RefreshFeedback()
    {
        ClearFeedback();
        ShowPortableSavedRunnerRow();
        // Confirmation/adoption can outlive the modal return or another Home
        // appearance. This is display state only; Core owns the single-use
        // review, journal and atomic write. Never imply a completed import here.
        if (_portableConfirmationReview is { } review && Coordinator.IsPortableOwnerCurrent(review))
        {
            var status = NativeTheme.Body(review.ConfirmationStatus
                + "\n" + PhoneStrings.Get("HomePortableImportWait", "Do not import the file again while this finishes."));
            status.AutomationId = "home-portable-confirm-status";
            _feedback.Add(status);
            _feedback.Add(NativeTheme.WithColors(new ActivityIndicator
            {
                AutomationId = "home-portable-confirm-progress",
                IsRunning = true,
                Color = NativeTheme.Text,
                HeightRequest = 28
            }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty));
            _feedback.IsVisible = true;
            return;
        }
        if (_savedRunnerOpening is { } openingStatus && openingStatus.IsCurrent())
        {
            string opening = openingStatus.Progress is { } progress
                ? SavedRunnerOpeningMessage(progress)
                : PhoneStrings.Get("OpeningSavedRunner", "Opening saved runner…");
            var status = NativeTheme.Body(opening);
            status.AutomationId = "home-opening-runner-status";
            SemanticProperties.SetDescription(status, opening);
            _feedback.Add(status);
            _feedback.Add(NativeTheme.WithColors(new ActivityIndicator
            {
                AutomationId = "home-opening-runner-progress",
                IsRunning = true,
                Color = NativeTheme.Text,
                HeightRequest = 28
            }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty));
            _feedback.IsVisible = true;
            return;
        }
        if (_savedRunnerFeedback is { } runnerFeedback && runnerFeedback.IsCurrent())
        {
            var status = NativeTheme.Body(runnerFeedback.Message!);
            status.AutomationId = "home-saved-runner-outcome";
            SemanticProperties.SetDescription(status, runnerFeedback.Message!);
            _feedback.Add(status);
            _feedback.IsVisible = true;
            // A saved-runner outcome must not hide a current export blocker.
        }
        if (!IsPageActionRunning && !Coordinator.State.IsBusy && !_portableExportInProgress)
        {
            try
            {
                if (Coordinator.PortableExportPending is { } pending && Coordinator.CanAcknowledgePortableExport(pending))
                {
                    long appearance = CaptureAppearanceGeneration();
                    var acknowledge = NativeTheme.SecondaryButton(PhoneStrings.Get("HomePortableFilesChecked", "I’ve checked Files"));
                    acknowledge.AutomationId = "home-acknowledge-portable-export";
                    acknowledge.Clicked += async (_, _) =>
                    {
                        if (!IsCurrentAppearanceGeneration(appearance) || !_feedback.Contains(acknowledge)) return;
                        await RunAsync(async () =>
                        {
                            await Coordinator.AcknowledgePortableExportAsync(pending);
                            _homeTransferFeedback = ReadableNotice;
                            _portableExportRetry = true;
                        });
                    };
                    _feedback.Add(acknowledge);
                }
            }
            catch (IOException) { /* Availability below reports unresolved storage. */ }
            catch (UnauthorizedAccessException) { }
        }
        string? transfer = PortableTransferStatusMessage();
        if (transfer is not null)
        {
            var status = NativeTheme.Body(transfer);
            status.AutomationId = "home-portable-export-status";
            SemanticProperties.SetDescription(status, transfer);
            _feedback.Add(status);
            if (_portableExportInProgress)
            {
                _feedback.Add(NativeTheme.WithColors(new ActivityIndicator
                {
                    AutomationId = "home-portable-export-progress", IsRunning = true,
                    Color = NativeTheme.Text, HeightRequest = 28
                }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty));
                if (_portableExportPreparation is { IsCancellationRequested: false } preparation)
                {
                    var cancel = NativeTheme.ReadingButton(PhoneStrings.Get("Cancel", "Cancel"));
                    cancel.AutomationId = "home-portable-export-cancel";
                    cancel.Clicked += (_, _) =>
                    {
                        if (!_feedback.Contains(cancel) || !ReferenceEquals(_portableExportPreparation, preparation)) return;
                        preparation.Cancel();
                        RefreshFeedback();
                    };
                    _feedback.Add(cancel);
                }
            }
            if (!IsPageActionRunning && !Coordinator.State.IsBusy && _portableExportRetry
                && Coordinator.CanExportPortableRunner && _portableExportButton is { } export)
            {
                long appearance = CaptureAppearanceGeneration();
                var retry = NativeTheme.SecondaryButton(PhoneStrings.Get("HomePortableExportRetry", "Try portable export again"));
                retry.AutomationId = "home-retry-portable-export";
                retry.Clicked += async (_, _) =>
                {
                    if (_feedback.Contains(retry)) await ExportPortableRunnerFromHomeAsync(export, appearance);
                };
                _feedback.Add(retry);
            }
            if (!IsPageActionRunning && !Coordinator.State.IsBusy && !Coordinator.CanExportPortableRunner
                && Coordinator.State.WorkspaceId is not null)
            {
                long appearance = CaptureAppearanceGeneration();
                var open = NativeTheme.SecondaryButton(PhoneStrings.Get("HomeReviewCurrentRunner", "Open current runner"));
                open.AutomationId = "home-portable-export-open-runner";
                open.Clicked += async (_, _) =>
                {
                    if (IsCurrentAppearanceGeneration(appearance) && _feedback.Contains(open))
                        await RunAsync(() => Shell.Current.GoToAsync(_runnerRoute));
                };
                _feedback.Add(open);
            }
            _feedback.IsVisible = true;
            if (_announcedTransferFeedback != transfer)
            {
                _announcedTransferFeedback = transfer;
                try { SemanticScreenReader.Default.Announce(transfer); }
                catch (NotImplementedException) { } // Headless managed interaction host.
                catch (FeatureNotSupportedException) { }
            }
            if (!HasUnsavedWorkspaceSwitchNotice) return;
        }
        else
        {
            _announcedTransferFeedback = null;
        }
        var state = Coordinator.State;
        if (PhoneStrings.IsRedundantRosterNotice(Coordinator.Notice, state.OpenWorkspaces.Count)) return;
        string? notice = ReadableNotice;
        if (string.IsNullOrWhiteSpace(notice)) return;
        bool unsavedSwitch = HasUnsavedWorkspaceSwitchNotice;
        var label = NativeTheme.Body(notice);
        label.AutomationId = "home-action-notice";
        _feedback.Add(label);
        if (unsavedSwitch)
        {
            long appearance = CaptureAppearanceGeneration();
            var open = NativeTheme.SecondaryButton(PhoneStrings.Get("HomeReviewCurrentRunner", "Open current runner"));
            open.AutomationId = "home-review-current-runner";
            open.Clicked += async (_, _) => await RunAsync(async () =>
            {
                if (!IsCurrentAppearanceGeneration(appearance) || !_feedback.Contains(open)
                    || Coordinator.State.WorkspaceId != state.WorkspaceId
                    || Coordinator.State.DisplayOwnerContext != state.DisplayOwnerContext) return;
                await Shell.Current.GoToAsync(_runnerRoute);
            });
            _feedback.Add(open);
        }
        _feedback.IsVisible = true;
    }

#if CHUMMER_API36_PROOF_INSTRUMENTATION
    private void PublishApi36ProofState()
    {
        Api36ProofStatePublisher.TryPublishTableWizard(
            this,
            Coordinator,
            PhoneShellRoutes.Runners,
            lane: null,
            stage: "runners-ready",
            settled: Coordinator.DebugWorkspaceAuthority is not null,
            checkpointReadStatus: Sr5TableWizardCheckpointReadStatus.Empty,
            session: null,
            transaction: null,
            statusCode: null);
    }
#endif

#if DEBUG
    private void AddDebugWorkspaceAuthority()
    {
        if (Coordinator.DebugWorkspaceAuthority is not { } authority)
        {
            return;
        }

        VerticalStackLayout proof = new() { Spacing = 5 };
        proof.Add(NativeTheme.Eyebrow("Diagnostic workspace authority"));
        AddProofValue(proof, "home-e2e-workspace-id", authority.WorkspaceId);
        AddProofValue(
            proof,
            "home-e2e-content-revision",
            authority.ContentRevision.ToString(System.Globalization.CultureInfo.InvariantCulture));
        AddProofValue(
            proof,
            "home-e2e-saved-revision",
            authority.SavedRevision.ToString(System.Globalization.CultureInfo.InvariantCulture));
        AddProofValue(proof, "home-e2e-payload-sha256", authority.PayloadSha256);
        AddProofValue(proof, "home-e2e-document-sha256", authority.DocumentSha256);
        _body.Add(NativeTheme.Card(proof));
    }

    private static void AddProofValue(
        VerticalStackLayout proof,
        string automationId,
        string value)
    {
        Label label = NativeTheme.Body(value, NativeTheme.Muted);
        label.AutomationId = automationId;
        proof.Add(label);
    }
#endif

    private void TrackRunnerAction(Button button, bool eligible = true)
    {
        _runnerActionButtons.Add(button, eligible);
        button.IsEnabled = eligible && !IsPageActionRunning && !Coordinator.State.IsBusy;
    }

    private void RetireRunnerActionButtons()
    {
        foreach (Button button in _runnerActionButtons.Keys) button.IsEnabled = false;
        _runnerActionButtons.Clear();
    }

    private Button CreateDeleteButton(OpenWorkspaceState workspace, string automationId)
    {
        NativeRunnerDeletionRequest? request = Coordinator.CaptureRunnerDeletionRequest(workspace);
        string name = PhoneStrings.RunnerName(workspace.Name, workspace.Alias);
        var button = NativeTheme.SecondaryButton(PhoneStrings.Get("DeleteRunner", "Delete runner"));
        button.AutomationId = automationId;
        NativeTheme.BindColor(button, global::Microsoft.Maui.Controls.Button.TextColorProperty, NativeTheme.Danger);
        TrackRunnerAction(button, request is not null);
        SemanticProperties.SetDescription(button, PhoneStrings.Format("DeleteRunnerNamed", "Delete runner {0}", name));
        long appearance = CaptureAppearanceGeneration();
        bool Current() => IsCurrentAppearanceGeneration(appearance) && _runnerActionButtons.ContainsKey(button);
        button.Clicked += async (_, _) =>
        {
            // A removed control must not acquire the current appearance's authority.
            // Coordinator admission still fences the exact owner, object and revision.
            if (!Current()) return;
            await RunAsync(async () =>
            {
                if (request is null || !Current()) return;
                try
                {
                    await Coordinator.DeleteRunnerFromListAsync(request, () => DisplayAlertAsync(
                        PhoneStrings.Get("DeleteRunner", "Delete runner"),
                        PhoneStrings.Format("DeleteRunnerQuestion",
                            "Delete “{0}” from this device, including unsaved changes? This cannot be undone. Online copies, online books and exported files are kept.", name),
                        PhoneStrings.Get("DeleteRunnerConfirm", "Delete from device"),
                        PhoneStrings.Get("Cancel", "Cancel")), Current);
                }
                catch
                {
                    // RunAsync normally rebuilds the page on success only. Never
                    // leave the consumed one-shot request attached after an error.
                    if (Current()) Refresh();
                    throw;
                }
            });
        };
        return button;
    }

    private void RetireOnlineReview()
    {
        _showOnlineRunnerPage = null;
        _onlineRunnerRender = null;
        _onlineReviewProgress?.Dispose();
        _onlineReviewProgress = null;
        _clearOnlineReviewFeedback?.Invoke();
        _clearOnlineReviewFeedback = null;
        // This token belongs only to the read. Confirmation uses the existing
        // journal/authority path and is never canceled or replayed by a render.
        _onlineReviewReadCancellation?.Cancel();
        _onlineReviewReadCancellation = null;
    }

    private void RetireRosterLoad()
    {
        StopObservingRosterConnectivity();
        _rosterReconnectRetried = false;
        _automaticRosterRead?.Cancel();
        _automaticRosterRead = null;
        _rosterAttempt = null;
        _failedRosterOwner = null;
    }

    private void StopObservingRosterConnectivity()
    {
        _rosterConnectivitySubscription = null;
        Action? detach = _detachRosterConnectivity;
        _detachRosterConnectivity = null;
        try { detach?.Invoke(); }
        catch (Exception error) when (error is NotImplementedException or NotSupportedException) { }
    }

    private void EnsureOnlineRoster()
    {
        var owner = Coordinator.LinkedRosterOwner;
        if (_rosterAttempt == owner) return;
        RetireRosterLoad();
        long appearance = CaptureAppearanceGeneration();
        if (owner is not { } expected || !IsCurrentAppearanceGeneration(appearance)) return;
        _rosterAttempt = expected;
        ObserveRosterConnectivity(expected, appearance);
        if (!Coordinator.NeedsOnlineRoster(expected)) return;
        StartOnlineRosterLoad(expected, appearance);
    }

    private void ObserveRosterConnectivity(OwnerContextStamp owner, long appearance)
    {
        try
        {
            IConnectivity connectivity = _rosterConnectivity ?? Connectivity.Current;
            NetworkAccess previous = connectivity.NetworkAccess;
            object subscription = new();
            _rosterConnectivitySubscription = subscription;
            void Changed(object? sender, ConnectivityChangedEventArgs args)
            {
                if (!ReferenceEquals(_rosterConnectivitySubscription, subscription)) return;
                bool afterLoad = Volatile.Read(ref _automaticRosterRead) is null;
                Dispatcher.Dispatch(() =>
                {
                    if (!ReferenceEquals(_rosterConnectivitySubscription, subscription)
                        || !IsCurrentAppearanceGeneration(appearance) || Coordinator.LinkedRosterOwner != owner) return;
                    bool restored = args.NetworkAccess == NetworkAccess.Internet
                        && previous is NetworkAccess.None or NetworkAccess.Local or NetworkAccess.ConstrainedInternet;
                    previous = args.NetworkAccess;
                    if (!restored || !afterLoad || _rosterReconnectRetried || _failedRosterOwner != owner
                        || _automaticRosterRead is not null || IsPageActionRunning
                        || Coordinator.OnlineRunnersLoaded || !Coordinator.NeedsOnlineRoster(owner)) return;
                    // One read-only recovery per owner/appearance. A failed retry
                    // cannot re-arm itself through renders or connectivity flaps.
                    _rosterReconnectRetried = true;
                    StartOnlineRosterLoad(owner, appearance);
                });
            }
            _detachRosterConnectivity = () => connectivity.ConnectivityChanged -= Changed;
            connectivity.ConnectivityChanged += Changed;
        }
        catch (Exception error) when (error is NotImplementedException or NotSupportedException)
        {
            // MAUI connectivity is unavailable in the managed UI host. Keep
            // the normal initial load and explicit retry available there.
            StopObservingRosterConnectivity();
        }
    }

    private void StartOnlineRosterLoad(OwnerContextStamp expected, long appearance)
    {
        _failedRosterOwner = null;
        var read = new CancellationTokenSource();
        _automaticRosterRead = read;
        if (_onlineRunnersRefreshButton is { } refresh) refresh.Text = OnlineRefreshLabel();
        AutomaticRosterLoad = LoadAsync();

        async Task LoadAsync()
        {
            // Let the local list paint. This read never claims the page action gate.
            try
            {
                await Task.Yield();
                if (!IsCurrentAppearanceGeneration(appearance) || Coordinator.LinkedRosterOwner != expected
                    || !ReferenceEquals(_automaticRosterRead, read)) return;
                await Coordinator.LoadOnlineRosterAsync(expected, read.Token);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                // Leave local runners and any previously verified list usable.
                // A genuine reconnect gets one retry; explicit retry stays available.
            }
            finally
            {
                if (ReferenceEquals(_automaticRosterRead, read))
                {
                    _automaticRosterRead = null;
                    _failedRosterOwner = !read.IsCancellationRequested && Coordinator.LinkedRosterOwner == expected
                        && !Coordinator.OnlineRunnersLoaded ? expected : null;
                    if (IsCurrentAppearanceGeneration(appearance) && _onlineRunnersRefreshButton is { } button)
                    {
                        button.IsEnabled = true;
                        button.Text = OnlineRefreshLabel();
                    }
                }
                read.Dispose();
            }
        }
    }

    private string OnlineRefreshLabel() => _automaticRosterRead is not null
        ? PhoneStrings.Get("CancelLoadingAccountData", "Loading… Cancel")
        : !Coordinator.OnlineRunnersLoaded && _failedRosterOwner is { } failed && failed == Coordinator.LinkedRosterOwner
            ? PhoneStrings.Get("HomeOnlineRetry", "Retry online runners")
            : PhoneStrings.Get("Refresh", "Refresh");

    private void AddRunnerHeader()
    {
        var header = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = 8
        };
        var title = NativeTheme.Title(PhoneStrings.Get("HomeYourRunners", "Your runners"));
        title.VerticalOptions = LayoutOptions.Center;
        header.Add(title);
        var toggle = NativeTheme.SecondaryButton("⋮");
        toggle.AutomationId = "home-runner-tools";
        toggle.FontSize = 26;
        toggle.BorderWidth = 0;
        toggle.Padding = new Thickness(6, 0);
        toggle.MinimumWidthRequest = toggle.MinimumHeightRequest = 48;
        _runnerToolsButton = toggle;
        toggle.Clicked += (_, _) =>
        {
            if (ReferenceEquals(_runnerToolsButton, toggle) && _body.Contains(header))
            {
                SetRunnerMenuVisible(!_toolsExpanded);
                RefreshFeedback();
            }
        };
        header.Add(toggle, 1);
        _body.Add(header);
        _runnerTools.Clear();
        _runnerTools.HorizontalOptions = LayoutOptions.End;
        _runnerTools.MaximumWidthRequest = 360;
        _body.Add(_runnerTools);
        SetRunnerMenuVisible(_toolsExpanded);
    }

    private void SetRunnerMenuVisible(bool visible)
    {
        _toolsExpanded = _runnerTools.IsVisible = visible;
        if (_runnerToolsButton is { } toggle)
            SemanticProperties.SetDescription(toggle, visible
                ? PhoneStrings.Get("HomeHideTools", "Fewer actions")
                : PhoneStrings.Get("HomeRunnerTools", "More runner actions"));
    }

    protected override bool OnBackButtonPressed()
    {
        if (!_toolsExpanded) return base.OnBackButtonPressed();
        SetRunnerMenuVisible(false);
        RefreshFeedback();
        return true;
    }

    private void AddOnlineSection()
    {
        _onlineRunnersRefreshButton = null;
        AndroidAccountLinkSnapshot account = Coordinator.Account;
        EnsureOnlineRoster();
        VerticalStackLayout online = new() { Spacing = 10 };
        online.Add(NativeTheme.Title(
            account.IsLinked
                ? PhoneStrings.Get("HomeOnlineRunners", "Online runners")
                : PhoneStrings.Get("HomeLinkAccount", "Link your account"),
            21));

        if (!account.IsLinked)
        {
            online.Add(NativeTheme.Body(
                PhoneStrings.Get(
                    "HomeOpenAccountRunners",
                    "Open runners saved to your Chummer account."),
                NativeTheme.Muted));
            if (account.IsLoading)
            {
                online.Add(NativeTheme.Body(account.Label, NativeTheme.Muted));
                online.Add(NativeTheme.WithColors(new ActivityIndicator
                {
                    AutomationId = "home-account-recovery",
                    IsRunning = true,
                    Color = NativeTheme.Ink
                }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty));
            }
            Button link = NativeTheme.PrimaryButton(PhoneStrings.Get("LinkAccount", "Link account"));
            link.AutomationId = "home-account-link";
            link.IsEnabled = !account.IsLoading;
            link.Clicked += async (_, _) => await RunAsync(() => Coordinator.BeginAccountLinkAsync());
            online.Add(link);
        }
        else
        {
            Button refresh = NativeTheme.SecondaryButton(OnlineRefreshLabel());
            refresh.AutomationId = "home-load-online-runners";
            _onlineRunnersRefreshButton = refresh;
            refresh.Clicked += async (_, _) =>
            {
                if (!ReferenceEquals(refresh, _onlineRunnersRefreshButton)) return;
                // Explicit retry/cancellation takes ownership of recovery, including
                // any connectivity notification already waiting on the dispatcher.
                _rosterReconnectRetried = true;
                if (_automaticRosterRead is { } loading) loading.Cancel();
                else await RunLinkedDataRefreshAsync(refresh, runnersOnly: true);
            };
            online.Add(refresh);
            if (Coordinator.OnlineRunnersLoaded && Coordinator.OnlineCharacters.Count == 0)
            {
                Label empty = NativeTheme.Body(PhoneStrings.Get("OnlineRunnersEmpty",
                    "No runner workspaces are saved to this account yet."), NativeTheme.Muted);
                empty.AutomationId = "home-online-runners-empty";
                online.Add(empty);
            }
            AddOnlineRunnerPages(online);
        }

        _body.Add(NativeTheme.Card(online));
    }

    private void AddOnlineRunnerPages(VerticalStackLayout online)
    {
        var roster = Coordinator.OnlineCharacters;
        if (_onlineRoster is null || !_onlineRoster.TryGetTarget(out var previousRoster)
            || !ReferenceEquals(roster, previousRoster))
        {
            _onlineRunnerPage = 0;
            _onlineRoster = new(roster);
        }
        if (roster.Count == 0) return;

        var rows = new VerticalStackLayout { Spacing = 10 };
        _onlineRunnerRows = rows;
        online.Add(rows);
        var lastPage = (roster.Count - 1) / OnlineRunnersPerPage;

        void ShowPage(int page)
        {
            if (!ReferenceEquals(_onlineRunnerRows, rows) || !ReferenceEquals(Coordinator.OnlineCharacters, roster)
                || !Coordinator.Account.IsLinked || !Coordinator.OnlineRunnersLoaded || page < 0 || page > lastPage) return;

            RetireOnlineReview();
            _showOnlineRunnerPage = ShowPage;
            object render = new();
            _onlineRunnerRender = render;
            _onlineRunnerPage = page;
            int start = page * OnlineRunnersPerPage;
            int count = Math.Min(OnlineRunnersPerPage, roster.Count - start);
            rows.Clear();
            if (lastPage > 0)
                rows.Add(NativeTheme.Body(PhoneStrings.Format("HomeOnlineRunnerRange", "Runners {0}–{1} of {2}",
                    start + 1, start + count, roster.Count), NativeTheme.Muted));
            for (int index = start; index < start + count; index++)
                AddOnlineRunner(rows, roster[index]);

            if (page > 0) AddPageButton("home-online-runners-previous",
                PhoneStrings.Get("HomePreviousRunners", "Previous runners"), page - 1);
            if (page < lastPage) AddPageButton("home-online-runners-next",
                PhoneStrings.Get("HomeNextRunners", "Next runners"), page + 1);

            void AddPageButton(string id, string label, int targetPage)
            {
                Button button = NativeTheme.SecondaryButton(label);
                button.AutomationId = id;
                button.Clicked += (_, _) =>
                {
                    if (ReferenceEquals(_onlineRunnerRender, render)) ShowPage(targetPage);
                };
                rows.Add(button);
            }
        }

        ShowPage(_onlineRunnerPage);
    }

    private void AddOnlineRunner(VerticalStackLayout online, AndroidOnlineCharacter character)
    {
        object? render = _onlineRunnerRender;
        var roster = Coordinator.OnlineCharacters;
        long appearance = CaptureAppearanceGeneration();
        bool CurrentRow() => render is not null && ReferenceEquals(_onlineRunnerRender, render)
            && ReferenceEquals(_onlineRunnerRows, online) && ReferenceEquals(Coordinator.OnlineCharacters, roster)
            && IsCurrentAppearanceGeneration(appearance) && Coordinator.HasCompleteOnlineContinuation(character);
        string name = !string.IsNullOrWhiteSpace(character.Alias)
            ? character.Alias
            : !string.IsNullOrWhiteSpace(character.Name)
                ? character.Name
                : PhoneStrings.Get("RunnerFallback", "Runner");
        Button button = NativeTheme.SecondaryButton(name);
        button.IsEnabled = Coordinator.HasCompleteOnlineContinuation(character);
        button.AutomationId = "home-online-rule-review-" + character.WorkspaceId;
        Label progressLabel = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        progressLabel.IsVisible = false;
        progressLabel.AutomationId = "home-online-rule-progress-" + character.WorkspaceId;
        button.Clicked += async (_, _) =>
        {
            if (!CurrentRow() || !button.IsEnabled || IsPageActionRunning) return;
            bool refreshAfterRecovery = false;
            AndroidAccountLinkSnapshot recoveryAccount = Coordinator.Account;
            // Keep the existing action gate through review AND confirmation. Its
            // coalescer retains Changed events without tearing down this result.
            await RunAsync(async () =>
            {
                if (!CurrentRow()) return;
                button.IsEnabled = false;
                button.Text = PhoneStrings.Get("HomeOnlineReviewing", "Reviewing runner and rules…");
                using var readCancellation = CancellationTokenSource.CreateLinkedTokenSource(Coordinator.ContinuationLifetime);
                using var progress = new OnlineRunnerReviewProgress();
                _onlineReviewReadCancellation = readCancellation;
                _onlineReviewProgress = progress;
                void ClearFeedback()
                {
                    progressLabel.IsVisible = false;
                    progressLabel.Text = string.Empty;
                }
                _clearOnlineReviewFeedback = ClearFeedback;
                try
                {
                    progressLabel.Text = button.Text;
                    progressLabel.IsVisible = true;
                    Dispatcher.StartTimer(TimeSpan.FromMilliseconds(250), () =>
                    {
                        if (!CurrentRow() || !ReferenceEquals(_onlineReviewProgress, progress))
                        {
                            progress.Dispose();
                            ClearFeedback();
                            if (ReferenceEquals(_onlineReviewReadCancellation, readCancellation)) readCancellation.Cancel();
                            return false;
                        }
                        if (progress.TryTake(out var update) && update is not null)
                            progressLabel.Text = update.Phase == AndroidRuleEnvironmentReadPhase.Verifying
                                ? PhoneStrings.Get("HomeOnlineVerifying", "Verifying runner and frozen rules…")
                                : PhoneStrings.Format("HomeOnlineDownloading",
                                    "Downloading rules: {0:N0} / {1:N0} bytes\n{2:N0} / {3:N0} chunks",
                                    update.CompletedBytes, update.TotalBytes, update.CompletedChunks, update.TotalChunks);
                        if (progress.IsActive) return true;
                        ClearFeedback();
                        readCancellation.Cancel();
                        return false;
                    });
                    await Task.Yield();
                    if (!CurrentRow()) return;
                    using NativeWorkspaceContinuationReview? review = await Coordinator.ReviewOnlineAsync(character, readCancellation.Token, progress);
                    progress.Dispose();
                    ClearFeedback();
                    // Detach the read before any modal or mutation. Retiring the
                    // old row must never cancel an already dispatched confirmation.
                    if (ReferenceEquals(_onlineReviewProgress, progress)) _onlineReviewProgress = null;
                    if (ReferenceEquals(_onlineReviewReadCancellation, readCancellation)) _onlineReviewReadCancellation = null;
                    if (review is null || !review.IsDisplayCurrent || !CurrentRow()) return;
                    if (review.RuleUpdatePreview is not null && !review.CanConfirm)
                    {
                        await RuleUpdateReviewPage.ShowAsync(Navigation, review);
                        return;
                    }
                    if (!review.CanConfirm)
                    {
                        if (review.IncludesRuleEnvironment)
                            await DisplayAlertAsync("Rules need attention",
                                RuleEnvironmentRecoveryPresentation.Message(review.Result), "Keep current");
                        else
                            await DisplayAlertAsync("Chummer", PhoneStrings.Get("OnlineContinuationRejected",
                                "This workspace cannot be restored safely. The local runner is unchanged."), "OK");
                        return;
                    }
                    bool confirmed = review.RuleUpdatePreview is not null
                        ? await RuleUpdateReviewPage.ShowAsync(Navigation, review)
                        : await OnlineRunnerReviewPage.ShowAsync(Navigation, review, name);
                    // Both modals can replace Home's rows. Keep the original account,
                    // runner selection and online catalog bound across that transition.
                    bool CurrentReview() => review.IsDisplayCurrent
                        && (review.RuleUpdatePreview is not null || ReferenceEquals(Coordinator.OnlineCharacters, roster)
                            && Coordinator.HasCompleteOnlineContinuation(character));
                    if (!CurrentReview()) return;
                    long confirmationAppearance = CaptureAppearanceGeneration();
                    if (CurrentRow()) button.Text = confirmed && review.RuleUpdatePreview is not null
                        ? PhoneStrings.Get("HomeOnlineUpdating", "Preserving local branch and updating…")
                        : PhoneStrings.Get("HomeOnlineOpening", "Opening runner…");
                    await Task.Yield();
                    // Home can still be waiting for OnAppearing after PopModalAsync.
                    // Confirm only the issued review. Gate subsequent UI on Home below.
                    if (!CurrentReview()) return;
                    var restored = await Coordinator.ConfirmOnlineAsync(review, confirmed);
                    if (!IsCurrentAppearanceGeneration(confirmationAppearance)
                        || !Coordinator.HasCompleteOnlineContinuation(character)) return;
                    if (confirmed && review.RuleUpdatePreview is not null)
                        await DisplayAlertAsync("Rule update", RunnerSessionCoordinator.RuleUpdateResultMessage(restored.Restore), "OK");
                    if (confirmed && review.RuleUpdatePreview is null && restored.Restore.Outcome is not (
                        Chummer.Contracts.Workspaces.WorkspaceContinuationRestoreOutcome.Applied
                        or Chummer.Contracts.Workspaces.WorkspaceContinuationRestoreOutcome.Recovered
                        or Chummer.Contracts.Workspaces.WorkspaceContinuationRestoreOutcome.AlreadyCurrent
                        or Chummer.Contracts.Workspaces.WorkspaceContinuationRestoreOutcome.Canceled))
                    {
                        if (review.IncludesRuleEnvironment && RuleEnvironmentRecoveryPresentation.CanRefresh(restored.Restore))
                            refreshAfterRecovery = await DisplayAlertAsync("Chummer",
                                RuleEnvironmentRecoveryPresentation.Message(restored.Restore, afterConfirmation: true),
                                PhoneStrings.Get("Refresh", "Refresh"), PhoneStrings.Get("Cancel", "Cancel"));
                        else
                            await DisplayAlertAsync("Chummer", review.IncludesRuleEnvironment
                                ? RuleEnvironmentRecoveryPresentation.Message(restored.Restore, afterConfirmation: true)
                                : PhoneStrings.Get("OnlineContinuationRejected",
                                    "This workspace cannot be restored safely. Keep the local runner and resolve its conflicts first."), "OK");
                    }
                    NativeWorkspaceActivationReceipt? activation = restored.Activation;
                    if (Coordinator.IsWorkspaceActivationCurrent(activation, NativeWorkspaceActivationKind.OnlineCharacter))
                    {
                        await Shell.Current.GoToAsync(_runnerRoute);
                    }
                }
                finally
                {
                    progress.Dispose();
                    ClearFeedback();
                    if (ReferenceEquals(_onlineReviewProgress, progress)) _onlineReviewProgress = null;
                    if (ReferenceEquals(_onlineReviewReadCancellation, readCancellation)) _onlineReviewReadCancellation = null;
                    if (_clearOnlineReviewFeedback == ClearFeedback) _clearOnlineReviewFeedback = null;
                    if (CurrentRow())
                    {
                        button.Text = name;
                        button.IsEnabled = Coordinator.HasCompleteOnlineContinuation(character);
                    }
                }
            });
            // RunAsync has released the review gate. Reuse the ordinary read-only
            // refresh handler only while this appearance and account still own it.
            if (refreshAfterRecovery && IsCurrentAppearanceGeneration(appearance)
                && ReferenceEquals(Coordinator.Account, recoveryAccount) && recoveryAccount.IsLinked
                && Coordinator.HasCompleteOnlineContinuation(character)
                && _onlineRunnersRefreshButton is { IsEnabled: true } refresh)
                await RunLinkedDataRefreshAsync(refresh, runnersOnly: true);
        };
        online.Add(button);
        online.Add(progressLabel);
        if (!button.IsEnabled)
            online.Add(NativeTheme.Body(PhoneStrings.Get("OnlineContinuationUnavailable",
                "This runner has no complete restorable workspace. Refresh or upload it from a supported client."), NativeTheme.Muted));
    }
}

// Presentation of Core's refusal only. These instructions grant no admission,
// download, account change or mutation; the next review still goes through Core.
internal static class RuleEnvironmentRecoveryPresentation
{
    internal static bool CanRefresh(WorkspaceContinuationRestoreResult result)
        => Key(result, afterConfirmation: true) == "HomeRuleRecoveryPreWriteRejected";

    internal static string Key(WorkspaceContinuationRestoreResult result, bool afterConfirmation = false)
    {
        bool Has(string code) => result.Blockers?.Contains(code, StringComparer.Ordinal) == true;

        // A possibly published original operation always wins over fresh-review guidance.
        // A refusal carrying a receipt is contradictory, never proof of no import.
        if (result.Receipt is not null && result.Outcome is not (
                WorkspaceContinuationRestoreOutcome.Applied or WorkspaceContinuationRestoreOutcome.Recovered
                or WorkspaceContinuationRestoreOutcome.AlreadyCurrent)
            || result.RuleUpdate?.State == WorkspaceRuleUpdateState.Unknown
            || afterConfirmation && result.Outcome == WorkspaceContinuationRestoreOutcome.Unavailable
            || Has("rule-update-outcome-requires-recovery") || Has("restore-outcome-requires-recovery")
            || result.Outcome is WorkspaceContinuationRestoreOutcome.RecoveryProofMissing
                or WorkspaceContinuationRestoreOutcome.ReviewConsumed)
            return "HomeRuleRecoveryPending";

        if (Has("current-rule-environment-edition-unsupported"))
            return "HomeRuleRecoveryEdition";

        if (Has("current-rule-environment-retained-profile-unsupported"))
            return "HomeRuleRecoveryProfile";

        if (Has("current-rule-environment-character-mismatch")
            || Has("current-rule-environment-interpretation-mismatch"))
            return "HomeRuleRecoveryMatchingRules";

        if (Has("rule-update-pinned-current-environment-required")
            || Has("private-closure-current-source-admission-required"))
            return "HomeRuleRecoveryCurrentRules";

        if (Has("rule-update-owner-unavailable") || Has("rule-update-owner-changed")
            || Has("private-closure-authority-unavailable"))
            return "HomeRuleRecoveryAccount";

        // Core emits this only before publication and retires the known-unapplied
        // journal. Any receipt or rule-update progress prevents this assertion.
        if (result.Receipt is null && result.RuleUpdate is null
            && result.Outcome == WorkspaceContinuationRestoreOutcome.Conflict
            && Has("continuation-final-fence-rejected"))
            return "HomeRuleRecoveryPreWriteRejected";

        if (result.Outcome is WorkspaceContinuationRestoreOutcome.ReviewExpired
            || Has("rule-update-current-changed") || Has("rule-update-review-expired")
            || Has("private-closure-review-expired") || Has("private-closure-target-revision-conflict")
            || Has("selected-remote-environment-changed"))
            return "HomeRuleRecoveryReviewChanged";

        // Do not echo untrusted diagnostics or infer that an app update fixes them.
        return "HomeRuleRecoveryUnverified";
    }

    internal static string Message(WorkspaceContinuationRestoreResult result, bool afterConfirmation = false)
    {
        string key = Key(result, afterConfirmation);
        string fallback = key switch
        {
            "HomeRuleRecoveryPending" => "Return to the original account, open {2} and choose {0} to check the earlier import or update. Its outcome is not known. Keep this device’s saved data; do not repeat the import or import a replacement.",
            "HomeRuleRecoveryEdition" => "Keep the current runner. Use an app version that supports this runner’s edition, then select the runner for a new review. This app cannot verify its rules; changing the runner’s edition does not repair missing rules.",
            "HomeRuleRecoveryProfile" => "Keep the current runner. Update the app to a version that supports its retained rules compatibility profile, then select the runner for a new review. This app cannot interpret that profile.",
            "HomeRuleRecoveryMatchingRules" => "Keep the current runner. On the source device, export or sync the complete matching runner and rules bundle. With the original account, choose {1} in online runners here, then select the runner for a new review. The incoming character and retained rules could not be verified together; do not replace required rules with defaults.",
            "HomeRuleRecoveryCurrentRules" => "Keep the current runner. Before updating, open it on the source device with its original settings and required custom files in their selected order, then export or sync the complete bundle. With the original account, choose {1} in online runners here and select the runner for a new review. This review cannot substitute default rules.",
            "HomeRuleRecoveryAccount" => "Keep the current runner. Return to the account that owns it. If an import or update was already attempted, first open {2} and choose {0} with that original account. Once resolved, choose {1} in online runners and select the runner for a new review. Do not resume the earlier operation under another account.",
            "HomeRuleRecoveryPreWriteRejected" => "No runner was imported by this attempt. The incoming authorization or saved state changed before import. Keep the current runner. With the original account, choose {1} in online runners, then select the runner to open a new review with fresh authorization.",
            "HomeRuleRecoveryReviewChanged" => "Keep the current runner. The saved runner, incoming rules or review changed before the decision. With the original account, choose {1} in online runners and select the runner to inspect a new review before choosing an update.",
            "HomeRuleRecoveryUnverified" => "Keep the current runner and this device’s saved data. The complete character and rules could not be verified for this review. If an import or update was already attempted, return to its original account, open {2} and choose {0} first. Once resolved, check the complete bundle on the source device, choose {1} in online runners under the same account and select the runner for a new review.",
            _ => throw new InvalidOperationException("Unknown recovery presentation key.")
        };
        return PhoneStrings.Format(key, fallback,
            PhoneStrings.Get("ResumeInterruptedImport", "Resume interrupted import"),
            PhoneStrings.Get("Refresh", "Refresh"),
            PhoneStrings.Get("ShellRunners", "Runners"));
    }
}

// This page collects a decision about the issued review. It never applies a snapshot.
internal sealed class RuleUpdateReviewDecision
{
    private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal NativeWorkspaceContinuationReview Review { get; }
    internal WorkspaceRuleUpdatePreview Preview { get; }
    internal Task<bool> Completion => _completion.Task;

    internal RuleUpdateReviewDecision(NativeWorkspaceContinuationReview review)
    {
        Review = review;
        Preview = review.RuleUpdatePreview ?? throw new ArgumentException("A rule-update review is required.", nameof(review));
    }

    internal void Choose(bool explicitlyConfirmed)
        => _completion.TrySetResult(explicitlyConfirmed && Review.IsDisplayCurrent && Review.CanConfirm);
}

internal sealed class RuleUpdateReviewPage : ContentPage
{
    internal const int RowsPerPage = 24;
    private RunnerReviewDisplay? _display;
    private readonly RuleUpdateReviewDecision _decision;
    private readonly Picker _view = NativeTheme.WithColors(new Picker() { Title = "Review view", AutomationId = "rule-review-view", TextColor = NativeTheme.Text }, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
    private readonly Picker _section = NativeTheme.WithColors(new Picker() { Title = "Rule section", AutomationId = "rule-review-section", TextColor = NativeTheme.Text }, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
    private readonly Label _coverage = NativeTheme.Body(string.Empty);
    private readonly Label _position = NativeTheme.Body(string.Empty);
    private readonly VerticalStackLayout _rows = new() { Spacing = 12 };
    private readonly Button _previous = NativeTheme.ReadingButton("Previous rows");
    private readonly Button _next = NativeTheme.ReadingButton("Next rows");
    private readonly ScrollView _scroll;
    private readonly CharacterRuleEffectSection[] _sections = Enum.GetValues<CharacterRuleEffectSection>();
    private int _page;
    private RuleUpdateReviewRow[]? _visibleRows;
    private bool _closing;
    private readonly NativePortableRunnerReview? _portable;
    private readonly bool _sr5;
    private readonly Sr5AmendReviewScope _comparisonScope;
    private readonly Button _confirm = NativeTheme.PrimaryButton(string.Empty);
    private readonly Picker _comparison = NativeTheme.WithColors(new Picker
    {
        Title = Sr5AmendReviewPresentation.Text("Scope", "Comparison scope"),
        AutomationId = "sr5-amend-review-scope", TextColor = NativeTheme.Text
    }, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
    private readonly Label _scopeHelp = NativeTheme.Body(string.Empty);
    private readonly Label _summary = NativeTheme.Body(string.Empty);
    private bool IsAmendOnly => _comparisonScope.IsAmendOnly;

    internal RuleUpdateReviewPage(NativeWorkspaceContinuationReview review, NativePortableRunnerReview? portable = null)
    {
        _portable = portable;
        _decision = new(review);
        _sr5 = Sr5AmendReviewPresentation.Supports(review.Expected.Snapshot.Workspace.Document.RulesetId);
        _comparisonScope = new(review.Expected.Snapshot.Workspace.Document.RulesetId);
        WorkspaceRuleUpdatePreview preview = _decision.Preview;
        Title = _sr5 ? Sr5AmendReviewPresentation.Text("Title", "Review rule update") : "Review rule update";
        AutomationId = "rule-update-review-page";
        NativeTheme.BindColor(this, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, NativeTheme.Paper);
        var body = new VerticalStackLayout { Padding = new Thickness(20, 18, 20, 24), Spacing = 12 };
        body.Add(NativeTheme.Title(preview.RestoresSavedAlternative
            ? _sr5 ? Sr5AmendReviewPresentation.Text("AlternativeTitle", "Review saved rule alternative") : "Review saved rule alternative"
            : Title, 24));
        body.Add(NativeTheme.Body(_sr5 ? Sr5AmendReviewPresentation.Revisions(preview) : RuleUpdateReviewPresentation.Revisions(preview)));
        if (!_sr5) body.Add(NativeTheme.Body(RuleUpdateReviewPresentation.Readable(preview.Explanation)));
        if (_sr5)
        {
            _comparison.Items.Add(Sr5AmendReviewPresentation.Text("CompleteBranch", "Compare both copies"));
            _comparison.Items.Add(Sr5AmendReviewPresentation.Text("SameRunner", "Preview rule changes only"));
            _comparison.SelectedIndex = 0;
            body.Add(_comparison);
            _scopeHelp.AutomationId = "sr5-amend-review-scope-help";
            body.Add(_scopeHelp);
        }
        _summary.AutomationId = "rule-review-summary";
        body.Add(NativeTheme.Card(_summary));
        if (!review.CanConfirm)
        {
            var recovery = NativeTheme.Body(RuleEnvironmentRecoveryPresentation.Message(review.Result), NativeTheme.Danger);
            recovery.AutomationId = "rule-review-recovery";
            body.Add(recovery);
        }

        if (_sr5)
        {
            _view.Title = Sr5AmendReviewPresentation.Text("View", "Review view");
            _section.Title = Sr5AmendReviewPresentation.Text("Section", "Rule section");
            _previous.Text = Sr5AmendReviewPresentation.Text("Previous", "Previous rows");
            _next.Text = Sr5AmendReviewPresentation.Text("Next", "Next rows");
        }
        foreach (string title in _sr5 ? new[]
        {
            Sr5AmendReviewPresentation.Text("ChangedValues", "Calculated changes"),
            Sr5AmendReviewPresentation.Text("AllValues", "All supplied values"),
            Sr5AmendReviewPresentation.Text("Coverage", "Coverage and limitations"),
            Sr5AmendReviewPresentation.Text("Sources", "Retained sources")
        } : new[] { "Calculated changes", "All supplied values", "Coverage and reasons", "Sources and catalogs" })
            _view.Items.Add(title);
        _view.SelectedIndex = 0;
        ConfigureComparison();
        body.Add(_view);
        body.Add(_section);
        _coverage.AutomationId = "rule-review-section-coverage";
        body.Add(_coverage);
        _position.AutomationId = "rule-review-position";
        body.Add(_position);
        body.Add(_rows);
        var paging = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 10 };
        _previous.AutomationId = "rule-review-previous";
        _next.AutomationId = "rule-review-next";
        paging.Add(_previous, 0, 0);
        paging.Add(_next, 1, 0);
        body.Add(paging);
        _scroll = new ScrollView { Content = body };

        var keep = NativeTheme.ReadingButton(_sr5
            ? Sr5AmendReviewPresentation.Text("KeepPhone", "Keep phone runner and rules")
            : PhoneStrings.Get("KeepCurrent", "Keep current"));
        keep.AutomationId = "rule-review-keep";
        if (_sr5)
        {
            keep.HeightRequest = -1;
            keep.MinimumHeightRequest = 50;
            keep.LineBreakMode = LineBreakMode.WordWrap;
        }
        keep.Clicked += async (_, _) => await FinishAsync(false);
        _confirm.HeightRequest = -1;
        _confirm.MinimumHeightRequest = 50;
        _confirm.LineBreakMode = LineBreakMode.WordWrap;
        _confirm.AutomationId = "rule-review-confirm";
        _confirm.Clicked += async (_, _) => await FinishAsync(true);
        var actions = NativeTheme.WithColors(new VerticalStackLayout { Padding = new Thickness(20, 10), Spacing = 8, BackgroundColor = NativeTheme.Surface }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
        if (_sr5)
        {
            var choices = NativeTheme.Body(Sr5AmendReviewPresentation.Text("Choices",
                "Keep leaves the phone runner and rules unchanged. Receive or restore saves the complete chosen branch and preserves the phone branch with its sources in Saved rule alternatives. The same-runner view is a preview only."));
            choices.AutomationId = "sr5-amend-review-choices";
            body.Add(choices);
        }
        actions.Add(_confirm);
        actions.Add(keep);
        var layout = new Grid { RowDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        layout.Add(_scroll, 0, 0);
        layout.Add(actions, 0, 1);
        Content = layout;
        _comparison.SelectedIndexChanged += (_, _) =>
        {
            // Invalidate a pending confirmation even for a queued change while
            // closing or after retirement. Returning to the branch is a new choice.
            _comparisonScope.SelectComparison(_comparison.SelectedIndex);
            if (_closing || !(_portable?.IsCurrent ?? _decision.Review.IsDisplayCurrent))
            {
                _confirm.IsEnabled = false;
                return;
            }
            ConfigureComparison();
            RenderRows();
        };
        _view.SelectedIndexChanged += (_, _) => { _page = 0; _visibleRows = null; RenderRows(); };
        _section.SelectedIndexChanged += (_, _) => { _page = 0; _visibleRows = null; RenderRows(); };
        _previous.Clicked += (_, _) => { if (_page > 0) { _page--; RenderRows(); } };
        _next.Clicked += (_, _) => { _page++; RenderRows(); };
        RenderRows();
    }

    private void ConfigureComparison()
    {
        WorkspaceRuleUpdatePreview preview = _decision.Preview;
        UpdateConfirmation();
        CharacterRuleEffectComparisonDisplay? comparison = IsAmendOnly ? preview.AmendOnly : preview.Calculated;
        _page = 0;
        _visibleRows = null;
        _summary.Text = _sr5 ? Sr5AmendReviewPresentation.Summary(preview, IsAmendOnly) : RuleUpdateReviewPresentation.Summary(preview);
        if (_sr5)
            _scopeHelp.Text = IsAmendOnly
                ? Sr5AmendReviewPresentation.Text("AmendScope", "See how the incoming rules change your saved phone runner. Choose “Compare both copies” to review the runner and the rules before confirming.")
                : Sr5AmendReviewPresentation.Text("BranchScope", "Review all changes to the runner and the rules. Confirming uses the complete selected copy and keeps your phone copy as an alternative.");
        _section.Items.Clear();
        foreach (CharacterRuleEffectSection section in _sections)
        {
            int count = comparison?.Changes.Count(row => row.Section == section) ?? 0;
            _section.Items.Add(_sr5
                ? Sr5AmendReviewPresentation.Format("SectionCount", "{0} · {1} changed values", Sr5AmendReviewPresentation.Section(section), count)
                : $"{RuleUpdateReviewPresentation.Humanize(section.ToString())} · {count} changed rows");
        }
        int firstChanged = comparison is not null
            ? Array.FindIndex(_sections, section => comparison.Changes.Any(row => row.Section == section)) : -1;
        _section.SelectedIndex = Math.Max(0, firstChanged);
    }

    private void UpdateConfirmation()
    {
        WorkspaceRuleUpdatePreview preview = _decision.Preview;
        _confirm.Text = !_comparisonScope.CanConfirm
            ? Sr5AmendReviewPresentation.Text("PreviewOnly", "Preview only")
            : _sr5
                ? preview.RestoresSavedAlternative
                    ? Sr5AmendReviewPresentation.Text("RestoreBranch", "Restore selected copy")
                    : Sr5AmendReviewPresentation.Text("ReceiveBranch", "Use selected copy")
                : preview.RestoresSavedAlternative ? "Restore as new change"
                    : preview.NewLocalRevision is null ? "Preserve local and update" : "Save as new change";
        _confirm.IsEnabled = !_closing && _comparisonScope.CanConfirm && _decision.Review.CanConfirm
            && (_portable?.IsCurrent ?? _decision.Review.IsDisplayCurrent);
    }

    internal static async Task<bool> ShowAsync(INavigation navigation, NativeWorkspaceContinuationReview review,
        NativePortableRunnerReview? portable = null)
    {
        if (!(portable?.IsCurrent ?? review.IsDisplayCurrent)) return false;
        var page = new RuleUpdateReviewPage(review, portable);
        using var display = new RunnerReviewDisplay(review, page, () => page._decision.Choose(false), portable);
        page._display = display;
        if (!display.Check()) return false;
        await navigation.PushModalAsync(page);
        display.Check();
        return await page._decision.Completion;
    }

    private void RenderRows()
    {
        if (!(_portable?.IsCurrent ?? _decision.Review.IsDisplayCurrent)) return;
        WorkspaceRuleUpdatePreview preview = _decision.Preview;
        CharacterRuleEffectSection section = _sections[Math.Max(0, _section.SelectedIndex)];
        _section.IsVisible = _view.SelectedIndex < 2 && (IsAmendOnly ? preview.AmendOnly : preview.Calculated) is not null;
        _coverage.Text = _sr5 ? Sr5AmendReviewPresentation.SectionCoverage(preview, section, IsAmendOnly)
            : RuleUpdateReviewPresentation.SectionCoverage(preview, section);
        _coverage.IsVisible = _view.SelectedIndex < 2;
        // Only one bounded page becomes native controls, even for a 65,536-row comparison.
        var rows = _visibleRows ??= (_sr5
            ? Sr5AmendReviewPresentation.Rows(preview, _view.SelectedIndex, section, IsAmendOnly)
            : RuleUpdateReviewPresentation.Rows(preview, _view.SelectedIndex, section)).ToArray();
        _page = Math.Clamp(_page, 0, Math.Max(0, (rows.Length - 1) / RowsPerPage));
        int start = _page * RowsPerPage;
        _position.Text = _sr5
            ? rows.Length == 0 ? Sr5AmendReviewPresentation.Text("Empty", "No rows in this view. Check coverage and limitations.")
                : Sr5AmendReviewPresentation.Format("Position", "Rows {0}–{1} of {2} · page {3} of {4}", start + 1,
                    Math.Min(start + RowsPerPage, rows.Length), rows.Length, _page + 1, (rows.Length + RowsPerPage - 1) / RowsPerPage)
            : rows.Length == 0 ? "No rows in this view. Check coverage and reasons."
                : $"Rows {start + 1}–{Math.Min(start + RowsPerPage, rows.Length)} of {rows.Length} · page {_page + 1} of {(rows.Length + RowsPerPage - 1) / RowsPerPage}";
        _rows.Clear();
        foreach (RuleUpdateReviewRow row in rows.Skip(start).Take(RowsPerPage))
        {
            var content = new VerticalStackLayout { Spacing = 6 };
            content.Add(NativeTheme.Title(row.Title, 18));
            content.Add(NativeTheme.Body(row.Detail));
            _rows.Add(NativeTheme.Card(content));
        }
        _previous.IsEnabled = _page > 0;
        _next.IsEnabled = start + RowsPerPage < rows.Length;
        if (_scroll.Handler is not null) _ = _scroll.ScrollToAsync(0, 0, false);
    }

    private async Task FinishAsync(bool explicitlyConfirmed)
    {
        if (_closing || !ReferenceEquals(Navigation.ModalStack.LastOrDefault(), this)) return;
        object? confirmation = explicitlyConfirmed ? _comparisonScope.CaptureConfirmation() : null;
        if (explicitlyConfirmed && confirmation is null) return;
        _closing = true;
        _comparison.IsEnabled = false;
        _confirm.IsEnabled = false;
        try
        {
            await Navigation.PopModalAsync();
            _decision.Choose(explicitlyConfirmed && _comparisonScope.IsConfirmationCurrent(confirmation)
                && (_portable?.IsCurrent ?? true));
        }
        catch
        {
            _closing = false;
            _comparison.IsEnabled = _portable?.IsCurrent ?? _decision.Review.IsDisplayCurrent;
            if (_comparison.IsEnabled)
            {
                ConfigureComparison();
                RenderRows();
            }
            else UpdateConfirmation();
            await DisplayAlertAsync("Rule review", "The review could not close. Your decision was not applied. Close the review again to continue.", "OK");
        }
    }

    protected override bool OnBackButtonPressed()
    {
        _ = FinishAsync(false);
        return true;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (!_closing) _display?.Retire();
    }
}

// Bounded native inventory. This page only collects an explicit decision; Core
// revalidates ownership, target, exact sources and edition at confirmation.
internal sealed class PortableRunnerReviewPage : ContentPage
{
    private RunnerReviewDisplay? _display;
    private readonly NativePortableRunnerReview _review;
    private readonly TaskCompletionSource<bool> _decision = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly VerticalStackLayout _rows = new() { Spacing = 8 };
    private readonly Label _position = NativeTheme.Body(string.Empty);
    private readonly Button _previous = NativeTheme.ReadingButton(PhoneStrings.Get("PortableRunnerPreviousSources", "Previous sources"));
    private readonly Button _next = NativeTheme.ReadingButton(PhoneStrings.Get("PortableRunnerNextSources", "Next sources"));
    private readonly string[] _inventory;
    private int _page;
    private bool _closing;
    private const int RowsPerPage = 20;

    internal PortableRunnerReviewPage(NativePortableRunnerReview review)
    {
        _review = review;
        Title = PhoneStrings.Get("PortableRunnerReviewTitle", "Review portable runner");
        AutomationId = "portable-runner-review-page";
        NativeTheme.BindColor(this, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, NativeTheme.Paper);
        var body = new VerticalStackLayout { Padding = new Thickness(20, 18), Spacing = 12 };
        var character = review.Core.Character;
        body.Add(NativeTheme.Title(PhoneStrings.Get("PortableRunnerReviewTitle", "Review portable runner"), 24));
        body.Add(NativeTheme.Body(character is null ? PhoneStrings.Get("PortableRunnerCharacterUnavailable", "Character preview unavailable. Import cannot be confirmed.")
            : PhoneStrings.Format("PortableRunnerCharacter", "{0} · {1}\n{2} · {3}\n{4} · Karma {5} · Nuyen {6}", Text(character.Name), Text(character.Alias), Text(character.Metatype), Text(character.BuildMethod),
                character.Created ? PhoneStrings.Get("PortableRunnerCareer", "Career") : PhoneStrings.Get("CharacterSettingsSectionBuild", "Creation"),
                character.Karma, character.Nuyen)));
        body.Add(NativeTheme.Body(PhoneStrings.Format("PortableRunnerIdentity", "Edition: {0}\nContent revision {1}; saved revision {2}.\n{3}", Text(review.Ruleset), review.ContentRevision, review.SavedRevision,
            review.IsDeviceLocal ? PhoneStrings.Get("PortableRunnerLocalOwner", "Owner: device-local. This remains a local runner; no account is required.")
                : PhoneStrings.Get("PortableRunnerAccountOwner", "Owner: your current account. Account ownership is retained."))));
        var target = review.Result.Target;
        body.Add(NativeTheme.Body(review.Result.Outcome == WorkspaceContinuationRestoreOutcome.AlreadyCurrent
            ? PhoneStrings.Get("PortableRunnerAlreadyCurrent", "This exact runner and environment are already stored. Confirmation opens the current saved copy.")
            : target?.Exists == true
                ? PhoneStrings.Format("PortableRunnerExistingTarget", "Existing local runner: content revision {0}; saved revision {1}. ", target.ContentRevision, target.SavedRevision)
                    + (review.Continuation.RuleUpdatePreview is null
                        ? PhoneStrings.Get("PortableRunnerReplaceTarget", "Confirmation replaces it with this reviewed continuation.")
                        : PhoneStrings.Get("PortableRunnerCompareTarget", "Continue to compare the changes and review preservation of the current branch before adopting the incoming rules."))
                : PhoneStrings.Get("PortableRunnerNewTarget", "Confirmation adds this runner with its original character and settings, exact source order and frozen packages. No default environment will be substituted.")));
        if (!review.CanConfirm)
        {
            var refusal = NativeTheme.Body(PortableRunnerRecoveryPresentation.Message(review.Result), NativeTheme.Danger);
            refusal.AutomationId = PortableRunnerRecoveryPresentation.ReviewDecisionIdentity(review.Result);
            body.Add(refusal);
        }
        var environment = review.Environment;
        body.Add(NativeTheme.Body(environment is null ? PhoneStrings.Get("PortableRunnerInventoryUnavailable", "Frozen source inventory unavailable.")
            : PhoneStrings.Format("PortableRunnerEnvironment", "Profile: {0}\nCompatibility: {1}\nSource order: {2}\nPackages: {3}; source assets: {4}.", Text(environment.ChosenRuleProfileId), Text(environment.CompatibilityProfile), Text(environment.SourceOrder),
                environment.RequiredRulePacks.Count, environment.RequiredAssets.Count)));
        _inventory = environment is null ? [] : environment.RequiredRulePacks.Select((pack, index) =>
                PhoneStrings.Format("PortableRunnerPackage", "Package {0}: {1} · {2}", index + 1, Text(pack.Id), Text(pack.Version)))
            .Concat(environment.RequiredAssets.Select((asset, index) =>
                PhoneStrings.Format("PortableRunnerRequiredSource", "Required source {0}: {1} · {2}", index + 1, Text(asset.RelativePath), asset.Mode)))
            .Concat(environment.OrderedCustomSources.Select((asset, index) =>
                PhoneStrings.Format("PortableRunnerCustomSource", "Custom source order {0}: {1} · {2}", index + 1, Text(asset.RelativePath), asset.Mode)))
            .ToArray();
        body.Add(_position);
        body.Add(_rows);
        var paging = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 10 };
        paging.Add(_previous, 0, 0); paging.Add(_next, 1, 0); body.Add(paging);
        _previous.Clicked += (_, _) => { _page--; RenderRows(); };
        _next.Clicked += (_, _) => { _page++; RenderRows(); };
        var confirm = NativeTheme.PrimaryButton(review.Continuation.RuleUpdatePreview is null ? PhoneStrings.Get("PortableRunnerImportOpen", "Import and open") : PhoneStrings.Get("PortableRunnerCompareChanges", "Compare changes"));
        confirm.AutomationId = "portable-runner-confirm";
        confirm.IsEnabled = review.CanConfirm;
        confirm.Clicked += async (_, _) => await FinishAsync(true);
        var cancel = NativeTheme.ReadingButton(PhoneStrings.Get("PortableRunnerKeepCancel", "Keep current / cancel"));
        cancel.AutomationId = "portable-runner-cancel";
        cancel.Clicked += async (_, _) => await FinishAsync(false);
        var actions = new VerticalStackLayout { Padding = new Thickness(20, 10), Spacing = 8 };
        actions.Add(confirm); actions.Add(cancel);
        var layout = new Grid { RowDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        layout.Add(new ScrollView { Content = body }, 0, 0); layout.Add(actions, 0, 1);
        Content = layout;
        RenderRows();
    }

    internal static async Task<bool> ShowAsync(INavigation navigation, NativePortableRunnerReview review)
    {
        if (!review.IsCurrent) return false;
        var page = new PortableRunnerReviewPage(review);
        using var display = new RunnerReviewDisplay(review.Continuation, page, () => page._decision.TrySetResult(false), review);
        page._display = display;
        if (!display.Check()) return false;
        await navigation.PushModalAsync(page);
        display.Check();
        return await page._decision.Task;
    }

    private void RenderRows()
    {
        if (!_review.IsCurrent) return;
        _page = Math.Clamp(_page, 0, Math.Max(0, (_inventory.Length - 1) / RowsPerPage));
        int start = _page * RowsPerPage;
        _position.Text = _inventory.Length == 0 ? PhoneStrings.Get("PortableRunnerNoSources", "No source inventory supplied.")
            : PhoneStrings.Format("PortableRunnerSourcePosition", "Sources {0}–{1} of {2}", start + 1, Math.Min(start + RowsPerPage, _inventory.Length), _inventory.Length);
        _rows.Clear();
        foreach (string row in _inventory.Skip(start).Take(RowsPerPage)) _rows.Add(NativeTheme.Body(row));
        _previous.IsEnabled = _page > 0;
        _next.IsEnabled = start + RowsPerPage < _inventory.Length;
    }

    private static string Text(string? value) => new((value ?? string.Empty).Take(256).Where(c => !char.IsControl(c)).ToArray());
    private async Task FinishAsync(bool confirm)
    {
        if (_closing || !ReferenceEquals(Navigation.ModalStack.LastOrDefault(), this)) return;
        _closing = true;
        try { await Navigation.PopModalAsync(); _decision.TrySetResult(confirm && _review.CanConfirm); }
        catch
        {
            _closing = false;
            await DisplayAlertAsync(PhoneStrings.Get("PortableRunnerTitle", "Portable runner"), PhoneStrings.Get("PortableRunnerCloseFailed", "The review could not close. No decision was applied. Close it again to continue."), PhoneStrings.Get("Ok", "OK"));
        }
    }
    protected override bool OnBackButtonPressed() { _ = FinishAsync(false); return true; }
    protected override void OnDisappearing() { base.OnDisappearing(); if (!_closing) _display?.Retire(); }
}

// The owner or runner can change while a comparison is on screen.
// A system alert cannot retire a runner's name when the account changes.
// Keep the decision in the same display lifetime as other restore reviews.
internal sealed class OnlineRunnerReviewPage : ContentPage
{
    private readonly TaskCompletionSource<bool> _decision = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private RunnerReviewDisplay? _display;
    private readonly INavigation _host;
    private bool _closing;

    private OnlineRunnerReviewPage(INavigation host, NativeWorkspaceContinuationReview review, string name)
    {
        _host = host;
        AutomationId = "online-runner-review";
        Title = PhoneStrings.Get("OnlineContinuationTitle", "Restore workspace");
        NativeTheme.BindColor(this, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, NativeTheme.Paper);
        var summary = NativeTheme.Body(review.IncludesRuleEnvironment
            ? PhoneStrings.Format("OnlineRuleEnvironmentReview",
                "Adopt {0} and its exact private rule environment on this device? Content revision: {1}; saved revision: {2}. Both are checked together before replacing the local workspace.",
                name, review.ContentRevision, review.SavedRevision)
            : PhoneStrings.Format("OnlineContinuationReview",
                "Open {0} with complete wizard and history? Content revision: {1}; saved revision: {2}. Local conflicts will not be overwritten.",
                name, review.ContentRevision, review.SavedRevision));
        summary.AutomationId = "online-runner-review-summary";
        var confirm = NativeTheme.PrimaryButton(PhoneStrings.Get("OnlineContinuationConfirm", "Restore and open"));
        confirm.AutomationId = "online-runner-confirm";
        confirm.Clicked += async (_, _) => await FinishAsync(true);
        var cancel = NativeTheme.ReadingButton(PhoneStrings.Get("Cancel", "Cancel"));
        cancel.AutomationId = "online-runner-cancel";
        cancel.Clicked += async (_, _) => await FinishAsync(false);
        Content = new ScrollView { Content = new VerticalStackLayout {
            Padding = new Thickness(20), Spacing = 12, Children = { NativeTheme.Title(Title, 24), summary, confirm, cancel }
        } };
    }

    internal static async Task<bool> ShowAsync(INavigation navigation, NativeWorkspaceContinuationReview review, string name)
    {
        if (!review.IsDisplayCurrent || !review.CanConfirm || review.RuleUpdatePreview is not null) return false;
        var page = new OnlineRunnerReviewPage(navigation, review, name);
        using var display = new RunnerReviewDisplay(review, page, () => page._decision.TrySetResult(false));
        page._display = display;
        if (!display.Check()) return false;
        await navigation.PushModalAsync(page);
        display.Check();
        return await page._decision.Task && review.IsDisplayCurrent && review.CanConfirm;
    }

    private async Task FinishAsync(bool confirm)
    {
        if (_closing || !ReferenceEquals(_host.ModalStack.LastOrDefault(), this)) return;
        _closing = true;
        try
        {
            await _host.PopModalAsync();
            _decision.TrySetResult(confirm && _display?.Check() == true);
        }
        catch
        {
            _closing = false;
            await DisplayAlertAsync(Title!, PhoneStrings.Get("PortableRunnerCloseFailed",
                "The review could not close. No decision was applied. Close it again to continue."), PhoneStrings.Get("Ok", "OK"));
        }
    }

    protected override bool OnBackButtonPressed() { _ = FinishAsync(false); return true; }
    protected override void OnDisappearing() { base.OnDisappearing(); if (!_closing) _display?.Retire(); }
}

internal sealed class RunnerReviewDisplay : IDisposable
{
    private readonly NativeWorkspaceContinuationReview _review;
    private readonly NativePortableRunnerReview? _portable;
    private readonly ContentPage _page;
    private readonly Action _cancel;
    private readonly CancellationTokenRegistration _cancellation;
    private bool _disposed;
    private bool _retired;
    private bool _closingRetired;
    internal RunnerReviewDisplay(NativeWorkspaceContinuationReview review, ContentPage page, Action cancel, NativePortableRunnerReview? portable = null)
    {
        (_review, _page, _cancel, _portable) = (review, page, cancel, portable);
        review.Issuer.Changed += Changed;
        _cancellation = (portable?.Cancellation ?? review.Issuer.ContinuationLifetime).Register(() => Changed(null, EventArgs.Empty));
    }
    private bool IsCurrent => _portable?.IsCurrent ?? _review.IsDisplayCurrent;

    private void Changed(object? sender, EventArgs args)
    {
        if (_disposed || IsCurrent) return;
        try
        {
            if (!_page.Dispatcher.Dispatch(() => { if (!_disposed) Check(); })) _cancel();
        }
        catch (Exception error) when (error is not OutOfMemoryException) { _cancel(); }
    }
    internal bool Check()
    {
        if (!_retired && IsCurrent) return true;
        Retire();
        return false;
    }

    internal void Retire()
    {
        if (_retired) return;
        _retired = true;
        var close = NativeTheme.ReadingButton(PhoneStrings.Get("PortableRunnerCloseReview", "Close review"));
        close.Clicked += async (_, _) => await CloseRetiredAsync();
        string message = _page is OnlineRunnerReviewPage
            ? PhoneStrings.Get("DeleteRunnerChanged", "The runner or account changed. Open the runner list and try again.")
            : _portable is null
                ? PhoneStrings.Get("RuleReviewContextChanged", "This review is out of date. Close it and open the rule comparison again.")
                : PhoneStrings.Get("PortableRunnerReviewRetired", "This review is no longer current. Close it and review the file again.");
        _page.Content = new VerticalStackLayout
        {
            Padding = new Thickness(20), Spacing = 12,
            Children = { NativeTheme.Body(message), close }
        };
        _cancel();
    }
    private async Task CloseRetiredAsync()
    {
        if (_closingRetired) return;
        _closingRetired = true;
        try
        {
            if (ReferenceEquals(_page.Navigation.ModalStack.LastOrDefault(), _page))
                await _page.Navigation.PopModalAsync();
        }
        catch (Exception error) when (error is not OutOfMemoryException) { /* The neutral page can still be closed with Back. */ }
        finally { _closingRetired = false; }
    }
    public void Dispose()
    {
        _disposed = true;
        _cancellation.Dispose();
        _review.Issuer.Changed -= Changed;
    }
}
