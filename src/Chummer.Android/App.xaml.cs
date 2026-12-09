using Chummer.Android.Native;
using Chummer.Android.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace Chummer.Android;

public partial class App : Microsoft.Maui.Controls.Application
{
    private readonly AndroidStartupServices _startup;

    public App(AndroidStartupServices startup)
    {
        ArgumentNullException.ThrowIfNull(startup);
        InitializeComponent();
        _startup = startup;
    }

    // Android may recreate its Activity (for example after a font-scale change).
    // A previous Shell contains handlers tied to the disposed window scope.
    // Keep the runner coordinator in DI, but create a fresh visual tree per window.
    protected override Window CreateWindow(IActivationState? activationState)
    {
        var status = new Label { Text = PhoneStrings.Get("StartupPreparing", "Preparing Chummer…") };
        var progress = new ActivityIndicator { IsRunning = true };
        var page = new ContentPage
        {
            AutomationId = "startup-preparing",
            Content = new VerticalStackLayout
            {
                Padding = 24, Spacing = 16, VerticalOptions = LayoutOptions.Center,
                Children = { progress, status }
            }
        };
        var window = new Window(page);
        bool retired = false;
        bool started = false;
        window.Destroying += (_, _) => retired = true;
        page.Loaded += async (_, _) =>
        {
            if (started || retired) return;
            started = true;
            try
            {
                IServiceProvider services = await _startup.Ready.ConfigureAwait(false);
                // Preparation never creates views. Recheck the window on its UI
                // thread even if Android did not install a synchronization context.
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    if (retired) return;
                    window.Page = services.GetRequiredService<MainShell>();
#if ANDROID
                    services.GetRequiredService<AndroidOriginChapterNotifications>().AttachWindow(window);
#endif
                });
            }
            catch (Exception exception)
            {
                System.Diagnostics.Trace.TraceError("Chummer startup failed ({0}).", exception.GetType().Name);
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    if (retired) return;
                    progress.IsRunning = false;
                    page.AutomationId = "startup-failed";
                    status.Text = PhoneStrings.Get("StartupFailed",
                        "Chummer could not start. Close and reopen the app. If this continues, contact support.");
                    if (!ReferenceEquals(window.Page, page)) window.Page = page;
                });
            }
        };
        return window;
    }
}
