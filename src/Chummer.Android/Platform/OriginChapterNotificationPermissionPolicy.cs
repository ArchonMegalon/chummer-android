namespace Chummer.Android.Platform;

internal static class OriginChapterNotificationPermissionPolicy
{
    // Caller durably records the attempt before showing the OS dialog. Denial
    // never disables Life Modules and is not followed by another automatic ask.
    internal static bool ShouldAsk(int apiLevel, bool allowed, bool alreadyAsked)
        => apiLevel >= 33 && !allowed && !alreadyAsked;
}
