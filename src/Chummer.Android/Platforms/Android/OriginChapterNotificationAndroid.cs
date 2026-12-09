#if ANDROID
using Android.App;
using Android.App.Job;
using Android.Content;
using Android.OS;
using Chummer.Android.Native;
using Microsoft.Extensions.DependencyInjection;

namespace Chummer.Android.Platform;

internal sealed class AndroidOriginChapterNotifications
{
    private readonly OriginChapterNotificationQueue _queue;
    private readonly AndroidOriginChapterNotificationScheduler _scheduler;
    private readonly AndroidOriginChapterNotificationSink _sink;
    private readonly string _directory;
    private readonly SemaphoreSlim _permissionGate = new(1, 1);
    private readonly object _foregroundGate = new();
    private CancellationTokenSource? _foreground;
    private readonly OriginChapterNotificationHandoff _handoff;
    private Microsoft.Maui.Controls.Window? _window;
    private Shell? _shell;
    private RunnerSessionCoordinator? _coordinator;
    private bool _shellReady;
    private bool _navigating;

    internal AndroidOriginChapterNotifications(AndroidAccountLinkService account)
    {
        var context = global::Android.App.Application.Context;
        _directory = Path.Combine(context.NoBackupFilesDir!.AbsolutePath, "origin-chapter-notifications");
        _scheduler = new(context);
        _sink = new(context);
        _queue = new(new AndroidOriginChapterNotificationAccount(account),
            new OriginChapterNotificationFileStore(_directory), _sink, _scheduler);
        _handoff = new(TryOpenAsync, action =>
            Microsoft.Maui.Controls.Application.Current?.Dispatcher.Dispatch(() => _ = action()) == true);
        account.ChapterNotificationPreparing = _queue.PrepareRequestAsync;
        account.ChapterNotificationObserver = (owner, source, result) => SafeAsync(() => _queue.ObserveAsync(owner, source, result));
        account.Changed += (_, _) =>
        {
            _handoff.Interrupt();
            _ = RestoreAsync();
        };
    }

    internal Task RestoreAsync() => SafeAsync(() => _queue.RestoreAsync());

    internal void OnForegrounded()
    {
        _handoff.Resume();
        lock (_foregroundGate)
        {
            if (_foreground is not null) return;
            var lifetime = _foreground = new CancellationTokenSource();
            _ = Task.Run(async () =>
            {
                try
                {
                    using var timer = new PeriodicTimer(OriginChapterNotificationQueue.PollInterval);
                    do { await SafeAsync(() => _queue.PollAsync(lifetime.Token)); }
                    while (await timer.WaitForNextTickAsync(lifetime.Token));
                }
                catch (global::System.OperationCanceledException) { }
                finally
                {
                    lock (_foregroundGate)
                    {
                        if (ReferenceEquals(_foreground, lifetime)) _foreground = null;
                        lifetime.Dispose();
                    }
                }
            });
        }
    }

    internal void OnBackgrounded()
    {
        _handoff.Pause();
        lock (_foregroundGate)
        {
            _foreground?.Cancel();
            _foreground = null;
        }
    }

