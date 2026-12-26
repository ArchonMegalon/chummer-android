using Chummer.Android.Native;

namespace Chummer.Android.Sr5DowntimeCalendar.NativeCompile.Tests;

internal static class CalendarEntryPoints
{
    // Keep the entry points type checked even if a future change drops a renderer
    // from NativeCompileInputs.props or changes the coordinator it accepts.
    internal static NativePageBase Table(RunnerSessionCoordinator coordinator)
        => new PhoneTablePage(coordinator);

    internal static NativePageBase Downtime(RunnerSessionCoordinator coordinator)
        => new Sr5DowntimeCalendarWizardPage(coordinator);
}
