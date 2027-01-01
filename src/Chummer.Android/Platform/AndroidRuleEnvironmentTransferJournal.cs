using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Chummer.Application.Owners;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Platform;

/// <summary>Private recoverable originals and compact original-operation identities; never diagnostics.</summary>
public sealed partial class AndroidRuleEnvironmentTransferJournal
{
    private readonly string _root;
    private const long MaximumActiveBytesPerOwner = 1024L * 1024 * 1024;
    internal AndroidRuleEnvironmentTransferJournal(string statePath)
    {
        if (!Path.IsPathFullyQualified(statePath)) throw new ArgumentException("Private state requires an absolute directory.");
        _root = Path.Combine(statePath, "rule-environment-transfers-v1");
    }
    private static string Key(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private string UploadPath(WorkspaceRuleEnvironmentTransfer transfer) => Path.Combine(_root, "upload-" + Key(transfer.Binding.OwnerId) + "-" + Key(transfer.Identity));
    private void PrepareRoot()
    {
        string parent = Path.GetDirectoryName(_root)!;
        if ((File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0) throw Invalid();
        Directory.CreateDirectory(_root);
        if ((File.GetAttributes(_root) & FileAttributes.ReparsePoint) != 0) throw Invalid();
        AndroidPrivateFileDurability.SyncDirectory(parent);
    }

    // Discovery cannot prepare or repair private storage. Only confirmed absence
    // is empty; access failures, links and non-directories remain unavailable.
    private bool HasRestoreRoot()
    {
        return IsExistingRestoreDirectory(Path.GetDirectoryName(_root)!)
            && IsExistingRestoreDirectory(_root);
    }

    private static bool IsExistingRestoreDirectory(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.Directory) == 0
                || (attributes & FileAttributes.ReparsePoint) != 0) throw Invalid();
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    // One cross-instance/process lease covers upload/download/cleanup, including awaits.
    // A competing operation fails without dispatch; there is no owner-changing shared buffer.
    internal IDisposable Enter()
    {
        PrepareRoot();
        return new FileStream(Path.Combine(_root, "writer.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }
    internal sealed record UploadIdentity(WorkspaceRuleEnvironmentTransfer Transfer, Guid Operation);
    internal sealed record Published(long Revision, string Token, bool ResponseConfirmed = false);
    internal sealed record PointerExpectation(long Revision, string? Token);
    internal PendingUpload Capture(WorkspaceRuleEnvironmentTransfer transfer, byte[] bytes)
    {
        PrepareRoot();
        if (!transfer.MatchesBytes(bytes)) throw Invalid();
        string path = UploadPath(transfer);
        if (File.Exists(path + ".complete")) throw Invalid();
        if (!Directory.Exists(path))
        {
            var active = Uploads(transfer.Binding.OwnerId).ToArray();
            if (active.Length >= 232 || active.Sum(p => (long)p.Identity.Transfer.ByteLength) + transfer.ByteLength > MaximumActiveBytesPerOwner)
                throw new IOException("Recoverable private upload capacity is full; pending and referenced originals are retained.");
            Directory.CreateDirectory(path); AndroidPrivateFileDurability.SyncDirectory(_root);
            WriteNew(Path.Combine(path, "identity.json"), JsonSerializer.SerializeToUtf8Bytes(new UploadIdentity(transfer, Guid.NewGuid())));
        }
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw Invalid();
        var identity = Read<UploadIdentity>(Path.Combine(path, "identity.json"), 8192);
        if (identity.Transfer != transfer || identity.Operation == Guid.Empty) throw Invalid();
        string original = Path.Combine(path, "original.archive");
        if (!File.Exists(original)) WriteNew(original, bytes);
        else
        {
            if ((File.GetAttributes(original) & FileAttributes.ReparsePoint) != 0 || new FileInfo(original).Length != transfer.ByteLength) throw Invalid();
            using var stream = File.OpenRead(original);
            if ("sha256:" + Convert.ToHexStringLower(SHA256.HashData(stream)) != transfer.Binding.ClosureDigest) throw Invalid();
        }
        return new(path, identity);
    }
    internal IEnumerable<PendingUpload> Uploads(string owner)
    {
        PrepareRoot();
        foreach (var path in Directory.EnumerateDirectories(_root, "upload-" + Key(owner) + "-*"))
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw Invalid();
            var identity = Read<UploadIdentity>(Path.Combine(path, "identity.json"), 8192);
            if (identity.Transfer.Binding.OwnerId == owner) yield return new(path, identity);
        }
    }
    internal sealed class PendingUpload(string path, UploadIdentity identity)
    {
        internal UploadIdentity Identity => identity;
        internal int NextChunk
        {
            get
            {
                string progress = Path.Combine(path, "progress.json");
                int next = File.Exists(progress) ? Read<int>(progress, 128) : 0;
                if (next < 0 || next > identity.Transfer.ChunkCount) throw Invalid();
                return next;
            }
        }
        internal void ConfirmStep(int index)
        {
            if (index != NextChunk || index >= identity.Transfer.ChunkCount) throw Invalid();
            string progress = Path.Combine(path, "progress.json");
            string temporary = progress + "." + Guid.NewGuid().ToString("N") + ".pending";
            WriteNew(temporary, JsonSerializer.SerializeToUtf8Bytes(index + 1));
            File.Move(temporary, progress, overwrite: true);
            AndroidPrivateFileDurability.SyncDirectory(path);
        }

        internal bool WasDispatched(string step) => File.Exists(Path.Combine(path, Key(step) + ".sent"));
        internal void MarkDispatch(string step) => WriteNew(Path.Combine(path, Key(step) + ".sent"), identity.Operation.ToByteArray());
        private string PreparationStep(int index, bool seal)
        {
            if (index < 0 || index >= identity.Transfer.ChunkCount) throw Invalid();
            return (seal ? "seal-" : "chunk-") + index;
        }
        // A 429 from the authenticated Hub rule-mutation route is a completed
        // admission refusal. Bind it to this exact upload and dispatch attempt;
        // an old refusal must never settle a later send with a lost response.
        private sealed record RateLimitRejection(UploadIdentity Upload, int Index, bool Seal,
            Guid Attempt, DateTimeOffset NotBeforeUtc);
        private Guid ReadAttempt(string step)
        {
            string sent = Path.Combine(path, Key(step) + ".sent");
            if ((File.GetAttributes(sent) & FileAttributes.ReparsePoint) != 0 || new FileInfo(sent).Length != 16)
                throw Invalid();
            var attempt = new Guid(File.ReadAllBytes(sent));
            return attempt == Guid.Empty ? throw Invalid() : attempt;
        }
        internal DateTimeOffset? RejectedUntil(int index, bool seal)
        {
            string step = PreparationStep(index, seal);
            string receipt = Path.Combine(path, Key(step) + ".rate-limit.json");
            if (!File.Exists(receipt)) return null; // Legacy dispatches remain uncertain.
            var rejection = Read<RateLimitRejection>(receipt, 16384);
            if (rejection.Upload != identity || rejection.Index != index || rejection.Seal != seal ||
                rejection.Attempt == Guid.Empty || rejection.NotBeforeUtc == default)
                throw Invalid();
            return ReadAttempt(step) == rejection.Attempt ? rejection.NotBeforeUtc : null;
        }
        internal bool RequiresInspection(int index, bool seal) =>
            WasDispatched(PreparationStep(index, seal)) && RejectedUntil(index, seal) is null;
        internal void RecordRateLimitRejection(int index, bool seal, TimeSpan delay)
        {
            string step = PreparationStep(index, seal);
            if (!WasDispatched(step) || delay <= TimeSpan.Zero) throw Invalid();
            var rejection = new RateLimitRejection(identity, index, seal, ReadAttempt(step), DateTimeOffset.UtcNow + delay);
            ReplaceDurably(Path.Combine(path, Key(step) + ".rate-limit.json"), JsonSerializer.SerializeToUtf8Bytes(rejection));
        }
        private void ReplaceDurably(string target, byte[] bytes)
        {
            string temporary = target + "." + Guid.NewGuid().ToString("N") + ".pending";
            WriteNew(temporary, bytes);
            File.Move(temporary, target, overwrite: true);
            AndroidPrivateFileDurability.SyncDirectory(path);
        }
        internal bool IsKnownUnsent(int index, bool seal)
        {
            string step = PreparationStep(index, seal);
            // Only a refusal for the current attempt can settle a dispatch fence.
            if (RequiresInspection(index, seal)) return false;
            string prepared = Path.Combine(path, Key(step) + ".prepared");
            if (!File.Exists(prepared)) return false;
            if ((File.GetAttributes(prepared) & FileAttributes.ReparsePoint) != 0
                || new FileInfo(prepared).Length != 16
                || !File.ReadAllBytes(prepared).AsSpan().SequenceEqual(identity.Operation.ToByteArray())) throw Invalid();
            return true;
        }
        internal void PrepareMutation(int index, bool seal)
        {
            string step = PreparationStep(index, seal);
            if (RequiresInspection(index, seal)) throw Invalid();
            if (!IsKnownUnsent(index, seal))
                WriteNew(Path.Combine(path, Key(step) + ".prepared"), identity.Operation.ToByteArray());
        }
        internal void MarkPreparedDispatch(int index, bool seal)
        {
            if (!IsKnownUnsent(index, seal)) throw Invalid();
            if (RejectedUntil(index, seal) > DateTimeOffset.UtcNow) throw Invalid();
            // Called only after signing and its current-owner/cancellation checks.
            // Flush/rename/directory-sync completes before HTTP can start. A crash
            // before this fence is unsent; after it, only positive readback or an
            // observed admission refusal for this attempt settles the step.
            string step = PreparationStep(index, seal);
            if (WasDispatched(step))
                ReplaceDurably(Path.Combine(path, Key(step) + ".sent"), Guid.NewGuid().ToByteArray());
            else MarkDispatch(step);
        }
        internal byte[] ReadOriginal()
        {
            string original = Path.Combine(path, "original.archive");
            if ((File.GetAttributes(original) & FileAttributes.ReparsePoint) != 0
                || new FileInfo(original).Length != identity.Transfer.ByteLength) throw Invalid();
            byte[] bytes = File.ReadAllBytes(original);
            if (identity.Transfer.MatchesBytes(bytes)) return bytes;
            CryptographicOperations.ZeroMemory(bytes); throw Invalid();
        }
        internal PointerExpectation? PointerCas => File.Exists(Path.Combine(path, "pointer-cas.json"))
            ? Read<PointerExpectation>(Path.Combine(path, "pointer-cas.json"), 1024) : null;
        internal void MarkPointerDispatch(long revision, string? token)
        {
            var expected = new PointerExpectation(revision, token);
            var previous = PointerCas;
            if (previous is not null && previous != expected) throw Invalid();
            if (previous is null) WriteNew(Path.Combine(path, "pointer-cas.json"), JsonSerializer.SerializeToUtf8Bytes(expected));
            MarkDispatch("pointer");
        }
        internal bool HasExactPointerDispatch()
        {
            string marker = Path.Combine(path, Key("pointer") + ".sent");
            if (!File.Exists(marker)) return false;
            if ((File.GetAttributes(marker) & FileAttributes.ReparsePoint) != 0 || new FileInfo(marker).Length != 16) throw Invalid();
            return File.ReadAllBytes(marker).AsSpan().SequenceEqual(identity.Operation.ToByteArray());
        }
        internal void RecordRejectedPointer()
        {
            string sent = Path.Combine(path, Key("pointer") + ".sent");
            File.Move(sent, sent + "." + Guid.NewGuid().ToString("N") + ".rejected");
            string expectation = Path.Combine(path, "pointer-cas.json");
            if (File.Exists(expectation)) File.Move(expectation, expectation + "." + Guid.NewGuid().ToString("N") + ".rejected");
            AndroidPrivateFileDurability.SyncDirectory(path);
            // Only a known CAS rejection permits a freshly reviewed pointer request.
            // Unknown outcomes retain the original dispatch marker indefinitely.
        }
        internal Published? Publication => File.Exists(Path.Combine(path, "published.json")) ? Read<Published>(Path.Combine(path, "published.json"), 1024) : null;
        internal void ConfirmPublication(long revision, string token, bool responseConfirmed = false)
        {
            var previous = Publication;
            if (previous is not null)
            {
                if (previous.Revision != revision || previous.Token != token) throw Invalid();
                if (!responseConfirmed || previous.ResponseConfirmed) return;
                string temporary = Path.Combine(path, "publication-" + Guid.NewGuid().ToString("N") + ".pending");
                WriteNew(temporary, JsonSerializer.SerializeToUtf8Bytes(new Published(revision, token, true)));
                File.Move(temporary, Path.Combine(path, "published.json"), overwrite: true);
                AndroidPrivateFileDurability.SyncDirectory(path);
                return;
            }
            WriteNew(Path.Combine(path, "published.json"), JsonSerializer.SerializeToUtf8Bytes(new Published(revision, token, responseConfirmed)));
        }
        internal void CompleteRetirement()
        {
            // Called only after remote retirement readback and local reference/pending checks.
            // Commit the compact no-replay receipt BEFORE removing recoverable original bytes.
            string receipt = path + ".complete";
            if (!File.Exists(receipt)) WriteNew(receipt, JsonSerializer.SerializeToUtf8Bytes(new { identity.Operation, TransferIdentity = identity.Transfer.Identity }));
            Directory.Delete(path, recursive: true);
            AndroidPrivateFileDurability.SyncDirectory(Path.GetDirectoryName(path)!);
        }
    }
    internal sealed record Selection(WorkspaceRuleEnvironmentTransfer Transfer, Guid ReferenceId, long Revision, string Token);
    private string SelectionPath(WorkspaceRuleEnvironmentTransfer transfer) => Path.Combine(_root, "selection-" + Key(transfer.Binding.OwnerId) + "-" + Key(transfer.Identity) + ".json");
    internal Selection Select(AndroidWorkspaceContinuationItem item)
    {
        PrepareRoot(); var transfer = item.RuleEnvironment ?? throw Invalid(); string path = SelectionPath(transfer);
        if (File.Exists(path))
        {
            var existing = Read<Selection>(path, 8192);
            if (existing.Transfer != transfer || existing.Revision != item.RemoteRevision || existing.Token != item.ServerToken) throw Invalid();
            return existing;
        }
        var selected = new Selection(transfer, Guid.NewGuid(), item.RemoteRevision ?? throw Invalid(), item.ServerToken ?? throw Invalid());
        WriteNew(path, JsonSerializer.SerializeToUtf8Bytes(selected)); return selected;
    }
    internal void MarkReferenceDispatch(Selection selection)
        => WriteNew(SelectionPath(selection.Transfer) + ".sent", selection.ReferenceId.ToByteArray());
    internal void RequestRelease(WorkspaceRuleEnvironmentTransfer transfer)
    {
        using var writer = Enter(); string path = SelectionPath(transfer);
        if (File.Exists(path) && !File.Exists(path + ".release")) WriteNew(path + ".release", "release-requested"u8);
    }
    internal IEnumerable<Selection> ReleasableSelections(string owner)
    {
        PrepareRoot();
        foreach (var path in Directory.EnumerateFiles(_root, "selection-" + Key(owner) + "-*.json"))
        {
            var selection = Read<Selection>(path, 8192);
            if (selection.Transfer.Binding.OwnerId == owner && File.Exists(path + ".release") && !HasPendingRestore(selection.Transfer)) yield return selection;
        }
    }
    internal void CompleteRelease(Selection selection)
    {
        string path = SelectionPath(selection.Transfer);
        if (Read<Selection>(path, 8192) != selection || HasPendingRestore(selection.Transfer)) throw Invalid();
        File.Move(path, path + "." + selection.ReferenceId.ToString("N") + ".complete");
        // Original reference identity remains; future selections receive a new identity.
        if (File.Exists(path + ".sent")) File.Move(path + ".sent", path + "." + selection.ReferenceId.ToString("N") + ".sent.complete");
        if (File.Exists(path + ".release")) File.Delete(path + ".release");
        AndroidPrivateFileDurability.SyncDirectory(_root);
    }
    internal bool IsReferenced(WorkspaceRuleEnvironmentTransfer transfer)
        => File.Exists(SelectionPath(transfer)) || HasPendingRestore(transfer)
            || File.Exists(Path.Combine(_root, "roaming-" + Key(transfer.Binding.OwnerId) + "-"
                + Key(transfer.Binding.WorkspaceId.Value) + ".write.json"));
    private bool HasPendingRestore(WorkspaceRuleEnvironmentTransfer transfer)
        => File.Exists(RestorePath(transfer.Binding.OwnerId, transfer.Binding.WorkspaceId));
    internal sealed record PendingRestore(string Owner, string Workspace, string ClosureDigest, Guid OperationId, string AdmissionDigest)
    {
        // The downloaded row and Core's proposed local revision can differ. Keep
        // both before Confirm; neither this identity nor the old epoch is a grant.
        public PortableImportSelection? PortableImport { get; init; }
        public RoamingBase? Roaming { get; init; }
        public string? Decision { get; init; }
        public string? OriginalOwnerAuthorityInstanceId { get; init; }
        public long? OriginalOwnerTransitionRevision { get; init; }
    }
    // Optional V1 extension. Older journals remain readable, but cannot invent
    // the reviewed source/revision from a runner name or today's workspace.
    internal sealed record PortableImportSelection(string Schema, string Ruleset, string Name,
        WorkspaceRuleEnvironmentTransfer Transfer)
    {
        internal const string SchemaV1 = "chummer.sr5-portable-import-selection/v1";
        internal bool Matches(PendingRestore pending) => Schema == SchemaV1 && Ruleset == "sr5"
            && pending.Owner is { Length: > 0 and <= 256 } && pending.Workspace is { Length: > 0 and <= 128 }
            && Name is { Length: <= 512 } && Transfer?.Binding is { } binding
            && Transfer.IsValid(pending.Owner, pending.Workspace, binding.ContinuationDigest)
            && binding.ClosureDigest == pending.ClosureDigest
            && pending.Decision is null && pending.Roaming is null
            && !string.IsNullOrWhiteSpace(pending.OriginalOwnerAuthorityInstanceId)
            && pending.OriginalOwnerTransitionRevision is >= 0;
    }

    internal IReadOnlyList<PendingRestore> ReadPortableImportSelections(OwnerContextStamp owner)
    {
        var pending = ReadRestores(owner);
        var selected = pending.Where(p => p.Decision is null && p.Roaming is null).ToList();
        if (!HasRestoreRoot()) return selected;
        foreach (string path in Directory.EnumerateFileSystemEntries(_root).Take(4097))
        {
            if (!Path.GetFileName(path).StartsWith("restore-", StringComparison.Ordinal)
                || !path.EndsWith(".complete", StringComparison.Ordinal)) continue;
            var original = Read<PendingRestore>(path, 32768);
            if (original.Owner != owner.Owner.NormalizedValue || original.PortableImport is null) continue;
            if (path != RestorePath(original.Owner, new(original.Workspace)) + "." + original.OperationId.ToString("N") + ".complete")
                throw Invalid();
            selected.Add(original);
        }
        if (selected.Count > 256) throw Invalid();
        foreach (var original in selected)
            if (original.PortableImport is { } proof && !proof.Matches(original)) throw Invalid();
        return selected;
    }

    internal bool HasExactPortableImport(OwnerContextStamp owner, PendingRestore original)
    {
        if (!owner.IsValid || original.Owner != owner.Owner.NormalizedValue
            || original.OperationId == Guid.Empty || original.PortableImport?.Matches(original) != true
            || !HasRestoreRoot()) return false;
        string pending = RestorePath(original.Owner, new(original.Workspace));
        string completed = pending + "." + original.OperationId.ToString("N") + ".complete";
        string acknowledged = pending + "." + original.OperationId.ToString("N") + ".acknowledged";
        bool hasPending = RestoreEntryExists(pending), hasCompleted = RestoreEntryExists(completed),
            hasAcknowledged = RestoreEntryExists(acknowledged);
        // An in-memory uncertain acknowledgement may reconcile its own rename.
        // Acknowledged entries are never offered by discovery after a restart.
        return (hasPending ? 1 : 0) + (hasCompleted ? 1 : 0) + (hasAcknowledged ? 1 : 0) == 1
            && Read<PendingRestore>(hasPending ? pending : hasCompleted ? completed : acknowledged, 32768) == original;
    }

    // Display eligibility is never dispatch authority. Both this exact pending
    // identity and the permanent dispatch fence are re-read under the writer
    // lock and a fresh owner lease immediately before the original continuation.
    internal bool CanResumeOriginalPortableImport(OwnerContextStamp owner, PendingRestore original)
        => HasExactPortableImport(owner, original)
            && ReadRestore(owner, new(original.Workspace)) == original
            && !RestoreEntryExists(OriginalPortableResumePath(original));

    internal bool TryBeginOriginalPortableImportResume(OwnerContextStamp owner, PendingRestore original)
    {
        if (!CanResumeOriginalPortableImport(owner, original)) return false;
        using var writer = Enter();
        if (!CanResumeOriginalPortableImport(owner, original)) return false;
        // WriteNew flushes the file and directory before dispatch. A partial,
        // corrupt or uncertain fence is never removed to allow another attempt.
        WriteNew(OriginalPortableResumePath(original), JsonSerializer.SerializeToUtf8Bytes(original));
        return true;
    }

    private string OriginalPortableResumePath(PendingRestore original)
        => RestorePath(original.Owner, new(original.Workspace)) + "." + original.OperationId.ToString("N") + ".resume-sent";

    private string RestorePath(string owner, CharacterWorkspaceId id) => Path.Combine(_root, "restore-" + Key(owner + "\0" + id.Value) + ".json");
    internal PendingRestore? ReadRestore(OwnerContextStamp owner, CharacterWorkspaceId id)
    {
        if (!owner.IsValid) throw Invalid();
        if (!HasRestoreRoot()) return null;
        string path = RestorePath(owner.Owner.NormalizedValue, id);
        if (!RestoreEntryExists(path)) return null;
        var pending = Read<PendingRestore>(path, 32768);
        if (pending.Owner != owner.Owner.NormalizedValue || pending.Workspace != id.Value || pending.OperationId == Guid.Empty || string.IsNullOrEmpty(pending.AdmissionDigest)) throw Invalid();
        if (pending.Decision is not null && (pending.Decision != "preserve-local-and-adopt-incoming/v1"
            || string.IsNullOrWhiteSpace(pending.OriginalOwnerAuthorityInstanceId)
            || pending.OriginalOwnerTransitionRevision is null or < 0)) throw Invalid();
        return pending;
    }
    internal IReadOnlyList<PendingRestore> ReadRestores(OwnerContextStamp owner)
    {
        if (!owner.IsValid) throw Invalid();
        if (!HasRestoreRoot()) return [];
        // Completed identities share this directory. Bound total enumeration
        // before filtering; never delete or silently omit originals on overflow.
        string[] entries = Directory.EnumerateFileSystemEntries(_root).Take(4097).ToArray();
        if (entries.Length > 4096) throw Invalid();
        string[] paths = entries.Where(path => Path.GetFileName(path).StartsWith("restore-", StringComparison.Ordinal)
            && Path.GetFileName(path).EndsWith(".json", StringComparison.Ordinal)).Take(257).ToArray();
        if (paths.Length > 256) throw Invalid();
        var pending = new List<PendingRestore>();
        foreach (string path in paths)
        {
            var identity = Read<PendingRestore>(path, 32768);
            if (identity.Owner != owner.Owner.NormalizedValue) continue;
            if (string.IsNullOrWhiteSpace(identity.Workspace)) throw Invalid();
            var id = new CharacterWorkspaceId(identity.Workspace);
            if (path != RestorePath(owner.Owner.NormalizedValue, id)) throw Invalid();
            pending.Add(ReadRestore(owner, id) ?? throw Invalid());
        }
        return pending;
    }
    internal PendingRestore RecordRestore(OwnerContextStamp owner, WorkspaceRuleEnvironmentTransfer transfer, Guid operation, string admission,
        string? decision = null, AndroidWorkspaceContinuationItem? remote = null, PortableImportSelection? portableImport = null)
    {
        using var writer = Enter();
        if (ReadRoamingWrite(owner, transfer.Binding.WorkspaceId) is not null) throw Invalid();
        if (Directory.EnumerateFiles(_root, "restore-*.json").Take(257).Count() >= 256) throw Invalid();
        var pending = new PendingRestore(owner.Owner.NormalizedValue, transfer.Binding.WorkspaceId.Value,
            transfer.Binding.ClosureDigest, operation, admission)
        {
            Decision = decision,
            PortableImport = portableImport,
            OriginalOwnerAuthorityInstanceId = owner.AuthorityInstanceId,
            OriginalOwnerTransitionRevision = owner.TransitionRevision,
            Roaming = remote is null ? null : RoamingBase.FromSelection(owner, remote, transfer)
        };
        WriteNew(RestorePath(pending.Owner, transfer.Binding.WorkspaceId), JsonSerializer.SerializeToUtf8Bytes(pending));
        return pending;
    }
    internal sealed class RestoreIdentityMismatchException() : IOException("The original restore identity could not be reconciled.");

    internal void CompleteRestore(OwnerContextStamp owner, CharacterWorkspaceId id, Guid operation, string? admission = null,
        PendingRestore? expected = null)
    {
        using var writer = Enter();
        var pending = ReadRestore(owner, id);
        if (pending is null || pending.OperationId != operation
            || admission is not null && pending.AdmissionDigest != admission
            || expected is not null && pending != expected) throw new RestoreIdentityMismatchException();
        RetireRestoreLocked(owner, id, operation);
    }

    private void RetireRestoreLocked(OwnerContextStamp owner, CharacterWorkspaceId id, Guid operation)
    {
        string path = RestorePath(owner.Owner.NormalizedValue, id);
        File.Move(path, path + "." + operation.ToString("N") + ".complete", overwrite: false);
        AndroidPrivateFileDurability.SyncDirectory(_root);
    }
    // Only ordinary original-import recovery supplies the complete remembered
    // identity. The caller must hold a fresh current owner lease; Enter() holds
    // the existing journal writer lease across both reconciliation and fsync.
    // The scalar overload above cannot prove an already-completed identity.
    internal void CompleteRestore(OwnerContextStamp owner, PendingRestore original, bool acknowledgeVerified = false)
    {
        if (!owner.IsValid || original is null || original.Owner != owner.Owner.NormalizedValue
            || string.IsNullOrWhiteSpace(original.Workspace) || original.OperationId == Guid.Empty
            || original.Decision is not null || original.Roaming is not null
            || string.IsNullOrWhiteSpace(original.OriginalOwnerAuthorityInstanceId)
            || original.OriginalOwnerTransitionRevision is null or < 0
            || original.AdmissionDigest is not { Length: 64 }
            || !original.AdmissionDigest.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f')
            || original.ClosureDigest is not { Length: 71 }
            || !original.ClosureDigest.StartsWith("sha256:", StringComparison.Ordinal)
            || !original.ClosureDigest[7..].All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
            throw new RestoreIdentityMismatchException();
        using var writer = Enter();
        string path = RestorePath(owner.Owner.NormalizedValue, new(original.Workspace));
        string completed = path + "." + original.OperationId.ToString("N") + ".complete";
        string acknowledged = path + "." + original.OperationId.ToString("N") + ".acknowledged";
        bool pendingExists = RestoreEntryExists(path);
        bool completedExists = RestoreEntryExists(completed);
        bool acknowledgedExists = RestoreEntryExists(acknowledged);
        // Match every original field and reject ambiguous/newer operations under
        // the same writer lease. Existing callers still retire to .complete.
        if ((pendingExists ? 1 : 0) + (completedExists ? 1 : 0) + (acknowledgedExists ? 1 : 0) != 1
            || acknowledgedExists && !acknowledgeVerified) throw new RestoreIdentityMismatchException();
        string source = pendingExists ? path : completedExists ? completed : acknowledged;
        if (Read<PendingRestore>(source, 32768) != original) throw new RestoreIdentityMismatchException();
        string destination = acknowledgeVerified ? acknowledged : completed;
        // Explicit acknowledgement alone removes the completed recovery row.
        // Reconcile an uncertain rename by matching the terminal identity and
        // syncing again. Preserve the receipt bytes and permanent resume fence.
        if (source != destination) File.Move(source, destination, overwrite: false);
        AndroidPrivateFileDurability.SyncDirectory(_root);
    }

    private static bool RestoreEntryExists(string path)
    {
        try
        {
            // File.Exists hides directories, access errors and dangling links.
            // Those states must not be interpreted as an absent pending original.
            var attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) throw Invalid();
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    // Per-workspace roaming custody uses this existing private journal, not a
    // second character store. The separate lease may span HTTP; transport still
    // takes Enter() for its archive steps. Never hold Enter() across that call.
    internal IDisposable EnterRoaming(OwnerContextStamp owner, CharacterWorkspaceId id)
    {
        PrepareRoot();
        string path = RoamingPath(owner, id, ".lock");
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw Invalid();
        return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    internal sealed record RoamingSnapshot(string Owner, string Workspace, string Digest,
        long ContentRevision, long SavedRevision, WorkspaceRuleEnvironmentTransfer? Environment)
    {
        internal static RoamingSnapshot From(WorkspaceContinuationExport value, WorkspaceRuleEnvironmentTransfer? environment)
            => new(value.Snapshot.OwnerId, value.Snapshot.Workspace.Id.Value, value.SnapshotDigest,
                value.Snapshot.Workspace.ContentRevision, value.Snapshot.Workspace.SavedRevision, environment);
        internal static RoamingSnapshot From(WorkspaceRuleEnvironmentTransfer value)
            => new(value.Binding.OwnerId, value.Binding.WorkspaceId.Value, value.Binding.ContinuationDigest,
                value.Binding.ContentRevision, value.Binding.SavedRevision, value);
        internal bool Valid(string owner, string workspace)
            => Owner == owner && Workspace == workspace && Digest is { Length: 64 }
                && Digest.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f')
                && ContentRevision > 0 && SavedRevision >= 0 && SavedRevision <= ContentRevision
                && (Environment is null || Environment.IsValid(owner, workspace, Digest)
                    && Environment.Binding.ContentRevision == ContentRevision && Environment.Binding.SavedRevision == SavedRevision);
    }
    internal sealed record RoamingBase(RoamingSnapshot Remote, long Revision, string Token, RoamingSnapshot Local,
        string OriginalOwnerAuthorityInstanceId, long OriginalOwnerTransitionRevision)
    {
        public string? LocalIncarnationId { get; init; }
        public string? LocalSlotGeneration { get; init; }
        public Guid? PublicationOperationId { get; init; }
        public WorkspaceContinuationRestoreReceipt? AdoptionReceipt { get; init; }
        public WorkspaceRuleEnvironmentTransfer? AdoptionTransfer { get; init; }
        public string? AdoptionSlotGeneration { get; init; }
        public string? Decision { get; init; }
        internal static RoamingBase FromSelection(OwnerContextStamp owner, AndroidWorkspaceContinuationItem selected,
            WorkspaceRuleEnvironmentTransfer local)
        {
            var remote = selected.RuleEnvironment is { } environment ? RoamingSnapshot.From(environment)
                : selected.Continuation is { } continuation ? RoamingSnapshot.From(continuation, null) : throw Invalid();
            var result = new RoamingBase(remote, selected.RemoteRevision ?? -1, selected.ServerToken ?? "",
                RoamingSnapshot.From(local), owner.AuthorityInstanceId, owner.TransitionRevision);
            if (!result.Valid(owner.Owner.NormalizedValue, local.Binding.WorkspaceId.Value)
                || selected.Character.WorkspaceId != local.Binding.WorkspaceId.Value) throw Invalid();
            return result;
        }
        internal bool Valid(string owner, string workspace)
            => Remote.Valid(owner, workspace) && Local.Valid(owner, workspace) && Revision > 0
                && Token.Length is > 0 and <= 512 && !string.IsNullOrWhiteSpace(OriginalOwnerAuthorityInstanceId)
                && OriginalOwnerTransitionRevision >= 0
                && (AdoptionReceipt is null && AdoptionTransfer is null
                    || AdoptionReceipt is { OperationId: var operation } receipt && operation != Guid.Empty
                        && !string.IsNullOrEmpty(AdoptionSlotGeneration)
                        && AdoptionTransfer is { } transfer && transfer.IsValid(owner, workspace, receipt.SnapshotDigest)
                        && receipt.SourceDigest == transfer.Binding.ClosureDigest
                        && receipt.ContentRevision == transfer.Binding.ContentRevision
                        && receipt.SavedRevision == transfer.Binding.SavedRevision);
    }
    internal sealed record RoamingWrite(Guid OperationId, RoamingSnapshot Submitted, RoamingBase? Expected,
        string OriginalOwnerAuthorityInstanceId, long OriginalOwnerTransitionRevision)
    {
        public string? LocalIncarnationId { get; init; }
        public string? LocalSlotGeneration { get; init; }
        // Absent in legacy journals: absence never proves publication was not sent.
        public int? PreparationVersion { get; init; }
    }
    private string RoamingPath(OwnerContextStamp owner, CharacterWorkspaceId id, string suffix)
        => Path.Combine(_root, "roaming-" + Key(owner.Owner.NormalizedValue) + "-" + Key(id.Value) + suffix);
    internal bool HasRoamingWrites(OwnerContextStamp owner)
    {
        PrepareRoot();
        return Directory.EnumerateFiles(_root, "roaming-" + Key(owner.Owner.NormalizedValue) + "-*.write.json").Any();
    }
    internal RoamingBase? ReadRoamingBase(OwnerContextStamp owner, CharacterWorkspaceId id)
    {
        PrepareRoot(); string path = RoamingPath(owner, id, ".base.json");
        if (!File.Exists(path)) return null;
        var value = Read<RoamingBase>(path, 32768);
        if (!value.Valid(owner.Owner.NormalizedValue, id.Value)) throw Invalid();
        return value;
    }
    internal RoamingWrite? ReadRoamingWrite(OwnerContextStamp owner, CharacterWorkspaceId id)
    {
        PrepareRoot(); string path = RoamingPath(owner, id, ".write.json");
        if (!File.Exists(path)) return null;
        var value = Read<RoamingWrite>(path, 65536);
        if (value.OperationId == Guid.Empty || !value.Submitted.Valid(owner.Owner.NormalizedValue, id.Value)
            || string.IsNullOrWhiteSpace(value.OriginalOwnerAuthorityInstanceId) || value.OriginalOwnerTransitionRevision < 0
            || value.Expected is { } expected && !expected.Valid(owner.Owner.NormalizedValue, id.Value)) throw Invalid();
        return value;
    }
    internal void WriteRoamingBase(OwnerContextStamp owner, CharacterWorkspaceId id, RoamingBase value)
    {
        using var writer = Enter();
        WriteRoamingBaseLocked(owner, id, value);
    }

    internal void CommitRecoveredAdoption(OwnerContextStamp owner, CharacterWorkspaceId id,
        PendingRestore pending, RoamingBase admitted)
    {
        // Recovery and export can both yield. Check the original under the same
        // writer lock that publishes the base and retires the pending operation.
        using var writer = Enter();
        if (ReadRestore(owner, id) != pending || ReadRoamingWrite(owner, id) is not null
            || pending.Roaming is not { } original || original.Local.Environment is not { } proposed
            || admitted.AdoptionReceipt is not { } receipt || receipt.OperationId != pending.OperationId
            || receipt.AdmissionDigest != pending.AdmissionDigest || receipt.SourceDigest != pending.ClosureDigest
            || admitted != (original with
            {
                AdoptionReceipt = receipt, AdoptionTransfer = proposed, Decision = pending.Decision,
                AdoptionSlotGeneration = admitted.LocalSlotGeneration,
                LocalIncarnationId = admitted.LocalIncarnationId, LocalSlotGeneration = admitted.LocalSlotGeneration
            })) throw new RestoreIdentityMismatchException();

        // A crash between these writes retains the original for receipt lookup.
        WriteRoamingBaseLocked(owner, id, admitted);
        RetireRestoreLocked(owner, id, pending.OperationId);
    }

    private void WriteRoamingBaseLocked(OwnerContextStamp owner, CharacterWorkspaceId id, RoamingBase value)
    {
        if (!value.Valid(owner.Owner.NormalizedValue, id.Value)) throw Invalid();
        string path = RoamingPath(owner, id, ".base.json");
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw Invalid();
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".pending";
        WriteNew(temporary, JsonSerializer.SerializeToUtf8Bytes(value));
        File.Move(temporary, path, overwrite: true);
        AndroidPrivateFileDurability.SyncDirectory(_root);
    }
    internal RoamingWrite BeginRoamingWrite(OwnerContextStamp owner, CharacterWorkspaceId id,
        RoamingSnapshot submitted, RoamingBase? expected, WorkspaceContinuationRestoreTarget? target = null,
        WorkspaceContinuationExport? preparation = null, ReadOnlyMemory<byte> bytes = default)
    {
        using var writer = Enter();
        if (ReadRestore(owner, id) is not null || ReadRoamingWrite(owner, id) is not null
            || !submitted.Valid(owner.Owner.NormalizedValue, id.Value)) throw Invalid();
        // Also fence older transport custody created before roaming identities
        // were persisted. A different transfer must not escape its uncertainty.
        if (Uploads(owner.Owner.NormalizedValue).Any(upload => upload.Identity.Transfer.Binding.WorkspaceId == id
            && upload.WasDispatched("pointer") && upload.Publication is null)) throw Invalid();
        if (Directory.EnumerateFileSystemEntries(_root).Take(4097).Count() >= 4096) throw Invalid();
        if (target is not null && (!target.Exists || target.OwnerId != owner.Owner.NormalizedValue
            || target.WorkspaceId != id || target.SnapshotDigest != submitted.Digest
            || target.ContentRevision != submitted.ContentRevision || target.SavedRevision != submitted.SavedRevision
            || string.IsNullOrEmpty(target.IncarnationId) || string.IsNullOrEmpty(target.SlotGeneration))) throw Invalid();
        var pending = new RoamingWrite(Guid.NewGuid(), submitted, expected, owner.AuthorityInstanceId, owner.TransitionRevision)
        {
            LocalIncarnationId = target?.IncarnationId ?? expected?.LocalIncarnationId ?? expected?.AdoptionReceipt?.IncarnationId,
            LocalSlotGeneration = target?.SlotGeneration ?? expected?.LocalSlotGeneration ?? expected?.AdoptionSlotGeneration,
            PreparationVersion = preparation is null ? null : 1
        };
        if (preparation is not null)
        {
            if (RoamingSnapshot.From(preparation, submitted.Environment) != submitted) throw Invalid();
            Guid? transferOperation = null;
            if (submitted.Environment is { } transfer)
            {
                byte[] archive = bytes.ToArray();
                try { transferOperation = Capture(transfer, archive).Identity.Operation; }
                finally { CryptographicOperations.ZeroMemory(archive); }
            }
            string projection = PreparationProjection(preparation, submitted.Environment, expected?.Revision ?? 0, expected?.Token);
            var intent = new PublicationPreparation(pending.OperationId, submitted, expected?.Revision ?? 0,
                expected?.Token, projection, Key(projection), transferOperation);
            byte[] encoded = JsonSerializer.SerializeToUtf8Bytes(intent);
            try
            {
                var retained = Directory.EnumerateFiles(_root, "publication-" + Key(owner.Owner.NormalizedValue) + "-*.preparation").Take(257).ToArray();
                if (Encoding.UTF8.GetByteCount(projection) > 768 * 1024 || encoded.Length > 8 * 768 * 1024
                    || retained.Length >= 256 || retained.Sum(p => new FileInfo(p).Length) + encoded.Length > 256L * 1024 * 1024) throw Invalid();
                WriteNew(OriginalPath(owner, pending.OperationId) + ".preparation", encoded);
            }
            finally { CryptographicOperations.ZeroMemory(encoded); }
        }
        // The explicit stage becomes visible only after original bytes and intent
        // are durable. A crash here cannot expose a resumable but incomplete write.
        WriteNew(RoamingPath(owner, id, ".write.json"), JsonSerializer.SerializeToUtf8Bytes(pending));
        return pending;
    }
    internal void CompleteRoamingWrite(OwnerContextStamp owner, CharacterWorkspaceId id, RoamingWrite original)
    {
        using var writer = Enter();
        if (ReadRoamingWrite(owner, id) != original) throw Invalid();
        var retained = ReadOriginalPublication(owner, id, original.OperationId);
        if (retained is null && original.PreparationVersion is not null) throw Invalid();
        if (retained is not null)
        {
            var receipt = ReadOriginalOutcome(owner, retained) ?? throw Invalid();
            if (receipt.Status == "committed")
            {
                var known = ReadRoamingBase(owner, id);
                if (known?.PublicationOperationId != original.OperationId || known.Remote != original.Submitted
                    || known.Local != original.Submitted || known.Revision != receipt.Revision || known.Token != receipt.Token) throw Invalid();
            }
            else if (receipt.Status is not ("conflicted" or "not_committed")) throw Invalid();
            if (original.Submitted.Environment is { } transfer)
            {
                var upload = Uploads(owner.Owner.NormalizedValue).Single(value => value.Identity.Transfer == transfer);
                if (upload.Identity.Operation != retained.TransferOperationId) throw Invalid();
                if (receipt.Status == "committed") upload.ConfirmPublication(receipt.Revision!.Value, receipt.Token!, true);
                else if (upload.WasDispatched("pointer")) upload.RecordRejectedPointer();
            }
        }
        string path = RoamingPath(owner, id, ".write.json");
        File.Move(path, path + "." + original.OperationId.ToString("N") + ".complete", overwrite: false);
        AndroidPrivateFileDurability.SyncDirectory(_root);
    }
    internal bool HasConfirmedRoamingPublication(OwnerContextStamp owner, CharacterWorkspaceId id,
        RoamingWrite original, long revision, string token)
        => ReadConfirmedRoamingPublication(owner, id, original) is { } published
            && published.Revision == revision && published.Token == token;

    internal Published? ReadConfirmedRoamingPublication(OwnerContextStamp owner, CharacterWorkspaceId id, RoamingWrite original)
    {
        using var writer = Enter();
        if (ReadRoamingWrite(owner, id) != original) throw Invalid();
        var retained = ReadOriginalPublication(owner, id, original.OperationId);
        if (retained is not null)
        {
            var receipt = ReadOriginalOutcome(owner, retained);
            return OriginalWasDispatched(owner, original.OperationId) && receipt is { Status: "committed", Revision: > 0 }
                && receipt.RequestDigest is { Length: 64 } && receipt.Token is { Length: 64 }
                && (receipt.Revision == (original.Expected?.Revision ?? 0) + 1 && receipt.Token != original.Expected?.Token
                    || receipt.Revision == original.Expected?.Revision && receipt.Token == original.Expected?.Token)
                ? new Published(receipt.Revision.Value, receipt.Token, true) : null;
        }
        if (original.PreparationVersion is not null) return null;
        if (original.Submitted.Environment is not { } transfer) return null;
        var upload = Uploads(owner.Owner.NormalizedValue).SingleOrDefault(value => value.Identity.Transfer == transfer);
        // A roster observation alone cannot identify a recreated row following
        // response loss. Only the transport's durable acknowledged CAS response
        // may supply the otherwise unknown successor token. Older receipts fail closed.
        return upload is not null && upload.HasExactPointerDispatch()
            && upload.PointerCas == new PointerExpectation(original.Expected?.Revision ?? 0, original.Expected?.Token)
            && upload.Publication is { ResponseConfirmed: true } published
            && published.Revision == (original.Expected?.Revision ?? 0) + 1
            && !string.IsNullOrEmpty(published.Token) && published.Token != original.Expected?.Token
                ? published : null;
    }

    // Local preparation intent contains no grant or seal proof. All fields that
    // determine the publication are captured before the first preparation HTTP.
    internal sealed record PublicationPreparation(Guid OperationId, RoamingSnapshot Submitted,
        long ExpectedRevision, string? ExpectedToken, string ProjectionJson, string Digest, Guid? TransferOperationId);
    private static string PreparationProjection(WorkspaceContinuationExport continuation,
        WorkspaceRuleEnvironmentTransfer? transfer, long expectedRemoteRevision, string? expectedServerToken)
    {
        var workspace = continuation.Snapshot.Workspace;
        if (workspace.LastUpdatedUtc == default) throw Invalid();
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        if (transfer is not null)
            return JsonSerializer.Serialize(new
            {
                workspaceId = workspace.Id.Value, rulesetId = workspace.Document.RulesetId,
                format = workspace.Document.Format.ToString(), schemaVersion = workspace.Document.SchemaVersion,
                payloadKind = workspace.Document.PayloadKind, payload = "", updatedAtUtc = workspace.LastUpdatedUtc,
                expectedRemoteRevision, expectedServerToken, workspaceSnapshot = (JsonElement?)null,
                workspaceSnapshotDigest = (string?)null, workspaceContinuation = (JsonElement?)null,
                workspaceContinuationDigest = continuation.SnapshotDigest, ruleEnvironment = transfer
            }, options);
        byte[] encoded = WorkspaceContinuationTransport.Encode(continuation, 512 * 1024);
        try
        {
            using var envelope = JsonDocument.Parse(encoded, new JsonDocumentOptions { MaxDepth = 128 });
            return JsonSerializer.Serialize(new
            {
                workspaceId = workspace.Id.Value, rulesetId = workspace.Document.RulesetId,
                format = workspace.Document.Format.ToString(), schemaVersion = workspace.Document.SchemaVersion,
                payloadKind = workspace.Document.PayloadKind, payload = workspace.Document.Content, updatedAtUtc = workspace.LastUpdatedUtc,
                name = (string?)null, alias = (string?)null, metatype = (string?)null, buildMethod = (string?)null,
                createdVersion = (string?)null, appVersion = (string?)null, karma = 0m, nuyen = 0m, created = false,
                expectedRemoteRevision, expectedServerToken, workspaceSnapshot = (JsonElement?)null,
                workspaceSnapshotDigest = (string?)null, workspaceContinuation = envelope.RootElement,
                workspaceContinuationDigest = continuation.SnapshotDigest, ruleEnvironment = (WorkspaceRuleEnvironmentTransfer?)null
            }, options);
        }
        finally { CryptographicOperations.ZeroMemory(encoded); }
    }
    internal PublicationPreparation? ReadPreparation(OwnerContextStamp owner, CharacterWorkspaceId id, Guid operation)
    {
        var pending = ReadRoamingWrite(owner, id);
        if (pending?.OperationId != operation || pending.PreparationVersion != 1) return null;
        var intent = Read<PublicationPreparation>(OriginalPath(owner, operation) + ".preparation", 8 * 768 * 1024);
        if (intent.OperationId != operation || intent.Submitted != pending.Submitted
            || intent.ExpectedRevision != (pending.Expected?.Revision ?? 0) || intent.ExpectedToken != pending.Expected?.Token
            || intent.ProjectionJson is null || Encoding.UTF8.GetByteCount(intent.ProjectionJson) > 768 * 1024
            || Key(intent.ProjectionJson) != intent.Digest) throw Invalid();
        if (intent.Submitted.Environment is { } transfer
            ? Uploads(owner.Owner.NormalizedValue).SingleOrDefault(p => p.Identity.Transfer == transfer)?.Identity.Operation != intent.TransferOperationId
            : intent.TransferOperationId is not null) throw Invalid();
        return intent;
    }

    // The private original is never reconstructed from today's character or grant.
    // These methods share the existing transfer writer lease; callers hold Enter().
    internal sealed record OriginalPublication(Guid OperationId, string Owner, string Workspace,
        RoamingSnapshot Submitted, long ExpectedRevision, string? ExpectedToken, string Json, string Digest, Guid? TransferOperationId);
    internal sealed record OriginalPublicationOutcome(string RequestDigest, string Status,
        long? Revision, string? Token, int? RejectionStatusCode);
    private string OriginalPath(OwnerContextStamp owner, Guid operation)
        => Path.Combine(_root, "publication-" + Key(owner.Owner.NormalizedValue) + "-" + operation.ToString("N"));
    internal OriginalPublication CaptureOriginalPublication(OwnerContextStamp owner, CharacterWorkspaceId id,
        Guid operation, RoamingSnapshot submitted, long revision, string? token, string json)
    {
        var write = ReadRoamingWrite(owner, id);
        if (write is null || write.OperationId != operation || write.Submitted != submitted
            || (write.Expected?.Revision ?? 0) != revision || write.Expected?.Token != token
            || Encoding.UTF8.GetByteCount(json) > 768 * 1024) throw Invalid();
        var original = new OriginalPublication(operation, owner.Owner.NormalizedValue, id.Value,
            submitted, revision, token, json, Key(json), submitted.Environment is null ? null
                : Uploads(owner.Owner.NormalizedValue).Single(value => value.Identity.Transfer == submitted.Environment).Identity.Operation);
        string path = OriginalPath(owner, operation) + ".json";
        if (File.Exists(path))
        {
            if (ReadOriginalPublication(owner, id, operation) != original) throw Invalid();
            return original;
        }
        var retained = Directory.EnumerateFiles(_root, "publication-" + Key(owner.Owner.NormalizedValue) + "-*.json").Take(257).ToArray();
        byte[] captured = JsonSerializer.SerializeToUtf8Bytes(original);
        try
        {
            if (retained.Length >= 256 || captured.Length > 8 * 768 * 1024
                || retained.Sum(p => new FileInfo(p).Length) + captured.Length > 256L * 1024 * 1024) throw Invalid();
            WriteNew(path, captured);
        }
        finally { CryptographicOperations.ZeroMemory(captured); }
        return original;
    }
    internal OriginalPublication? ReadOriginalPublication(OwnerContextStamp owner, CharacterWorkspaceId id, Guid operation)
    {
        PrepareRoot(); string path = OriginalPath(owner, operation) + ".json";
        if (!File.Exists(path)) return null; // Old pending rows are not upgraded by guessing their body.
        var original = Read<OriginalPublication>(path, 8 * 768 * 1024);
        var write = ReadRoamingWrite(owner, id);
        if (operation == Guid.Empty || original.OperationId != operation || original.Owner != owner.Owner.NormalizedValue
            || original.Workspace != id.Value || original.Json is null || Encoding.UTF8.GetByteCount(original.Json) > 768 * 1024
            || Key(original.Json) != original.Digest || write is null || write.OperationId != operation
            || original.Submitted != write.Submitted || original.ExpectedRevision != (write.Expected?.Revision ?? 0)
            || original.ExpectedToken != write.Expected?.Token) throw Invalid();
        if (original.Submitted.Environment is { } environment
            && Uploads(owner.Owner.NormalizedValue).SingleOrDefault(value => value.Identity.Transfer == environment)?.Identity.Operation
                != original.TransferOperationId) throw Invalid();
        if (original.Submitted.Environment is null && original.TransferOperationId is not null) throw Invalid();
        using var document = JsonDocument.Parse(original.Json);
        RejectDuplicates(document.RootElement);
        var body = document.RootElement;
        if (body.GetProperty("workspaceId").GetString() != id.Value
            || body.GetProperty("expectedRemoteRevision").GetInt64() != original.ExpectedRevision
            || body.GetProperty("expectedServerToken").GetString() != original.ExpectedToken
            || body.GetProperty("workspaceContinuationDigest").GetString() != original.Submitted.Digest
            || string.IsNullOrWhiteSpace(body.GetProperty("installationId").GetString())) throw Invalid();
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var transfer = body.GetProperty("ruleEnvironment").ValueKind == JsonValueKind.Null ? null
            : body.GetProperty("ruleEnvironment").Deserialize<WorkspaceRuleEnvironmentTransfer>(options);
        if (transfer != original.Submitted.Environment) throw Invalid();
        if (transfer is null)
        {
            byte[] continuation = Encoding.UTF8.GetBytes(body.GetProperty("workspaceContinuation").GetRawText());
            try
            {
                if (!WorkspaceContinuationTransport.TryDecodeCandidate(continuation, 512 * 1024, out var captured)
                    || RoamingSnapshot.From(captured, null) != original.Submitted
                    || captured.Snapshot.Workspace.Document.Content != body.GetProperty("payload").GetString()) throw Invalid();
            }
            finally { CryptographicOperations.ZeroMemory(continuation); }
        }
        else if (body.GetProperty("payload").GetString() != ""
            || body.GetProperty("workspaceContinuation").ValueKind != JsonValueKind.Null) throw Invalid();
        return original;
    }
    internal bool OriginalWasDispatched(OwnerContextStamp owner, Guid operation)
    {
        string path = OriginalPath(owner, operation) + ".sent";
        if (!File.Exists(path)) return false;
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 || new FileInfo(path).Length != 16
            || !File.ReadAllBytes(path).AsSpan().SequenceEqual(operation.ToByteArray())) throw Invalid();
        return true;
    }
    internal void PinOriginalRequestDigest(OwnerContextStamp owner, OriginalPublication original, string digest)
    {
        string path = OriginalPath(owner, original.OperationId) + ".binding";
        if (File.Exists(path)) { if (Read<string>(path, 128) != digest) throw Invalid(); }
        else WriteNew(path, JsonSerializer.SerializeToUtf8Bytes(digest));
    }
    internal void MarkOriginalDispatch(OwnerContextStamp owner, OriginalPublication original)
    {
        if (ReadOriginalPublication(owner, new(original.Workspace), original.OperationId) != original) throw Invalid();
        WriteNew(OriginalPath(owner, original.OperationId) + ".sent", original.OperationId.ToByteArray());
    }
    internal OriginalPublicationOutcome? ReadOriginalOutcome(OwnerContextStamp owner, OriginalPublication original)
    {
        string path = OriginalPath(owner, original.OperationId) + ".outcome";
        if (!File.Exists(path)) return null;
        var receipt = Read<OriginalPublicationOutcome>(path, 2048);
        if (receipt.RequestDigest is not { Length: 64 }
            || !receipt.RequestDigest.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f')
            || Read<string>(OriginalPath(owner, original.OperationId) + ".binding", 128) != receipt.RequestDigest) throw Invalid();
        if (receipt.Status == "committed")
        {
            if (receipt.Revision is not > 0 || receipt.Token is not { Length: 64 } || receipt.RejectionStatusCode is not null
                || !receipt.Token.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f')) throw Invalid();
        }
        else if (receipt.Revision is not null || receipt.Token is not null
            || !(receipt.Status == "conflicted" && receipt.RejectionStatusCode == 409
                || receipt.Status == "not_committed" && receipt.RejectionStatusCode is 400 or 428 or 507)) throw Invalid();
        return receipt;
    }
    internal void RecordOriginalOutcome(OwnerContextStamp owner, OriginalPublication original, OriginalPublicationOutcome outcome)
    {
        if (ReadOriginalPublication(owner, new(original.Workspace), original.OperationId) != original
            || !OriginalWasDispatched(owner, original.OperationId)) throw Invalid();
        var previous = ReadOriginalOutcome(owner, original);
        if (previous is not null) { if (previous != outcome) throw Invalid(); return; }
        WriteNew(OriginalPath(owner, original.OperationId) + ".outcome", JsonSerializer.SerializeToUtf8Bytes(outcome));
    }

    private static T Read<T>(string path, int maximum)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 || new FileInfo(path).Length > maximum) throw Invalid();
        byte[] bytes = File.ReadAllBytes(path);
        try
        {
            using var document = JsonDocument.Parse(bytes);
            RejectDuplicates(document.RootElement);
            return JsonSerializer.Deserialize<T>(bytes) ?? throw Invalid();
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
    private static void RejectDuplicates(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            { if (!names.Add(property.Name)) throw Invalid(); RejectDuplicates(property.Value); }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) RejectDuplicates(item);
    }
    private static void WriteNew(string path, ReadOnlySpan<byte> bytes)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".pending";
        using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        { file.Write(bytes); file.Flush(true); }
        File.Move(temporary, path, overwrite: false);
        AndroidPrivateFileDurability.SyncDirectory(Path.GetDirectoryName(path)!);
    }
    private static IOException Invalid() => new("The original private archive recovery identity is unavailable.");
}