    internal async Task AskAtLifeModulesEntryAsync()
    {
        await _permissionGate.WaitAsync();
        try
        {
            string marker = Path.Combine(_directory, "permission-requested");
            if (!OriginChapterNotificationPermissionPolicy.ShouldAsk((int)Build.VERSION.SdkInt, _sink.Allowed, File.Exists(marker))) return;
            Directory.CreateDirectory(_directory);
            using (var file = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { file.WriteByte(1); file.Flush(flushToDisk: true); }
            AndroidPrivateFileDurability.SyncDirectory(_directory);
            await MainThread.InvokeOnMainThreadAsync(async () =>
                { _ = await Permissions.RequestAsync<OriginChapterPostNotificationPermission>(); });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException
            or PermissionException or global::Java.Lang.SecurityException) { }
        finally { _permissionGate.Release(); }
        await RestoreAsync();
    }

    internal void CaptureIntent(Intent? intent)
    {
        var context = global::Android.App.Application.Context;
        if (intent?.Action != AndroidOriginChapterNotificationSink.Action
            || intent.Component?.PackageName != context.PackageName
            || intent.Component?.ClassName != global::Java.Lang.Class.FromType(typeof(MainActivity)).Name) return;
        string? data = intent.DataString;
        const string prefix = AndroidOriginChapterNotificationSink.RoutePrefix;
        if (data is null || !data.StartsWith(prefix, StringComparison.Ordinal)) return;
        string token = data[prefix.Length..];
        if (!OriginChapterNotificationQueue.IsToken(token)) return;
        // No extras, owner IDs, workspace paths, URLs, or prose are accepted.
        _handoff.Capture(token);
    }

    // App.CreateWindow supplies the signal missing when OnResume precedes Shell.
    // One window owns subscriptions; activity recreation detaches the old tree.
    internal void AttachWindow(Microsoft.Maui.Controls.Window window)
    {
        if (_window is not null) _window.Destroying -= OnWindowDestroying;
        if (_shell is not null)
        {
            _shell.Loaded -= OnShellLoaded;
            _shell.Unloaded -= OnShellUnloaded;
            _shell.Navigating -= OnShellNavigating;
            _shell.Navigated -= OnShellNavigated;
        }
        if (_coordinator is not null) _coordinator.Changed -= OnReadinessChanged;
        _window = window;
        _shell = window.Page as Shell;
        _shellReady = _shell?.IsLoaded == true;
        _navigating = false;
        _coordinator = IPlatformApplication.Current!.Services.GetRequiredService<RunnerSessionCoordinator>();
        window.Destroying += OnWindowDestroying;
        _coordinator.Changed += OnReadinessChanged;
        if (_shell is not null)
        {
            _shell.Loaded += OnShellLoaded;
            _shell.Unloaded += OnShellUnloaded;
            _shell.Navigating += OnShellNavigating;
            _shell.Navigated += OnShellNavigated;
        }
        _handoff.Interrupt();
        if (_shellReady) _handoff.Signal();
    }

    private void OnShellLoaded(object? sender, EventArgs args)
    {
        _shellReady = true;
        _handoff.Signal();
    }

    private void OnShellUnloaded(object? sender, EventArgs args)
    {
        _shellReady = false;
        _handoff.Interrupt();
    }

    private void OnShellNavigating(object? sender, ShellNavigatingEventArgs args) => _navigating = true;
    private void OnShellNavigated(object? sender, ShellNavigatedEventArgs args)
    {
        _navigating = false;
        _handoff.Signal();
    }

    private void OnReadinessChanged(object? sender, EventArgs args) => _handoff.Signal();

    private void OnWindowDestroying(object? sender, EventArgs args)
    {
        if (!ReferenceEquals(sender, _window)) return;
        _window!.Destroying -= OnWindowDestroying;
        if (_shell is not null)
        {
            _shell.Loaded -= OnShellLoaded;
            _shell.Unloaded -= OnShellUnloaded;
            _shell.Navigating -= OnShellNavigating;
            _shell.Navigated -= OnShellNavigated;
        }
        if (_coordinator is not null) _coordinator.Changed -= OnReadinessChanged;
        _window = null;
        _shell = null;
        _coordinator = null;
        _shellReady = false;
        _handoff.Interrupt();
    }

    internal Task OpenPendingAsync()
    {
        _handoff.Signal();
        return Task.CompletedTask;
    }

    private async Task<OriginChapterOpenResult> TryOpenAsync(string token, CancellationToken ct)
    {
        var shell = _shell;
        var coordinator = _coordinator;
        bool WindowReady() => _shellReady && ReferenceEquals(shell, _shell)
            && shell?.Handler is not null && !ct.IsCancellationRequested;
        if (!WindowReady() || coordinator is null || _navigating)
            return OriginChapterOpenResult.Deferred;
        var readiness = coordinator.CaptureInitialPhoneRouteReadiness();
        if (readiness.Kind == PhoneInitialRouteReadinessKind.Pending || coordinator.State.IsBusy)
            return OriginChapterOpenResult.Deferred;
        if (readiness.Kind != PhoneInitialRouteReadinessKind.Ready)
            return OriginChapterOpenResult.Rejected;
        var route = await _queue.ResolveAsync(token, ct);
        if (route is null) return OriginChapterOpenResult.Rejected;
        if (!WindowReady() || _navigating) return OriginChapterOpenResult.Deferred;
        var current = coordinator.CaptureInitialPhoneRouteReadiness();
        if (!_queue.IsCurrent(route) || current.Owner != readiness.Owner
            || current.Owner is not { } owner || owner.Owner.Value != route.Owner.OwnerKey
            || owner.AuthorityInstanceId + ":" + owner.TransitionRevision != route.Owner.Epoch)
            return OriginChapterOpenResult.Rejected;
        if (current.Kind == PhoneInitialRouteReadinessKind.Pending || coordinator.State.IsBusy)
            return OriginChapterOpenResult.Deferred;
        if (current.Kind != PhoneInitialRouteReadinessKind.Ready)
            return OriginChapterOpenResult.Rejected;
        var page = new OriginChapterNotificationPage(coordinator, _queue, route);
        try { await shell!.Navigation.PushAsync(page); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Push may have committed before throwing. Do not duplicate a page
            // already in this stack; otherwise retain custody for a later event.
            if (!shell!.Navigation.NavigationStack.Contains(page)) throw;
        }
        // A committed page stays in custody of this window even if unloading
        // races the animation. Reopening it on reload would duplicate the tap.
        return ReferenceEquals(shell, _shell)
            ? OriginChapterOpenResult.Opened : OriginChapterOpenResult.Deferred;
    }

    internal async Task RunJobAsync(CancellationToken ct, Action finished)
    {
        _scheduler.BeginJob();
        try { await SafeAsync(() => _queue.PollScheduledAsync(ct)); }
        finally
        {
            try { finished(); }
            finally { _scheduler.EndJob(); }
        }
    }

    private async Task SafeAsync(Func<Task> operation)
    {
        try { await operation(); }
        catch (global::System.OperationCanceledException) { }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
            or InvalidOperationException or System.Text.Json.JsonException or global::Java.Lang.SecurityException)
        {
            // Fail closed on local corruption/platform denial, without putting
            // private source or raw exception text into diagnostics.
            _scheduler.Schedule(null);
        }
    }
}

