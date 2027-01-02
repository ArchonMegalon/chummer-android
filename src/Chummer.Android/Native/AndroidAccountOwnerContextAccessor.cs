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

    // Normal UI and mutation admission remains non-blocking. Only explicitly
    // scheduled work can wait for the short credential writer.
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

    // While scheduled reads are paused, account metadata can still be writing.
    // Permit one lease per attribute step or Play result check. Reputation performs
    // a receipt lookup before and after the write, each with its own lease.
    // Never hold a credential lease across steps, await, or retry a confirmation.
    [ThreadStatic] private static SaveAdmission? _saveAdmission;
    private sealed record SaveAdmission(AndroidAccountOwnerContextAccessor Accessor,
        OwnerContextStamp Expected, CancellationToken CancellationToken, int LeaseLimit)
    {
        internal int Remaining { get; set; } = LeaseLimit;
    }

    internal Task<T> RunSingleLeaseSaveStepAsync<T>(OwnerContextStamp expected, Func<T> step, CancellationToken ct)
        => Task.Run(() => RunSaveStep(expected, step, ct, leaseLimit: 1), ct);

    // Called on the reputation coordinator's worker thread for a single
    // synchronous commit. A later account epoch cannot acquire any of the
    // remaining leases, even when it belongs to the same linked account.
    internal T RunReputationCommit<T>(OwnerContextStamp expected, Func<T> commit, CancellationToken ct)
        => RunSaveStep(expected, commit, ct, leaseLimit: 3);

    private T RunSaveStep<T>(OwnerContextStamp expected, Func<T> step, CancellationToken ct, int leaseLimit)
    {
        if (_saveAdmission is not null || _readAdmission is not null)
            throw new InvalidOperationException("Save admission cannot be nested.");
        ct.ThrowIfCancellationRequested();
        _saveAdmission = new(this, expected, ct, leaseLimit);
        try { return step(); }
        finally { _saveAdmission = null; }
    }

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
        if (_saveAdmission is { } save)
        {
            lease = null;
            if (save.Remaining == 0 || !ReferenceEquals(save.Accessor, this) || save.Expected != expected)
                return false;
            save.Remaining--;
            using var admission = CancellationTokenSource.CreateLinkedTokenSource(save.CancellationToken);
            admission.CancelAfter(TimeSpan.FromSeconds(5));
            try { return TryAcquireWhenAvailable(expected, admission.Token, out lease); }
            catch (OperationCanceledException) when (admission.IsCancellationRequested)
            {
                // Core has not received a lease. An admitted write always runs to completion.
                lease = null;
                return false;
            }
        }
        ReadAdmission? read = _readAdmission;
        bool waitForWriter = read is not null && ReferenceEquals(read.Accessor, this);
        if (waitForWriter && read!.Expected != expected) { lease = null; return false; }
        return TryAcquire(expected, waitForWriter, waitForWriter ? read!.CancellationToken : default, out lease);
    }

    // Import runs on the serialized workspace worker. Wait before the one local
    // commit and recheck the exact authority, including its revision, under the gate.
    public bool TryAcquireForImport(OwnerContextStamp expected, CancellationToken cancellationToken,
        [NotNullWhen(true)] out IOwnerContextLease? lease)
        => TryAcquireWhenAvailable(expected, cancellationToken, out lease);

    private bool TryAcquireWhenAvailable(OwnerContextStamp expected, CancellationToken cancellationToken,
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
