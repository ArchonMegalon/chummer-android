using System.Security.Cryptography;
using System.Text;
using Chummer.Application.Owners;
using Chummer.Contracts.Owners;
using Chummer.Run.Contracts.Community;

namespace Chummer.Android.Platform;

public sealed partial class AndroidAccountLinkService
{
    internal Func<OriginNotificationOwner, OriginChapterSource, AndroidOriginChapterResult, Task>? ChapterNotificationObserver { get; set; }
    internal Func<OriginNotificationOwner, OriginChapterSource, CancellationToken, Task<bool>>? ChapterNotificationPreparing { get; set; }
    private readonly object _chapterStatusGate = new();
    private readonly Dictionary<(OwnerContextStamp Owner, string Source), Task<AndroidOriginChapterResult>> _chapterStatusReads = new();

    // UI and JobService join the same in-flight signed status read. Cancellation
    // detaches a waiter; it never cancels another reader or replays a generation.
    internal Task<AndroidOriginChapterResult> ReadChapterStatusForNotificationAsync(
        OwnerContextStamp owner, OriginChapterSource source, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return Task.FromCanceled<AndroidOriginChapterResult>(ct);
        OriginChapterSource captured;
        try { captured = OriginChapterSourceIdentity.Capture(source); }
        catch (ArgumentException) { return Task.FromResult(new AndroidOriginChapterResult(AndroidOriginChapterOutcome.Unavailable)); }
        var key = (owner, OriginChapterSourceIdentity.Digest(captured));
        Task<AndroidOriginChapterResult> read;
        lock (_chapterStatusGate)
        {
            if (!_chapterStatusReads.TryGetValue(key, out read!) || read.IsCompleted)
            {
                read = ChapterRequestAsync(owner, captured, create: false, CancellationToken.None);
                _chapterStatusReads[key] = read;
                _ = read.ContinueWith(_ =>
                {
                    lock (_chapterStatusGate)
                        if (_chapterStatusReads.TryGetValue(key, out var active) && ReferenceEquals(active, read))
                            _chapterStatusReads.Remove(key);
                }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            }
        }
        return read.WaitAsync(ct);
    }

    private async Task<AndroidOriginChapterResult> ObserveChapterNotificationAsync(
        OwnerContextStamp stamp, OriginChapterSource source, Func<OriginChapterSource, Task<AndroidOriginChapterResult>> request)
    {
        OriginChapterSource captured;
        try { captured = OriginChapterSourceIdentity.Capture(source); }
        catch (ArgumentException) { return new(AndroidOriginChapterOutcome.Unavailable); }
        var result = await request(captured);
        // A failed notification write must not hide a completed generation or
        // convert it into an uncertain job. No diagnostic includes source/prose.
        try
        {
            var state = RequireContinuationOwner(stamp);
            if (ChapterNotificationObserver is { } observe && NotificationOwner(state) is { } owner)
                await observe(owner, captured, result);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
            or InvalidOperationException or System.Text.Json.JsonException or CryptographicException) { }
        return result;
    }

    internal static OriginNotificationOwner? NotificationOwner(AndroidAccountOwnerState? state)
    {
        if (state is null || state.DeviceLocal || state.InstallationId is null || state.GrantId is null
            || !AndroidAccountOwnerKey.TryCreate(state.SubjectId, out string ownerKey)) return null;
        // Length-prefix components rather than ambiguous delimiter concatenation.
        string binding = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"origin-notice-v1:{state.InstallationId.Length}:{state.InstallationId}:{state.GrantId.Length}:{state.GrantId}:{ownerKey}")));
        return new(ownerKey, binding, state.Issuer + ":" + state.Revision);
    }

    internal async Task<bool> RunNotificationCurrentAsync(OriginNotificationOwner owner, Action action, CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var state = OwnerAuthority.Capture();
            if (state is null || NotificationOwner(state) != owner) return false;
            if (OwnerAuthority.TryAcquire(state, out var lease))
            {
                // The lease is thread-affine: only admission awaits, never its body.
                using (lease) action();
                return true;
            }
            // A writer can hold the gate without changing authority. Await its
            // release without blocking the UI, then retry the exact epoch check.
            await _credentialCommitGate.WaitAsync(ct);
            _credentialCommitGate.Release();
        }
    }
}

internal sealed class AndroidOriginChapterNotificationAccount(AndroidAccountLinkService account) : IOriginChapterNotificationAccount
{
    public async Task<OriginNotificationOwner?> CurrentAsync(CancellationToken ct)
    {
        await account.InitializeOwnerContextAsync(ct); // local secure installation read only
        return AndroidAccountLinkService.NotificationOwner(account.OwnerAuthority.Capture());
    }

    public bool IsCurrent(OriginNotificationOwner owner)
        => AndroidAccountLinkService.NotificationOwner(account.OwnerAuthority.Capture()) == owner;

    public Task<bool> RunCurrentAsync(OriginNotificationOwner owner, Action action, CancellationToken ct)
        => account.RunNotificationCurrentAsync(owner, action, ct);

    public Task<AndroidOriginChapterResult> ReadAsync(OriginNotificationOwner owner, OriginChapterSource source, CancellationToken ct)
    {
        var state = account.OwnerAuthority.Capture();
        if (AndroidAccountLinkService.NotificationOwner(state) != owner || state is null)
            return Task.FromResult(new AndroidOriginChapterResult(AndroidOriginChapterOutcome.Unauthorized));
        var stamp = new OwnerContextStamp(new OwnerScope(owner.OwnerKey), state.Issuer, state.Revision);
        return account.ReadChapterStatusForNotificationAsync(stamp, source, ct);
    }
}
