using System.Security.Cryptography;
using System.Text;
using Chummer.Run.Contracts.Community;

namespace Chummer.Android.Platform;

// Epoch is process-local; only OwnerKey/Binding survive process death. Binding
// includes the installation and grant, so unlink/relink cannot revive old taps.
internal sealed record OriginNotificationOwner(string OwnerKey, string Binding, string Epoch);
internal sealed record OriginChapterNotice(
    string OwnerKey, string Binding, OriginChapterSource Source, string RequestId,
    string SourceDigest, string Token, DateTimeOffset NextReadUtc,
    string? CompletedTextDigest, string[] DeliveredTextDigests);
internal sealed record OriginChapterNotificationDocument(int Version, OriginChapterNotice[] Entries);
internal sealed record OriginChapterNotificationRoute(OriginNotificationOwner Owner, OriginChapterNotice Notice);
internal sealed record OriginChapterNotificationText(OriginChapterNotificationRoute Route, string Text);

internal interface IOriginChapterNotificationAccount
{
    Task<OriginNotificationOwner?> CurrentAsync(CancellationToken ct);
    bool IsCurrent(OriginNotificationOwner owner);
    // Await admission, then run synchronously under the exact credential lease.
    Task<bool> RunCurrentAsync(OriginNotificationOwner owner, Action action, CancellationToken ct);
    Task<AndroidOriginChapterResult> ReadAsync(OriginNotificationOwner owner, OriginChapterSource source, CancellationToken ct);
}

internal interface IOriginChapterNotificationStore
{
    OriginChapterNotificationDocument Load();
    void Save(OriginChapterNotificationDocument document);
}

internal interface IOriginChapterNotificationSink
{
    bool Allowed { get; }
    void Show(string token);
    void Cancel(string token);
}

internal interface IOriginChapterNotificationScheduler
{
    void Schedule(DateTimeOffset? nextReadUtc);
}

