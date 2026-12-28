using System.Diagnostics.CodeAnalysis;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;

internal static partial class Checks
{
    // These are Android caller/lease lifetime checks, not verification of Core's
    // retained rule environment, equipment projection or real owner authority.
    private static async Task RetainedWeaponReads()
    {
        var context = Context("current-runner");
        var section = Weapons(Weapon(Sword, "Retained sword"));
        var capability = new RetainedWeapons { Read = () => new(true, section, null, WorkspaceOperationOutcome.Success) };
        var owners = new QuickActionOwners();
        var (coordinator, client) = Coordinator(Frame(context), capability, owners);
        int ordinaryReads = 0;
        client.OnRead = () => { ordinaryReads++; throw new Exception("Retained reads must not use the ordinary weapons lookup."); };
        using var cancellation = new CancellationTokenSource();
        var read = await coordinator.ReadQuickActionWeaponsAsync(context, () => true, cancellation.Token);
        Check(ReferenceEquals(read, section) && capability.Calls == 1 && owners.Acquires == 1,
            "the retained capability returns its exact equipment projection");
        Check(ReferenceEquals(capability.Owners, owners) && capability.Owner == context.Owner
            && owners.Expected == context.Owner && capability.Workspace.Value == context.CharacterId
            && capability.Token == cancellation.Token,
            "retained reads carry the existing accessor, full owner stamp, current workspace and cancellation");
        Check(ReferenceEquals(capability.Lease, owners.LastLease) && owners.LastLease is { Disposals: 1 }
            && ordinaryReads == 0, "successful retained reads release their live lease without a default lookup");

        foreach (var unavailable in new IOwnerContextAccessor?[] { null, new ValueOnlyQuickActionOwner() })
        {
            var (withoutLease, withoutLeaseClient) = Coordinator(Frame(context), capability, unavailable);
            withoutLeaseClient.OnRead = () => throw new Exception("A missing owner lease must not fall back.");
            Check(await withoutLease.ReadQuickActionWeaponsAsync(context, () => true, CancellationToken.None) is null
                && capability.Calls == 1, "a retained read without the issuing lease capability fails closed");
        }

        owners.Reject = true;
        Check(await coordinator.ReadQuickActionWeaponsAsync(context, () => true, CancellationToken.None) is null
            && capability.Calls == 1 && owners.Acquires == 2 && owners.LastLease is { Disposals: 1 },
            "owner lease rejection never calls the retained capability or the ordinary lookup");
        owners.Reject = false;
        owners.IssuedStamp = context.Owner with { TransitionRevision = context.Owner.TransitionRevision + 1 };
        Check(await coordinator.ReadQuickActionWeaponsAsync(context, () => true, CancellationToken.None) is null
            && capability.Calls == 1 && owners.LastLease is { Disposals: 1 },
            "a foreign transition stamp is rejected and its lease is disposed");
        owners.IssuedStamp = null;

        foreach (var rejected in new CommandResult<CharacterWeaponsSection>[]
        {
            new(false, section, "Synthetic rejection", WorkspaceOperationOutcome.Success),
            new(true, section, null, WorkspaceOperationOutcome.Unavailable),
            new(true, null, null, WorkspaceOperationOutcome.Success)
        })
        {
            capability.Read = () => rejected;
            Check(await coordinator.ReadQuickActionWeaponsAsync(context, () => true, CancellationToken.None) is null
                && owners.LastLease is { Disposals: 1 },
                "unavailable retained equipment fails closed and disposes its lease");
        }

        capability.Read = () => throw new IOException("Synthetic retained projection failure");
        bool failed = false;
        try { await coordinator.ReadQuickActionWeaponsAsync(context, () => true, CancellationToken.None); }
        catch (IOException) { failed = true; }
        Check(failed && owners.LastLease is { Disposals: 1 } && ordinaryReads == 0,
            "a retained projection exception releases the lease and reaches ordinary caller error handling");

        capability.Read = () =>
        {
            coordinator.Context = context with { CharacterId = "another-runner" };
            return new(true, section, null, WorkspaceOperationOutcome.Success);
        };
        Check(await coordinator.ReadQuickActionWeaponsAsync(context, () => true, CancellationToken.None) is null
            && capability.Workspace.Value == context.CharacterId && owners.LastLease is { Disposals: 1 },
            "switching workspaces during a retained read discards the old result and releases its lease");
        int calls = capability.Calls, acquires = owners.Acquires;
        Check(await coordinator.ReadQuickActionWeaponsAsync(context, () => true, CancellationToken.None) is null
            && capability.Calls == calls && owners.Acquires == acquires,
            "an already stale workspace cannot acquire an owner lease or call the retained capability");

        coordinator.Context = context;
        capability.Read = () =>
        {
            coordinator.RevisionRead++;
            return new(true, section, null, WorkspaceOperationOutcome.Success);
        };
        Check(await coordinator.ReadQuickActionWeaponsAsync(context, () => true, CancellationToken.None) is null
            && owners.LastLease is { Disposals: 1 } && ordinaryReads == 0,
            "a saved revision change discards retained equipment without a default lookup");
    }

    private sealed class RetainedWeapons : IWorkspaceCurrentWeaponsCapability
    {
        internal required Func<CommandResult<CharacterWeaponsSection>> Read;
        internal int Calls;
        internal IOwnerContextAccessor? Owners;
        internal OwnerContextStamp Owner;
        internal IOwnerContextLease? Lease;
        internal CharacterWorkspaceId Workspace;
        internal CancellationToken Token;
        public CommandResult<CharacterWeaponsSection> GetCurrentDisplayWeapons(IOwnerContextAccessor owners,
            OwnerContextStamp owner, IOwnerContextLease lease, CharacterWorkspaceId id,
            CancellationToken cancellationToken = default)
        {
            Calls++; Owners = owners; Owner = owner; Lease = lease; Workspace = id; Token = cancellationToken;
            if (lease.Stamp != owner) throw new Exception("The retained capability requires a live matching lease.");
            return Read();
        }
    }

    private sealed class ValueOnlyQuickActionOwner : IOwnerContextAccessor
    {
        public OwnerScope Current => throw new Exception("Quick actions must not look up a default owner.");
    }

    private sealed class QuickActionOwners : IOwnerContextLeaseAccessor
    {
        internal bool Reject;
        internal int Acquires;
        internal OwnerContextStamp Expected;
        internal OwnerContextStamp? IssuedStamp;
        internal QuickActionLease? LastLease;
        public OwnerScope Current => throw new Exception("Quick actions must retain their original owner.");
        public OwnerContextStamp Capture() => throw new Exception("Quick actions already have the full owner stamp.");
        public bool TryAcquire(OwnerContextStamp expected, [NotNullWhen(true)] out IOwnerContextLease? lease)
        {
            Acquires++; Expected = expected;
            if (Reject) { lease = null; return false; }
            lease = LastLease = new(IssuedStamp ?? expected);
            return true;
        }
    }

    private sealed class QuickActionLease(OwnerContextStamp stamp) : IOwnerContextLease
    {
        private readonly int _thread = Environment.CurrentManagedThreadId;
        internal int Disposals;
        public OwnerContextStamp Stamp => Disposals == 0 && Environment.CurrentManagedThreadId == _thread
            ? stamp : throw new InvalidOperationException("A lease must be live on its acquiring thread.");
        public void Dispose()
        {
            if (Environment.CurrentManagedThreadId != _thread) throw new Exception("Lease disposal changed threads.");
            Disposals++;
        }
    }
}
