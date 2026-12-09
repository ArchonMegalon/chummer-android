using Android.App;
using Android.Runtime;
using Chummer.Android.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace Chummer.Android;

[Application(AllowBackup = false, UsesCleartextTraffic = false)]
public sealed class MainApplication : MauiApplication
{
    public MainApplication(nint handle, JniHandleOwnership ownership)
        : base(handle, ownership)
    {
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    public override void OnCreate()
    {
        base.OnCreate();
        // Local installation/queue recovery only. Permission belongs to the
        // deliberate Life Modules entry, not startup or background jobs.
        _ = RestoreNotificationsAsync();
    }

    private async Task RestoreNotificationsAsync()
    {
        try
        {
            IServiceProvider runtime = await Services.GetRequiredService<AndroidStartupServices>().Ready;
            await runtime.GetRequiredService<AndroidOriginChapterNotifications>().RestoreAsync();
        }
        catch (Exception exception)
        {
            // The foreground startup page reports preparation failures. Background
            // launches must also observe the task without blocking Application.OnCreate.
            System.Diagnostics.Trace.TraceError("Startup notification recovery failed ({0}).", exception.GetType().Name);
        }
    }
}
