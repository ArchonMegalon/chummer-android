using System.Diagnostics.CodeAnalysis;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

// Only the platform-specific type test in the production adapter needs this shape.
// The exercised owner below implements Core's real lease contracts independently.
public abstract class AndroidAccountOwnerContextAccessor : IOwnerContextLeaseAccessor
{
    public abstract OwnerScope Current { get; }
    public abstract OwnerContextStamp Capture();
    public abstract bool TryAcquire(OwnerContextStamp expected, [NotNullWhen(true)] out IOwnerContextLease? lease);
    internal bool TryBorrowActiveLease(OwnerContextStamp expected, [NotNullWhen(true)] out IOwnerContextLease? lease)
        => throw new NotSupportedException("The platform account adapter is outside this managed regression.");
}

// The production coordinator's optional RunnerSession presenter is not selected.
// The test presenter forwards to the real Core service and refreshes from the real store.
public sealed class RunnerSessionCoordinator
{
    public RunnerSessionStateStub State => throw new NotSupportedException();
    public Task<CareerSkillGroupAdvanceEditorState?> PrepareCurrentCareerSkillGroupsAsync(CancellationToken token)
        => throw new NotSupportedException();
    public Task<CharacterCareerSkillGroupAdvanceResult?> AdvanceCurrentCareerSkillGroupAsync(CharacterCareerSkillGroupAdvanceCommand command, CancellationToken token)
        => throw new NotSupportedException();
    public Task<CharacterCareerSkillGroupAdvanceResult?> LookupCurrentCareerSkillGroupAsync(CharacterCareerSkillGroupAdvanceCommand command, CancellationToken token)
        => throw new NotSupportedException();
}

internal sealed class SyntheticOwner : IOwnerContextLeaseAccessor
{
    private readonly object _gate = new();
    private readonly OwnerContextStamp _stamp = new(new OwnerScope("android-skill-group-retained-test"), Guid.NewGuid().ToString("N"), 0);
    private bool _leased;
    public OwnerScope Current => _stamp.Owner;
    public OwnerContextStamp Capture() => _stamp;
    public bool TryAcquire(OwnerContextStamp expected, [NotNullWhen(true)] out IOwnerContextLease? lease)
    {
        Monitor.Enter(_gate);
        lease = null;
        if (expected != _stamp || !expected.IsValid || _leased) { Monitor.Exit(_gate); return false; }
        _leased = true;
        lease = new Lease(this, expected);
        return true;
    }
    private sealed class Lease(SyntheticOwner owner, OwnerContextStamp stamp) : IOwnerContextLease
    {
        private readonly int _thread = Environment.CurrentManagedThreadId;
        private bool _disposed;
        public OwnerContextStamp Stamp
        {
            get
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_thread != Environment.CurrentManagedThreadId) throw new InvalidOperationException("Wrong lease thread.");
                return stamp;
            }
        }
        public void Dispose()
        {
            if (_disposed) return;
            _ = Stamp;
            _disposed = true;
            owner._leased = false;
            Monitor.Exit(owner._gate);
        }
    }
}

// Real checkpoint/owner stores use this disposable file transport instead of MAUI preferences.
internal sealed class CheckpointFile(string path) : ISr5CareerCheckpointBackend
{
    public string Read() => File.Exists(path) ? File.ReadAllText(path) : string.Empty;
    public void Write(string payload)
    {
        string temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(payload);
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
    }
    public void Remove() => File.Delete(path);
}