public sealed class OriginChapterPostNotificationPermission : Permissions.BasePlatformPermission
{
    public override (string androidPermission, bool isRuntime)[] RequiredPermissions
        => Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu
            ? [(global::Android.Manifest.Permission.PostNotifications, true)] : [];
}

internal sealed class AndroidOriginChapterNotificationSink(Context context) : IOriginChapterNotificationSink
{
    internal const string Action = "com.myexternalbrain.chummer.ORIGIN_CHAPTER_READY";
    internal const string RoutePrefix = "chummer-origin-notice://open/";
    private const string Channel = "origin-chapters-v1";
    private const int NoticeId = 9665;
    private NotificationManager Manager => (NotificationManager)context.GetSystemService(Context.NotificationService)!;

    public bool Allowed => Manager.AreNotificationsEnabled()
        && (Build.VERSION.SdkInt < BuildVersionCodes.O || Manager.GetNotificationChannel(Channel)?.Importance != NotificationImportance.None);

    private Intent IntentFor(string token) => new Intent(context, typeof(MainActivity))
        .SetAction(Action)!.SetData(global::Android.Net.Uri.Parse(RoutePrefix + token))!
        .AddFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);

    public void Show(string token)
    {
        if (!OriginChapterNotificationQueue.IsToken(token) || !Allowed) return;
        var copy = OriginChapterNotificationCopy.Resolve();
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            Manager.CreateNotificationChannel(new NotificationChannel(Channel, copy.Channel, NotificationImportance.Default)
                { LockscreenVisibility = NotificationVisibility.Private });
        using var intent = IntentFor(token);
        using var pending = PendingIntent.GetActivity(context, 0, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
        using var builder = Build.VERSION.SdkInt >= BuildVersionCodes.O
            ? new Notification.Builder(context, Channel) : new Notification.Builder(context);
        using var notice = builder.SetSmallIcon(context.ApplicationInfo!.Icon)!
            .SetContentTitle(copy.Title)!.SetContentText(copy.Body)!
            .SetVisibility(NotificationVisibility.Private)!.SetOnlyAlertOnce(true)!
            .SetAutoCancel(true)!.SetContentIntent(pending)!.Build();
        Manager.Notify(token, NoticeId, notice);
    }

    public void Cancel(string token)
    {
        Manager.Cancel(token, NoticeId);
        using var intent = IntentFor(token);
        using var pending = PendingIntent.GetActivity(context, 0, intent, PendingIntentFlags.Immutable | PendingIntentFlags.NoCreate);
        pending?.Cancel();
    }
}

