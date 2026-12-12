using System.Globalization;
using System.Resources;

namespace Chummer.Android.Native;

/// <summary>
/// Resource-backed native phone copy. Callers provide an explicit English fallback so a missing
/// or damaged satellite assembly remains usable and can be detected by completeness tests.
/// </summary>
public static class PhoneStrings
{
    internal static string CollectionToggleLabel(string? label, string fallback) =>
        string.IsNullOrWhiteSpace(label) ? fallback : label switch
        {
            "Registered" => Get("CollectionToggleRegistered", "Registered"),
            "Bound" => Get("CollectionToggleBound", "Bound"),
            _ => label
        };

    internal static string SavedAfterRunSyncHint() => Get("SavedAfterRunSyncHint",
        "Saved on this device. When connected, open Runners and choose Sync saved runner to send this After Run result to Windows through your linked account. Any earlier unconfirmed upload is checked first. Do not record the reward or settle the run again.");

    internal static string SavedGearSyncHint() => Get("SavedGearSyncHint",
        "Saved on this device. When connected, open Runners and choose Sync saved runner to send these changes to Windows through your linked account. Any earlier unconfirmed upload is checked first. Do not repeat the gear change.");

    internal static string SavedRunnerOnlineUnconfirmed(bool? pending) => pending switch
    {
        true => Get("SyncSavedPending", "Saved on this device. The last upload is not yet confirmed. When connected, open this runner with the original account and choose “Check whether the last upload was saved”."),
        false => Get("SyncSavedNeedsSave", "Saved on this device. Online saving is not confirmed. When connected, open this runner with the original account and choose Sync saved runner in Runners. Do not repeat the change."),
        _ => Get("SyncSavedUnavailable", "Saved on this device. Online saving could not be confirmed. Keep your local runner and check whether the last upload was saved when connected.")
    };

    // Only the platform's category name crosses this copy boundary, never exception text.
    // Keep this resource helper independent of Android/platform assemblies.
    internal static string CharacterPdfFailure(string category) => category switch
    {
        "Capacity" => Get("CharacterPdfCapacity", "PDF share storage is full. Temporary copies are kept for 7 days; "
            + "try again after older copies expire. Expired copies are removed automatically "
            + "on app startup or your next share attempt."),
        "Busy" => Get("CharacterPdfBusy", "Another PDF is still finishing. Please try again shortly."),
        "Unavailable" => Get("CharacterPdfUnavailable", "PDF sharing is unavailable on this device. Return to the sheet and try again."),
        "ChooserUnavailable" => Get("CharacterPdfChooserFailed", "The share chooser could not be opened. Return to the sheet and try again."),
        "StorageFull" => Get("CharacterPdfStorageFull", "Your device storage is full. Free some space, then try sharing the PDF again."),
        _ => Get("CharacterPdfPreparationFailed", "The current character sheet could not be prepared. Please try again.")
    };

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

    // The shared presenter retains canonical English feedback. Translate only
    // exact known notices at the display boundary, never the underlying state
    // or arbitrary exception/user text. In particular this grants no save or
    // account-recovery authority.
    internal static string? RunnerNotice(string? notice)
    {
        switch (notice)
        {
            case "Saved.":
            case "Damage saved.":
                return Get("RunnerNoticeSaved", "Saved.");
            case "Damage track updated.":
                return Get("RunnerNoticeDamageUpdated",
                    "Damage track updated. This change is not saved yet. Save this runner to keep it.");
            case "The damage change could not be verified for the original runner. Reopen it to review the outcome before retrying.":
                return Get("RunnerNoticeDamageUnverified",
                    "The damage change could not be verified for the original runner. Reopen that same runner and review the outcome before trying again.");
            case "Application settings saved.":
                return Get("RunnerNoticeSettingsSaved", "Application settings saved.");
            case "Account recovery is still finishing.":
                return Get("RunnerNoticeAccountRecovery", "Account recovery is still finishing.");
            case "Workspace verification unavailable. Recent-file attribution was not recorded.":
                return Get("RunnerNoticeVerificationUnavailable",
                    "Workspace verification unavailable. Recent-file attribution was not recorded.");
            case "Restored 1 runner dossier.":
                return Get("RunnerNoticeRestoredOne", "Restored 1 runner dossier.");
        }

        const string prefix = "Restored ";
        const string suffix = " runner dossiers.";
        if (notice is not null && notice.StartsWith(prefix, StringComparison.Ordinal)
            && notice.EndsWith(suffix, StringComparison.Ordinal)
            && notice.Length > prefix.Length + suffix.Length)
        {
            ReadOnlySpan<char> digits = notice.AsSpan(prefix.Length,
                notice.Length - prefix.Length - suffix.Length);
            if (int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int count)
                && count != 1
                && digits.SequenceEqual(count.ToString(CultureInfo.InvariantCulture).AsSpan()))
                return Format("RunnerNoticeRestoredMany", "Restored {0} runner dossiers.", count);
        }

        return notice;
    }

    // Display only. Workspace selection/deletion must continue using the retained
    // typed identity, never this label (names and aliases need not be unique).
    internal static string RunnerName(string? name, string? alias)
    {
        name = name?.Trim();
        alias = alias?.Trim();
        if (string.IsNullOrWhiteSpace(name))
            return string.IsNullOrWhiteSpace(alias) ? Get("RunnerFallback", "Runner") : alias;
        if (string.IsNullOrWhiteSpace(alias)
            || string.Equals(alias, "Runner", StringComparison.OrdinalIgnoreCase)
            || string.Equals(alias, name, StringComparison.OrdinalIgnoreCase)) return name;
        return $"{alias} · {name}";
    }

    private static readonly ResourceManager ResourceManager = new(
        "Chummer.Android.Resources.Localization.PhoneStrings",
        typeof(PhoneStrings).Assembly);

    public static string Get(string key, string englishFallback, CultureInfo? culture = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(englishFallback);
        try
        {
            return ResourceManager.GetString(key, culture ?? CultureInfo.CurrentUICulture)
                   ?? englishFallback;
        }
        catch (MissingManifestResourceException)
        {
            // Platform-neutral compile gates intentionally omit Android resource satellites.
            return englishFallback;
        }
    }

    public static string Format(
        string key,
        string englishFallback,
        params object?[] arguments)
        => string.Format(
            CultureInfo.CurrentCulture,
            Get(key, englishFallback),
            arguments);
}
