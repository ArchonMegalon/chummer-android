using System.Diagnostics.CodeAnalysis;
using Chummer.Android.Platform;
using Chummer.Application.Owners;
using Chummer.Contracts.Owners;
using Chummer.Desktop.Runtime;
using Chummer.Presentation;

namespace Chummer.Android.Native;

/// <summary>Core's lease boundary over the actual Android credential writer.</summary>
public sealed class AndroidAccountOwnerContextAccessor(AndroidAccountLinkService account)
    : IQueuedWorkspaceImportOwnerAccessor, IQueuedRuleEnvironmentReviewOwner
{
    private readonly AndroidAccountOwnerAuthority _authority = account.OwnerAuthority;
    private CoreLease? _activeLease;
    private readonly SemaphoreSlim _scheduledReadGate = new(1, 1);
    [ThreadStatic] private static ReadAdmission? _readAdmission;

    // Only a deliberately scheduled, synchronous local read may wait for the
    // short credential writer. Normal UI/mutation admission stays non-blocking.
    // The scope does not flow into async work and holds no lease itself: Core
    // and the reading store each acquire/release their own exact owner lease.
    internal Task<T> RunReadAsync<T>(OwnerContextStamp expected, Func<T> read, CancellationToken ct)
        => Task.Run(() => RunScheduledRead(expected, read, ct), ct);

    // For a caller already dispatched by the background projection queue.
    // Never use this on the UI thread or around a mutation. No lease is held
    // here, and no asynchronous continuation inherits this admission.
    internal T RunScheduledRead<T>(OwnerContextStamp expected, Func<T> read, CancellationToken ct)
    {
        ReadAdmission? previous = _readAdmission;
        // A page may leave while its synchronous Core read is still returning.
        // Coordinate these scheduled reads separately from the credential lease:
        // Save can await their completion without weakening Core admission or
        // blocking the UI thread. Nested reads share their outer scheduling slot.
        bool ownsSlot = previous is null || !ReferenceEquals(previous.Accessor, this);
        if (ownsSlot) _scheduledReadGate.Wait(ct);
        _readAdmission = new(this, expected, ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            T result = read();
            ct.ThrowIfCancellationRequested();
            return result;
        }
        finally
        {
            _readAdmission = previous;
            if (ownsSlot) _scheduledReadGate.Release();
        }
    }

    IWorkspaceRuleEnvironmentReview IQueuedRuleEnvironmentReviewOwner.ReadRuleEnvironmentReview(
        OwnerContextStamp owner, Func<IWorkspaceRuleEnvironmentReview> read, CancellationToken cancellationToken)
    {
        IWorkspaceRuleEnvironmentReview? issued = null;
        try
        {
            return RunScheduledRead(owner, () => issued = read(), cancellationToken);
        }
        catch
        {
            issued?.Dispose();
            throw;
        }
    }

    internal async Task<IDisposable> PauseScheduledReadsAsync(CancellationToken ct)
    {
        if (_readAdmission is { } read && ReferenceEquals(read.Accessor, this))
            throw new InvalidOperationException("A scheduled read cannot pause itself.");
        await _scheduledReadGate.WaitAsync(ct).ConfigureAwait(false);
        return new ScheduledReadPause(_scheduledReadGate);
    }

    private sealed class ScheduledReadPause(SemaphoreSlim gate) : IDisposable
    {
        private SemaphoreSlim? _gate = gate;
        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Release();
    }

    private sealed record ReadAdmission(AndroidAccountOwnerContextAccessor Accessor,
        OwnerContextStamp Expected, CancellationToken CancellationToken);

    public Task InitializeAsync(CancellationToken cancellationToken = default)
        => account.InitializeOwnerContextAsync(cancellationToken);

    public OwnerScope Current => Capture() is { IsValid: true } stamp
        ? stamp.Owner : throw new InvalidOperationException("The Android workspace owner is unavailable.");

    public OwnerContextStamp Capture()
    {
        CoreLease? lease = Volatile.Read(ref _activeLease);
        if (lease is not null && lease.IsActiveOnCurrentThread) return lease.Stamp;
        return ToStamp(_authority.Capture());
    }

    // Used by a synchronous Career operation already guarded by the same owner's lease.
    // The view cannot release that lease or extend its thread or lifetime.
    internal bool TryBorrowActiveLease(OwnerContextStamp expected, [NotNullWhen(true)] out IOwnerContextLease? lease)
    {
        var active = Volatile.Read(ref _activeLease);
        if (active is null || !active.IsActiveOnCurrentThread || active.Stamp != expected)
        {
            lease = null;
            return false;
        }

        lease = new BorrowedLease(active);
        return true;
    }

    private sealed class BorrowedLease(IOwnerContextLease ownerLease) : IOwnerContextLease
    {
        private IOwnerContextLease? _source = ownerLease;
        public OwnerContextStamp Stamp => Volatile.Read(ref _source)?.Stamp
            ?? throw new ObjectDisposedException(nameof(BorrowedLease));
        public void Dispose() => Interlocked.Exchange(ref _source, null);
    }

    public bool TryAcquire(OwnerContextStamp expected, [NotNullWhen(true)] out IOwnerContextLease? lease)
    {
        ReadAdmission? read = _readAdmission;
        bool waitForWriter = read is not null && ReferenceEquals(read.Accessor, this);
        if (waitForWriter && read!.Expected != expected) { lease = null; return false; }
        return TryAcquire(expected, waitForWriter, waitForWriter ? read!.CancellationToken : default, out lease);
    }

    // Import runs on the serialized workspace worker. Wait before the one local
    // commit and recheck the exact authority, including its revision, under the gate.
    public bool TryAcquireForImport(OwnerContextStamp expected, CancellationToken cancellationToken,
        [NotNullWhen(true)] out IOwnerContextLease? lease)
    {
        if (!TryAcquire(expected, true, cancellationToken, out lease)) return false;
        // SemaphoreSlim can grant a released slot as cancellation is observed.
        // Admission ends here. After it succeeds the one commit runs to completion.
        if (cancellationToken.IsCancellationRequested)
        {
            lease.Dispose();
            lease = null;
            cancellationToken.ThrowIfCancellationRequested();
        }
        return true;
    }

    private bool TryAcquire(OwnerContextStamp expected, bool waitForWriter, CancellationToken cancellationToken,
        [NotNullWhen(true)] out IOwnerContextLease? lease)
    {
        lease = null;
        if (_authority.IsLeaseHeldOnCurrentThread) return false;
        AndroidAccountOwnerState? current = _authority.Capture();
        if (!expected.IsValid || current is null || ToStamp(current) != expected
            || !_authority.TryAcquire(current, out IDisposable? credentialLease, waitForWriter,
                cancellationToken)) return false;
        var acquired = new CoreLease(this, expected, credentialLease!);
        Volatile.Write(ref _activeLease, acquired);
        lease = acquired;
        return true;
    }

    private static OwnerContextStamp ToStamp(AndroidAccountOwnerState? state)
    {
        if (state is null) return default;
        if (state.DeviceLocal) return new(OwnerScope.LocalSingleUser, state.Issuer, state.Revision);
        return AndroidAccountOwnerKey.TryCreate(state.SubjectId, out string ownerKey)
            ? new(new OwnerScope(ownerKey), state.Issuer, state.Revision)
            : default;
    }

    private sealed class CoreLease(AndroidAccountOwnerContextAccessor owner, OwnerContextStamp stamp,
        IDisposable credentialLease) : IOwnerContextLease
    {
        private IDisposable? _credentialLease = credentialLease;
        private readonly int _thread = Environment.CurrentManagedThreadId;
        internal bool IsActiveOnCurrentThread => Volatile.Read(ref _credentialLease) is not null
            && _thread == Environment.CurrentManagedThreadId;
        public OwnerContextStamp Stamp => IsActiveOnCurrentThread ? stamp
            : throw new InvalidOperationException("The Android owner lease is inactive on this thread.");
        public void Dispose()
        {
            IDisposable? held = Volatile.Read(ref _credentialLease);
            if (held is null) return;
            if (!IsActiveOnCurrentThread)
                throw new InvalidOperationException("The Android owner lease must be released on its acquiring thread.");
            Interlocked.CompareExchange(ref owner._activeLease, null, this);
            Interlocked.Exchange(ref _credentialLease, null);
            held.Dispose();
        }
    }
}
