namespace Chummer.Android.Native;

// Only the app needs the Core refusal codes. The shared locale reader can
// also be compiled by the standalone phone resource and account tests.
public static partial class PhoneStrings
{
    internal static string? RunnerDisplayRefusal(string? error) => error switch
    {
        Chummer.Application.Workspaces.WorkspaceDisplayRefusal.ObservationEnded => Get(
            "RunnerDisplayObservationEnded", "This view has ended. Return to saved runners and select the runner again to start a new read-only check."),
        Chummer.Application.Workspaces.WorkspaceDisplayRefusal.IncompleteProjection => Get(
            "RunnerDisplayProjectionIncomplete", "This runner's details could not be displayed. Keep the saved runner. Check for an app update in Settings; if the problem continues, use Report a problem."),
        Chummer.Application.Workspaces.WorkspaceDisplayRefusal.Unavailable => Get(
            "RunnerDisplayUnavailable", "This runner could not be verified for the current account and rules. Check your account in Settings. If its rules are missing, open it on the source device with its original rules and transfer it again. Keep the saved runner."),
        _ => null
    };
}
