using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Workspaces;
using Chummer.Android.Platform;

namespace Chummer.Android.Native;

internal sealed record Sr5DrugDosePending(string Owner, bool Local, Guid CustodyId,
    WorkspaceWizardCommand Command, bool Resolved = false)
{
    internal Sr5CareerMutationOwner MutationOwner() => new(1, "play-drug-dose",
        Command.Request.WorkspaceId.Value, CustodyId, Command.Request.OperationId, 2,
        Command.Request.ExpectedContentRevision, WorkspaceWizardTransaction.RequestDigest(Command.Request));
    internal bool Matches(OwnerContextStamp owner, CharacterWorkspaceId workspace) =>
        owner.IsValid && Owner == owner.Owner.NormalizedValue && Local == owner.Owner.IsLocalSingleUser
        && Command.Request.WorkspaceId == workspace;
}

// One bounded private intent, published before dispatch. Shared Career custody
// prevents a second lane from treating an uncertain save as an unused revision.
public sealed class Sr5DrugDoseJournal
{
    private static readonly object Gate = new();
    private readonly string _directory;
    private readonly Sr5CareerMutationOwnerStore _owners;
    private static readonly JsonSerializerOptions Json = new()
    { MaxDepth = 24, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    private sealed record Envelope(int Version, Sr5DrugDosePending Pending, string Digest);
    public Sr5DrugDoseJournal(string directory) : this(directory, Sr5CareerMutationOwnerStore.CreateDefault()) { }
    internal Sr5DrugDoseJournal(string directory, Sr5CareerMutationOwnerStore owners)
    { _directory = directory; _owners = owners; }
    private string PathName => Path.Combine(_directory, "pending.json");
    private static string Digest(Sr5DrugDosePending value) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value, Json)));
    private Sr5DrugDosePending? ReadFile()
    {
        if (!File.Exists(PathName)) return null;
        using var stream = new FileStream(PathName, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is <= 0 or > 256 * 1024) throw new InvalidDataException("Invalid dose change journal.");
        var envelope = JsonSerializer.Deserialize<Envelope>(stream, Json);
        if (envelope is not { Version: 1 } || envelope.Digest != Digest(envelope.Pending)
            || envelope.Pending.CustodyId == Guid.Empty || string.IsNullOrWhiteSpace(envelope.Pending.Owner)
            || !Sr5DrugDoseReviewContract.IsMutation(envelope.Pending.Command.Request.Action)
            || !WorkspaceWizardTransaction.Valid(envelope.Pending.Command.Request)
            || envelope.Pending.Command.BindingDigest.Length != 64)
            throw new InvalidDataException("Invalid dose change journal.");
        return envelope.Pending;
    }
    private void Write(Sr5DrugDosePending value)
    {
        Directory.CreateDirectory(_directory);
        AndroidPrivateFileDurability.SyncDirectory(Path.GetDirectoryName(Path.GetFullPath(_directory))!);
        string temporary = Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Envelope(1, value, Digest(value)), Json);
            if (bytes.Length > 256 * 1024) throw new InvalidDataException("Dose change intent is too large.");
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { stream.Write(bytes); stream.Flush(true); }
            File.Move(temporary, PathName, true);
            AndroidPrivateFileDurability.SyncDirectory(_directory);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    internal static bool SameIntent(Sr5DrugDosePending left, Sr5DrugDosePending right) =>
        Digest(left) == Digest(right);

    private bool Exact(Sr5DrugDosePending pending) => ReadFile() is { } saved && SameIntent(saved, pending);

    internal Sr5DrugDosePending? Inspect(OwnerContextStamp owner, CharacterWorkspaceId workspace)
    {
        Sr5DrugDosePending? pending;
        lock (Gate) pending = ReadFile();
        if (pending is not null)
        {
            if (!pending.Matches(owner, workspace)) throw new InvalidOperationException("Resolve the dose change in its original runner and account.");
            if (pending.Resolved)
            {
                if (!_owners.TryReconcileResolved(pending.MutationOwner(), () => { lock (Gate) return Exact(pending); }, out var reconcileError))
                    throw new InvalidOperationException(reconcileError);
                lock (Gate)
                {
                    if (!Exact(pending)) throw new InvalidOperationException("The original dose change is no longer current.");
                    File.Delete(PathName); AndroidPrivateFileDurability.SyncDirectory(_directory);
                }
                pending = null;
            }
            else if (!_owners.TryBegin(pending.MutationOwner(), () =>
                { lock (Gate) return new(Exact(pending), false, "The original dose change is no longer current."); }, out var reserveError))
                throw new InvalidOperationException(reserveError);
        }
        if (!_owners.TryInspectCurrent(active => (active is null || pending is not null && active == pending.MutationOwner(),
                "Another Career change needs recovery first."), out var blocker)) throw new InvalidOperationException(blocker);
        return pending;
    }

    internal Sr5DrugDosePending Begin(OwnerContextStamp owner, WorkspaceWizardCommand command, Func<bool> current)
    {
        var pending = new Sr5DrugDosePending(owner.Owner.NormalizedValue, owner.Owner.IsLocalSingleUser, Guid.NewGuid(), command);
        if (!_owners.TryPublishAndBegin(pending.MutationOwner(), () =>
        {
            lock (Gate)
            {
                if (!current() || ReadFile() is not null) return (false, "Reopen and review the current dose change.");
                Write(pending);
                return (true, "");
            }
        }, out var error)) throw new InvalidOperationException(error);
        return pending;
    }
    internal async Task<WorkspaceWizardResult> ExecuteAsync(Sr5DrugDosePending pending,
        Func<WorkspaceWizardResult> action, CancellationToken token)
    {
        using var execution = await _owners.AcquireExecutionLeaseAsync(pending.MutationOwner(), token);
        lock (Gate) if (!Exact(pending) || pending.Resolved) throw new InvalidOperationException("The original dose change is no longer current.");
        return action();
    }
    internal void Complete(Sr5DrugDosePending pending)
    {
        if (!_owners.TryComplete(pending.MutationOwner(), () =>
        {
            lock (Gate)
            {
                if (!Exact(pending)) return (false, "The original dose change is no longer current.");
                Write(pending with { Resolved = true }); return (true, "");
            }
        }, out var error)) throw new InvalidOperationException(error);
    }
}
