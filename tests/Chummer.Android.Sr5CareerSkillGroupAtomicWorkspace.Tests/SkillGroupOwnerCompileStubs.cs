// Host-only seams. Pricing, quote integrity and transactions are linked from Core.
namespace Chummer.Contracts.Owners
{
    public readonly record struct OwnerScope(string NormalizedValue)
    {
        public static OwnerScope LocalSingleUser => new("local");
        public bool IsLocalSingleUser => this == LocalSingleUser;
    }
}

namespace Chummer.Application.Owners
{
    using Chummer.Contracts.Owners;
    public readonly record struct OwnerContextStamp(OwnerScope Owner, string Session, long Generation)
    {
        public bool IsValid => Generation > 0 && !string.IsNullOrEmpty(Session);
    }
    public interface IOwnerContextAccessor { OwnerScope Current { get; } }
    public interface IOwnerContextLeaseAccessor : IOwnerContextAccessor
    {
        OwnerContextStamp Capture();
        bool TryAcquire(OwnerContextStamp expected, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IOwnerContextLease? lease);
    }
    public interface IOwnerContextLease : IDisposable { OwnerContextStamp Stamp { get; } }
}

namespace Chummer.Android.Native
{
    using Chummer.Application.Owners;
    using Chummer.Contracts.Owners;
    public sealed class AndroidAccountOwnerContextAccessor : IOwnerContextLeaseAccessor
    {
        public OwnerContextStamp Stamp { get; set; } = new(OwnerScope.LocalSingleUser, "test-session", 1);
        public OwnerScope Current => Stamp.Owner;
        public OwnerContextStamp Capture() => Stamp;
        public bool TryAcquire(OwnerContextStamp expected, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IOwnerContextLease? lease)
        {
            lease = expected == Stamp ? new Lease(Stamp) : null;
            return lease is not null;
        }
        internal bool TryBorrowActiveLease(OwnerContextStamp expected, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IOwnerContextLease? lease)
        { lease = null; return false; }
        private sealed class Lease(OwnerContextStamp stamp) : IOwnerContextLease
        { public OwnerContextStamp Stamp => stamp; public void Dispose() { } }
    }
}
