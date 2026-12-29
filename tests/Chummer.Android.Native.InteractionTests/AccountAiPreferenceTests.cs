using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Owners;
using Chummer.Contracts.Owners;
using Chummer.Run.Contracts.Community;

internal static class AccountAiPreferenceTests
{
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }

    internal static async Task RunAsync()
    {
        var owner = new OwnerContextStamp(new OwnerScope("test-account"), "test-authority", 1);
        var current = owner;
        var transport = new PreferenceTransport();
        var session = new NativeAccountAiPreferenceSession(transport, owner, () => current == owner);
        Check(session.Preference is null && transport.Writes == 0, "Unread preference was treated as enabled.");
        await session.SetAsync(true);
        Check(transport.Writes == 0, "Unread preference was enabled automatically.");
        transport.Stored = new(true, 0, Guid.Empty);
        await session.ReadAsync();
        Check(session.Preference == transport.Stored && transport.Writes == 0, "Authoritative absence was changed on read.");
        await session.SetAsync(false);
        Check(transport.Writes == 1 && transport.LastUpdate is { Enabled: false, ExpectedRevision: 0, ExpectedRevisionId: var id }
            && id == Guid.Empty && session.Preference is { Enabled: false, Revision: 1 }, "Explicit CAS lost either revision field.");
        var observed = session.Preference!;
        transport.NextWrite = "conflict";
        var conflict = await session.SetAsync(true);
        Check(conflict.Status == "conflict" && transport.Writes == 2 && transport.LastUpdate!.ExpectedRevision == observed.Revision
            && transport.LastUpdate.ExpectedRevisionId == observed.RevisionId && session.Preference == transport.Stored,
            "Conflict merged/replayed a stale toggle or failed to reload both revisions.");
        transport.NextWrite = "outcome-unknown";
        var unknown = await session.SetAsync(true);
        Check(unknown.Status == "outcome-unknown" && transport.Writes == 3 && session.Preference is { Enabled: true },
            "Lost update response was replayed instead of observed.");
        transport.NextWrite = "unauthorized";
        await session.SetAsync(false);
        Check(session.Preference is null && transport.Writes == 4, "Permission rejection left cached eligibility.");
        using var leave = new CancellationTokenSource();
        transport.BeforeRead = leave.Cancel;
        var canceled = await session.ReadAsync(leave.Token);
        Check(canceled.Status == "stale" && session.Preference is null && transport.Writes == 4,
            "An affirmative response after leaving the dashboard re-enabled suggestions.");
        transport.BeforeRead = () => { current = owner with { TransitionRevision = 3 }; };
        var stale = await session.ReadAsync();
        Check(stale.Status == "stale" && session.Preference is null, "Away/back owner transition retained preference eligibility.");
        await session.SetAsync(true);
        Check(transport.Writes == 4, "Old owner wrote a preference after transition.");
        Console.WriteLine("PASS account preference explicit CAS, both revisions, conflict/uncertain reload, permission rejection and owner-epoch invalidation.");
    }

    private sealed class PreferenceTransport : IAndroidAccountAiPreferenceTransport
    {
        internal AccountAiPreferenceDto Stored = new(false, 1, Guid.NewGuid());
        internal UpdateAccountAiPreferenceRequest? LastUpdate;
        internal int Writes;
        internal string NextWrite = "ready";
        internal Action? BeforeRead;
        public Task<AndroidAccountAiPreferenceResult> ReadAiPreferenceAsync(OwnerContextStamp owner,
            Func<bool> current, CancellationToken cancellationToken = default)
        {
            BeforeRead?.Invoke();
            return Task.FromResult(new AndroidAccountAiPreferenceResult("ready", Stored));
        }
        public Task<AndroidAccountAiPreferenceResult> UpdateAiPreferenceAsync(OwnerContextStamp owner,
            UpdateAccountAiPreferenceRequest update, Func<bool> current, CancellationToken cancellationToken = default)
        {
            Writes++; LastUpdate = update;
            Check(current(), "Transport received stale owner.");
            if (NextWrite == "conflict") Stored = Stored with { Revision = Stored.Revision + 1, RevisionId = Guid.NewGuid() };
            else if (NextWrite != "unauthorized") Stored = new(update.Enabled, update.ExpectedRevision + 1, Guid.NewGuid());
            return Task.FromResult(new AndroidAccountAiPreferenceResult(NextWrite, NextWrite == "ready" ? Stored : null));
        }
    }
}