// All foreground/background work shares this singleton and the transport's
// in-flight read coalescer. No generation, acceptance, workspace restore, or
// provider credential is part of this queue.
internal sealed class OriginChapterNotificationQueue(
    IOriginChapterNotificationAccount account, IOriginChapterNotificationStore store,
    IOriginChapterNotificationSink sink, IOriginChapterNotificationScheduler scheduler,
    TimeProvider? timeProvider = null)
{
    internal static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(5);
    internal const int MaximumEntries = 128;
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private readonly SemaphoreSlim _gate = new(1, 1);

    internal static bool IsToken(string? token) => token is { Length: 64 }
        && token.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    internal static string DigestText(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private static string NewToken() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    internal async Task RestoreAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var owner = await account.CurrentAsync(ct);
            var entries = Reconcile(store.Load().Entries.ToList(), owner);
            if (owner is not null)
                foreach (var entry in entries.ToArray()) await DeliverAsync(entries, entry, owner, ct);
            Schedule(entries);
        }
        finally { _gate.Release(); }
    }

    // Called after request validation and before generation dispatch. Failure
    // stops dispatch; uncertainty leaves this exact read-only intent durable.
    internal async Task<bool> PrepareRequestAsync(OriginNotificationOwner owner, OriginChapterSource source, CancellationToken ct)
    {
        source = OriginChapterSourceIdentity.Capture(source);
        await _gate.WaitAsync(ct);
        try
        {
            if (!account.IsCurrent(owner)) return false;
            var entries = Reconcile(store.Load().Entries.ToList(), owner);
            string request = OriginChapterSourceIdentity.RequestId(source);
            var old = entries.SingleOrDefault(e => e.RequestId == request);
            if (old is not null && !MatchesSource(old, source)) return false;
            if (old is null && entries.Count >= MaximumEntries) return false;
            var entry = old ?? new OriginChapterNotice(owner.OwnerKey, owner.Binding, source,
                request, OriginChapterSourceIdentity.Digest(source), NewToken(),
                _clock.GetUtcNow() + PollInterval, null, []);
            return await account.RunCurrentAsync(owner, () =>
            {
                Replace(entries, old, entry);
                Save(entries);
                Schedule(entries);
            }, ct);
        }
        finally { _gate.Release(); }
    }

    // Only authenticated transport observations are wired here. The caller
    // supplies its captured epoch, never a UI "linked" flag or a durable stamp.
    internal async Task ObserveAsync(OriginNotificationOwner owner, OriginChapterSource source,
        AndroidOriginChapterResult result, CancellationToken ct = default)
    {
        source = OriginChapterSourceIdentity.Capture(source);
        await _gate.WaitAsync(ct);
        try
        {
            if (!account.IsCurrent(owner)) return;
            var entries = Reconcile(store.Load().Entries.ToList(), owner);
            string request = OriginChapterSourceIdentity.RequestId(source);
            var old = entries.SingleOrDefault(e => e.RequestId == request);
            if (result.Outcome == AndroidOriginChapterOutcome.Unauthorized)
            {
                foreach (var notice in entries.ToArray()) Remove(entries, notice);
                Schedule(entries); return;
            }
            if (result.Outcome == AndroidOriginChapterOutcome.Conflict
                || result.Outcome == AndroidOriginChapterOutcome.NotFound && result.MissingRegistrationConfirmed)
            { Remove(entries, old); Schedule(entries); return; }
            // A frozen source or generic outage alone is not proof of a remote
            // registration. An uncertain create IS retained for read-only recovery.
            if (result.Outcome != AndroidOriginChapterOutcome.Available && !result.UnknownRemoteOutcome) return;
            if (result.Outcome == AndroidOriginChapterOutcome.Available && result.Job is null) return;
            if (result.Job is { } accepted && accepted.RequestId == request
                && ValidJob(accepted, accepted.Source) && accepted.ReaderAcceptedTextDigest is not null)
            {
                // Authenticated acceptance ends the notification's purpose.
                // Historical reads need no local tombstone or private source.
                // Pending/review entries (and their valid taps/dedupe) stay live.
                await account.RunCurrentAsync(owner, () => { Remove(entries, old); Schedule(entries); }, ct);
                return;
            }
            if (old is null && entries.Count >= MaximumEntries) return; // preserve dedupe, never evict live work
            var entry = old ?? new OriginChapterNotice(owner.OwnerKey, owner.Binding, source,
                request, OriginChapterSourceIdentity.Digest(source), NewToken(),
                _clock.GetUtcNow() + PollInterval, null, []);
            // Optional source context recovered from another device is accepted
            // only through the normal authenticated UI read, not by background polls.
            if (result.Job is { } observed)
            {
                if (observed.RequestId != request || !ValidJob(observed, observed.Source)) return;
                if (entry.SourceDigest != observed.SourceDigest)
                {
                    sink.Cancel(entry.Token);
                    entry = entry with { Source = OriginChapterSourceIdentity.Capture(observed.Source),
                        SourceDigest = observed.SourceDigest, Token = NewToken(), CompletedTextDigest = null };
                }
                entry = Apply(entry, observed);
            }
            if (!await account.RunCurrentAsync(owner, () => { Replace(entries, old, entry); Save(entries); }, ct)) return;
            await DeliverAsync(entries, entry, owner, ct);
            Schedule(entries);
        }
        finally { _gate.Release(); }
    }

    internal Task PollAsync(CancellationToken ct = default) => PollAsync(false, ct);

    // Only an already scheduled job may retain an observation opportunity when
    // local queue/owner/status reads are temporarily unavailable. Foreground
    // discovery must not bootstrap a job without a verified registration.
    internal Task PollScheduledAsync(CancellationToken ct) => PollAsync(true, ct);

    private sealed class ObservationUnavailableException : IOException;

    private static bool IsTransientObservation(IOException error)
        => error is not EndOfStreamException and not PathTooLongException;

    private async Task PollAsync(bool scheduled, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        List<OriginChapterNotice>? entries = null;
        OriginNotificationOwner? owner = null;
        bool retryObservation = false;
        bool failed = false;

        async Task<T> ObserveAsync<T>(Func<Task<T>> read)
        {
            try { return await read(); }
            catch (IOException error) when (scheduled && IsTransientObservation(error))
            { throw new ObservationUnavailableException(); }
        }
        OriginChapterNotificationDocument LoadObservation()
        {
            try { return store.Load(); }
            catch (IOException error) when (scheduled && owner is not null && IsTransientObservation(error))
            { throw new ObservationUnavailableException(); }
        }
        try
        {
            owner = await ObserveAsync(() => account.CurrentAsync(ct));
            entries = Reconcile(LoadObservation().Entries.ToList(), owner);
            if (owner is null) return;
            foreach (var original in entries.ToArray())
            {
                ct.ThrowIfCancellationRequested();
                if (!account.IsCurrent(owner)) return;
                if (original.CompletedTextDigest is not null) { await DeliverAsync(entries, original, owner, ct); continue; }
                if (original.NextReadUtc > _clock.GetUtcNow()) continue;
                // Persist the next slot before IO. A process stop does not create
                // a tight replay loop; the only subsequent request is another read.
                var entry = original with { NextReadUtc = _clock.GetUtcNow() + PollInterval };
                if (!await account.RunCurrentAsync(owner, () => { Replace(entries, original, entry); Save(entries); }, ct)) return;
                var result = await ObserveAsync(() => account.ReadAsync(owner, entry.Source, ct));
                if (!account.IsCurrent(owner) || ct.IsCancellationRequested) return;
                if (result.Outcome == AndroidOriginChapterOutcome.Unauthorized)
                {
                    // Grant rejection invalidates every registration in this binding.
                    foreach (var notice in entries) sink.Cancel(notice.Token);
                    entries.Clear(); Save(entries); return;
                }
                if (result.Outcome == AndroidOriginChapterOutcome.Conflict
                    || result.Outcome == AndroidOriginChapterOutcome.NotFound && result.MissingRegistrationConfirmed)
                { Remove(entries, entry); continue; }
                if (result.Outcome != AndroidOriginChapterOutcome.Available || result.Job is not { } job) continue;
                if (!ValidJob(job, entry.Source)) { Remove(entries, entry); continue; }
                if (job.ReaderAcceptedTextDigest is not null)
                {
                    if (!await account.RunCurrentAsync(owner, () => Remove(entries, entry), ct)) return;
                    continue;
                }
                var updated = Apply(entry, job);
                if (!await account.RunCurrentAsync(owner, () => { Replace(entries, entry, updated); Save(entries); }, ct)) return;
                await DeliverAsync(entries, updated, owner, ct);
            }
        }
        catch (ObservationUnavailableException) { retryObservation = true; }
        // A stopped job must still reconcile any observed sign-out; its next
        // persisted slot is safe to keep when the owner remains current.
        catch (OperationCanceledException) { throw; }
        catch { failed = true; throw; }
        finally
        {
            // Reconcile a sign-out that happened while the status request awaited.
            try
            {
                // Do not let a failing final owner read mask corruption, denial,
                // a failed durable write, or another definitive failure.
                if (!failed)
                {
                    try
                    {
                        if (entries is { Count: > 0 })
                            Reconcile(entries, owner is not null && !account.IsCurrent(owner)
                                ? null : await ObserveAsync(() => account.CurrentAsync(CancellationToken.None)));
                    }
                    catch (ObservationUnavailableException) { retryObservation = true; }

                    if (owner is not null && !account.IsCurrent(owner))
                        scheduler.Schedule(null);
                    else if (retryObservation && (entries is null || entries.Any(e => e.CompletedTextDigest is null)))
                        // The one-shot job is being consumed. Even before Load
                        // succeeded, retain one bounded read-only successor.
                        scheduler.Schedule(_clock.GetUtcNow() + PollInterval);
                    else if (entries is not null) Schedule(entries);
                }
            }
            finally { _gate.Release(); }
        }
    }

    internal async Task<OriginChapterNotificationRoute?> ResolveAsync(string token, CancellationToken ct)
    {
        if (!IsToken(token)) return null;
        await _gate.WaitAsync(ct);
        try
        {
            var owner = await account.CurrentAsync(ct);
            var entries = Reconcile(store.Load().Entries.ToList(), owner);
            var entry = entries.SingleOrDefault(e => e.Token == token);
            if (owner is null || entry?.CompletedTextDigest is null || !account.IsCurrent(owner)) return null;
            return new(owner, entry);
        }
        finally { _gate.Release(); }
    }

    // The native reader separately checks the CURRENT local book/chapter before
    // calling this. Neither an intent nor a stored source grants workspace access.
    internal async Task<OriginChapterNotificationText?> ReadForTapAsync(
        OriginChapterNotificationRoute route, OriginChapterSource currentSource, CancellationToken ct)
    {
        if (!MatchesSource(route.Notice, currentSource) || !account.IsCurrent(route.Owner)) return null;
        var current = await ResolveAsync(route.Notice.Token, ct);
        if (current is null || current.Owner != route.Owner || current.Notice.SourceDigest != route.Notice.SourceDigest
            || current.Notice.CompletedTextDigest != route.Notice.CompletedTextDigest) return null;
        var read = await account.ReadAsync(route.Owner, currentSource, ct);
        if (!account.IsCurrent(route.Owner) || read.Outcome != AndroidOriginChapterOutcome.Available
            || read.Job is not { State: OriginChapterAuthoringStates.ReviewRequired, DraftText: { } text } job
            || !ValidJob(job, currentSource) || DigestText(text) != route.Notice.CompletedTextDigest) return null;
        // A concurrent UI correction may have invalidated this token during IO.
        current = await ResolveAsync(route.Notice.Token, ct);
        return current?.Owner == route.Owner && current.Notice.CompletedTextDigest == DigestText(text)
            ? new(route, text) : null;
    }

    internal bool IsCurrent(OriginChapterNotificationRoute route) => account.IsCurrent(route.Owner);
    internal async Task<bool> RunCurrentAsync(OriginChapterNotificationRoute route, Action action, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var entry = store.Load().Entries.SingleOrDefault(e => e.Token == route.Notice.Token);
            if (entry is null || entry.OwnerKey != route.Owner.OwnerKey || entry.Binding != route.Owner.Binding
                || entry.SourceDigest != route.Notice.SourceDigest || entry.CompletedTextDigest is null
                || entry.CompletedTextDigest != route.Notice.CompletedTextDigest) return false;
            return await account.RunCurrentAsync(route.Owner, action, ct);
        }
        finally { _gate.Release(); }
    }
    internal static bool MatchesSource(OriginChapterNotice entry, OriginChapterSource source)
        => entry.SourceDigest == OriginChapterSourceIdentity.Digest(source)
            && entry.RequestId == OriginChapterSourceIdentity.RequestId(source);

    private static bool ValidJob(OriginChapterAuthoringJob job, OriginChapterSource source)
    {
        try
        {
            if (job.RequestId != OriginChapterSourceIdentity.RequestId(source)
                || job.SourceDigest != OriginChapterSourceIdentity.Digest(source)
                || job.SourceDigest != OriginChapterSourceIdentity.Digest(job.Source)
                || job.Provider != "first_book_ai") return false;
            if (job.ReaderAcceptedTextDigest is not null && (job.DraftText is null
                || job.ReaderAcceptedTextDigest != DigestText(job.DraftText))) return false;
            return job.State == OriginChapterAuthoringStates.ReviewRequired
                ? !string.IsNullOrWhiteSpace(job.DraftText) && Encoding.UTF8.GetByteCount(job.DraftText) <= 64 * 1024
                    && IsToken(job.ProviderReceiptDigest)
                : job.State is OriginChapterAuthoringStates.AwaitingAuthoring or OriginChapterAuthoringStates.ReconciliationRequired
                    && job.DraftText is null && job.ProviderReceiptDigest is null;
        }
        catch (ArgumentException) { return false; }
    }

    private OriginChapterNotice Apply(OriginChapterNotice entry, OriginChapterAuthoringJob job)
    {
        if (job.State != OriginChapterAuthoringStates.ReviewRequired)
        {
            if (entry.CompletedTextDigest is null) return entry;
            sink.Cancel(entry.Token);
            return entry with { CompletedTextDigest = null, Token = NewToken(),
                NextReadUtc = _clock.GetUtcNow() + PollInterval };
        }
        string digest = DigestText(job.DraftText!);
        if (entry.CompletedTextDigest != digest)
        {
            sink.Cancel(entry.Token);
            entry = entry with { CompletedTextDigest = digest, Token = NewToken() };
        }
        return entry;
    }

    private async Task DeliverAsync(List<OriginChapterNotice> entries, OriginChapterNotice entry, OriginNotificationOwner owner, CancellationToken ct)
    {
        if (entry.CompletedTextDigest is not { } text || entry.DeliveredTextDigests.Contains(text) || !sink.Allowed
            || entry.DeliveredTextDigests.Length >= 32) return;
        await account.RunCurrentAsync(owner, () =>
        {
            // Durable at-most-once claim before Android Notify. A crash between
            // these calls can lose an alert, but never repeatedly alert on reopen.
            var claimed = entry with { DeliveredTextDigests = [.. entry.DeliveredTextDigests, text] };
            Replace(entries, entry, claimed); Save(entries);
            sink.Show(claimed.Token);
        }, ct);
    }

    private List<OriginChapterNotice> Reconcile(List<OriginChapterNotice> entries, OriginNotificationOwner? owner)
    {
        var stale = entries.Where(e => owner is null || e.OwnerKey != owner.OwnerKey || e.Binding != owner.Binding).ToArray();
        foreach (var entry in stale) { sink.Cancel(entry.Token); entries.Remove(entry); }
        if (stale.Length > 0) Save(entries);
        return entries;
    }

    private void Remove(List<OriginChapterNotice> entries, OriginChapterNotice? entry)
    {
        if (entry is null) return;
        sink.Cancel(entry.Token); entries.Remove(entry); Save(entries);
    }
    private static void Replace(List<OriginChapterNotice> entries, OriginChapterNotice? old, OriginChapterNotice next)
    { if (old is not null) entries.Remove(old); entries.Add(next); }
    private void Save(List<OriginChapterNotice> entries) => store.Save(new(1, entries.ToArray()));
    private void Schedule(List<OriginChapterNotice> entries) => scheduler.Schedule(entries
        .Where(e => e.CompletedTextDigest is null).Select(e => (DateTimeOffset?)e.NextReadUtc).Min());
}
