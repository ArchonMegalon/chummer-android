using System.Diagnostics.CodeAnalysis;
using Chummer.Application.Owners;

namespace Chummer.Android.Native;

// Adds the Native screen/stamp admission to the canonical service's own lease.
// This scope is synchronous and thread-local; it never holds or lends a lease.
public sealed class Sr5NaturalRecoveryOwnerAdmission(IOwnerContextLeaseAccessor owners) : IOwnerContextLeaseAccessor
{
    [ThreadStatic] private static Admission? _admission;
    private sealed record Admission(OwnerContextStamp Owner, Func<bool> Current, Func<IOwnerContextLease, bool> Admit);

    internal static T Run<T>(OwnerContextStamp owner, Func<bool> current,
        Func<IOwnerContextLease, bool> admit, Func<T> action)
    {
        if (_admission is not null || !current()) throw new InvalidOperationException("The recovery selection changed.");
        _admission = new(owner, current, admit);
        try
        {
            var result = action();
            if (!current()) throw new InvalidOperationException("The recovery selection changed.");
            return result;
        }
        finally { _admission = null; }
    }

    public Chummer.Contracts.Owners.OwnerScope Current => owners.Current;
    public OwnerContextStamp Capture() => owners.Capture();
    public bool TryAcquire(OwnerContextStamp expected, [NotNullWhen(true)] out IOwnerContextLease? lease)
    {
        lease = null;
        var admission = _admission;
        if (admission is not null && (expected != admission.Owner || !admission.Current())) return false;
        if (!owners.TryAcquire(expected, out var acquired)) return false;
        try
        {
            if (acquired.Stamp != expected || owners.Capture() != expected
                || admission is not null && (!admission.Current() || !admission.Admit(acquired)))
            { acquired.Dispose(); return false; }
            lease = acquired;
            return true;
        }
        catch { acquired.Dispose(); throw; }
    }
}
