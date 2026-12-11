using System.Globalization;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal static class Sr5LocalPlayRecoveryText
{
    internal static string? ForMessage(string message, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentUICulture;
        return message switch
        {
            "The original indirect cast was not applied. It made no changes. Choose Reload current local play to continue."
                => Text("The original indirect cast was not applied. It made no changes. Choose “Reload current local play” to continue.", culture),
            "The original local action was not applied. It made no changes. Choose Reload current local play to continue."
                => Text("The original local action was not applied. It made no changes. Choose “Reload current local play” to continue.", culture),
            "Core has no prepared operation for this ID. Only the exact saved request may be explicitly sent while its version is current."
                or "Core has no prepared operation for this ID. You may explicitly send the saved original request if its runner version is still current."
                => Text("Play found no record of this request. If the runner version still matches, choose “Send saved original request” to review it before sending.", culture),
            "The original request is prepared but its outcome is uncertain. Retain it for inspection; it cannot be replayed."
                => Text("The request is saved. Its result is still unknown. Choose “Recover original local result” to check again.", culture),
            "Original mechanical custody could not be verified. Keep this request and inspect again."
                => Text("Play could not verify the result. The request is still saved. Choose “Recover original local result” to check again.", culture),
            "Local play could not read its saved requests. Reload this runner to try again. No action was sent."
                => Text("Play could not read the saved requests. Reload this runner to try again. No action was sent.", culture),
            "Original local action recovered. Reload current play to continue."
                => Text("The original result was recovered. Choose “Reload current local play” to continue.", culture),
            _ => null
        };
    }
}