internal sealed class AndroidOriginChapterNotificationScheduler(Context context) : IOriginChapterNotificationScheduler
{
    private const int JobId = 9665;
    private readonly object _gate = new();
    private int _running;
    private DateTimeOffset? _next;
    private JobScheduler Scheduler => (JobScheduler)context.GetSystemService(Context.JobSchedulerService)!;

    internal void BeginJob()
    {
        lock (_gate)
        {
            _running++;
            // Also retain a bounded slot if Android stops this observation
            // before it can load the queue. Terminal results overwrite it.
            _next = DateTimeOffset.UtcNow + OriginChapterNotificationQueue.PollInterval;
        }
    }
    internal void EndJob() { lock (_gate) { if (--_running == 0) ScheduleCore(_next); } }
    public void Schedule(DateTimeOffset? nextReadUtc)
    {
        lock (_gate)
        {
            _next = nextReadUtc;
            if (_running == 0) ScheduleCore(nextReadUtc);
        }
    }
    private void ScheduleCore(DateTimeOffset? due)
    {
        if (due is null) { Scheduler.Cancel(JobId); return; }
        long milliseconds = due.Value.ToUnixTimeMilliseconds();
        if (Scheduler.GetPendingJob(JobId)?.Extras?.GetLong("due", -1) == milliseconds) return;
        using var extras = new PersistableBundle();
        extras.PutLong("due", milliseconds);
        using var component = new ComponentName(context, global::Java.Lang.Class.FromType(typeof(OriginChapterNotificationJobService)));
        using var builder = new JobInfo.Builder(JobId, component);
        using var job = builder.SetRequiredNetworkType(NetworkType.Any)!
            .SetMinimumLatency(Math.Max(0, milliseconds - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()))!
            .SetPersisted(true)!.SetExtras(extras)!.Build();
        if (Scheduler.Schedule(job) != JobScheduler.ResultSuccess)
            throw new InvalidOperationException("Chapter status scheduling was declined.");
    }
}

[Service(Name = "com.myexternalbrain.chummer.OriginChapterNotificationJobService",
    Permission = "android.permission.BIND_JOB_SERVICE", Exported = true)]
public sealed class OriginChapterNotificationJobService : JobService
{
    private CancellationTokenSource? _lifetime;
    public override bool OnStartJob(JobParameters? parameters)
    {
        if (parameters is null) return false;
        var startup = IPlatformApplication.Current?.Services.GetService<AndroidStartupServices>();
        if (startup is null) return false;
        var lifetime = new CancellationTokenSource();
        _lifetime = lifetime;
        _ = RunAsync(startup, parameters, lifetime);
        return true;
    }
    private async Task RunAsync(AndroidStartupServices startup, JobParameters parameters, CancellationTokenSource lifetime)
    {
        try
        {
            // Stopping this job cancels only its wait, not process-wide preparation.
            IServiceProvider runtime = await startup.Ready.WaitAsync(lifetime.Token);
            var notifications = runtime.GetRequiredService<AndroidOriginChapterNotifications>();
            await notifications.RunJobAsync(lifetime.Token, () =>
            {
                if (!lifetime.IsCancellationRequested) JobFinished(parameters, false);
            });
        }
        catch (System.OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError("Chapter job startup failed ({0}).", exception.GetType().Name);
            if (!lifetime.IsCancellationRequested) JobFinished(parameters, false);
        }
        finally
        {
            Interlocked.CompareExchange(ref _lifetime, null, lifetime);
            lifetime.Dispose();
        }
    }
    public override bool OnStopJob(JobParameters? parameters)
    {
        _lifetime?.Cancel();
        return true; // system retry is still read-only and respects the persisted next slot
    }
}
#endif
