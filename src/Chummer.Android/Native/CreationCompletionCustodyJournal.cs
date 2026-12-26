using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Chummer.Presentation.Creation;
using System.Text.Json.Serialization;
using Chummer.Android.Platform;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;

namespace Chummer.Android.Native;

// Identity/expectation only: no review graph, character XML, credentials or write authority.
internal sealed record CompletionCustody(
    Guid Id, string Owner, bool LocalOwner, string Authority, long Transition,
    string OwnerStampDigest, string Workspace, long ContentRevision, long SavedRevision,
    bool Draft, string Key, string CommandDigest, string ReviewDigest, string PlanDigest,
    string ExpectedReceiptDigest)
{
    // Comparison-only witness for new paid Career saves. Omission preserves
    // historical Apply bytes and digests.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CompletionCareerRoundLink? CareerRound { get; init; }

    // Omitted for historical/manual drafts. This is settlement comparison data,
    // never a recovered proposal or permission to replay Apply.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CompletionDraftRoundLink? DraftRound { get; init; }

    internal CompletionCustody WithCareerRound(CompletionRoundSettlement? settled)
        => settled is null ? this
            : this with { CareerRound = CreationCompletionCustodyJournal.CaptureCareerRoundLink(this, settled) };

    internal CompletionCustody WithDraftRound(CompletionRoundSettlement? settled)
        => settled is null ? this
            : this with { DraftRound = CreationCompletionCustodyJournal.CaptureDraftRoundLink(this, settled) };

    internal bool SameOwner(OwnerContextStamp owner) => owner.IsValid
        && Owner == owner.Owner.Value && LocalOwner == owner.Owner.IsLocalSingleUser;

    // Same-process ABA stays refused. A newly issued authority may READ for the
    // same stable owner, never execute this historical mutation authorization.
    internal bool CanRead(OwnerContextStamp owner) => SameOwner(owner)
        && (Authority != owner.AuthorityInstanceId || Transition == owner.TransitionRevision);
}

/// <summary>Bounded, private custody for Finish Character; not a Core receipt or replay queue.</summary>
public sealed partial class CreationCompletionCustodyJournal
{
    internal const int MaximumBytes = 64 * 1024;
    internal const string FileName = "completion-custody.v1.json";
    internal const string ExpectedSuffix = ".expected.v1";
    private static readonly byte[] ExpectedBytes = "chummer.android.completion-custody.expected.v1\n"u8.ToArray();
    private const string Schema = "chummer.android.completion-custody.v1";
    private static readonly object Gate = new(); // Android host uses one process.
    private static readonly JsonSerializerOptions Json = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        // Pending Quality commands include Selection.Equipment.AmmunitionOptionIds.
        // Its ID values need ten serializer levels; the typed DTO, option-count
        // and byte bounds remain unchanged. Historical bytes remain canonical.
        RespectRequiredConstructorParameters = true, MaxDepth = 10
    };
    private sealed record Envelope(string Schema, CompletionCustody[] Rows, string Digest)
    {
        // Omitted for historical envelopes; their canonical bytes/digest remain valid.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public CompletionRoundCustody[]? Rounds { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? RoundsDigest { get; init; }
    }
    private readonly string _directory;
    // Sibling of the custody directory: losing that directory must not look like first use.
    private readonly string _expectedPath;
    private readonly Action<string> _sync;
    private bool _faulted;
    internal bool IsAvailable => !_faulted;

    private CreationCompletionCustodyJournal()
    {
        _directory = _expectedPath = string.Empty;
        _sync = AndroidPrivateFileDurability.SyncDirectory;
        _faulted = true;
    }

    internal CreationCompletionCustodyJournal(string privateDirectory, Action<string>? sync = null)
    {
        _directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(privateDirectory));
        _expectedPath = _directory + ExpectedSuffix;
        _sync = sync ?? AndroidPrivateFileDurability.SyncDirectory;
    }

    public static CreationCompletionCustodyJournal CreateForCurrentApplication()
        => CreateForPrivateDirectory(() =>
        {
#if ANDROID
            var context = global::Android.App.Application.Context;
            string root = context.ApplicationInfo?.DataDir ?? throw new IOException("Private storage unavailable.");
            using var platformRoot = new Java.IO.File(root);
            string noBackup = context.NoBackupFilesDir?.AbsolutePath ?? throw new IOException("Private storage unavailable.");
            string canonical = AndroidLinkedCharacterIntentJournal.RebasePrivateStateDirectory(
                noBackup, root, platformRoot.CanonicalPath);
            return Path.Combine(canonical, "completion-custody");
#else
            throw new PlatformNotSupportedException("Completion custody requires private Android storage.");
#endif
        });

    // The production boundary includes path resolution and initialization, not a throwing lazy DI factory.
    internal static CreationCompletionCustodyJournal CreateForPrivateDirectory(
        Func<string> resolveDirectory, Action<string>? sync = null)
    {
        CreationCompletionCustodyJournal? journal = null;
        try
        {
            journal = new(resolveDirectory(), sync);
            lock (Gate) journal.InitializeLocked();
            return journal;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Preserve all private evidence. No path or exception is exposed in product copy.
            if (journal is null) return new();
            journal._faulted = true;
            return journal;
        }
    }

    private void InitializeLocked()
    {
        CheckExpectedPaths();
        if (File.Exists(_expectedPath))
        {
            _ = ReadLocked();
            return;
        }
        // Only this explicit provisioning path accepts a truly new installation.
        // Existing unmarked storage is evidence, never an empty-journal migration.
        if (File.Exists(_directory) || Directory.Exists(_directory))
            throw new IOException("Completion custody initialization needs recovery.");
        string parent = Path.GetDirectoryName(_directory)!;
        string provisioning = _expectedPath + ".pending";
        WriteNewPrivateFile(provisioning, ExpectedBytes);
        _sync(parent);
        Directory.CreateDirectory(_directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        CheckDirectory();
        _sync(parent);
        WriteLocked([]);
        // Envelope and directory are acknowledged before readiness. Any surviving
        // pending marker blocks first use/restart; it is never automatically repaired.
        File.Move(provisioning, _expectedPath);
        _sync(parent);
        _ = ReadLocked();
    }

    private void CheckExpectedPaths()
    {
        if (!OperatingSystem.IsAndroid() && !OperatingSystem.IsLinux())
            throw new PlatformNotSupportedException("Completion custody requires Android/Linux durability.");
        CheckPath(_directory);
        // Keep the OS-owned no-backup parent's platform permissions. The owned
        // custody directory and marker/envelope files enforce 0700/0600 below.
        if (!Directory.Exists(Path.GetDirectoryName(_directory)!))
            throw new IOException("Private storage unavailable.");
        CheckPath(_expectedPath);
        CheckPath(_expectedPath + ".pending");
        if (Directory.Exists(_expectedPath)
            || File.Exists(_expectedPath + ".pending") || Directory.Exists(_expectedPath + ".pending"))
            throw new IOException("Completion custody provisioning needs recovery.");
    }

    private void CheckExpectedState()
    {
        CheckExpectedPaths();
        if (!File.Exists(_expectedPath)) throw new IOException("Completion custody expectation is missing.");
        CheckPermissions(_expectedPath, directory: false);
        using var stream = new FileStream(_expectedPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length != ExpectedBytes.Length) throw new IOException("Invalid completion custody expectation.");
        var bytes = new byte[ExpectedBytes.Length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1 || !bytes.AsSpan().SequenceEqual(ExpectedBytes))
            throw new IOException("Invalid completion custody expectation.");
    }

    internal CompletionCustody[] Read()
    {
        lock (Gate)
        {
            try { return ReadLocked(); }
            catch { _faulted = true; throw; }
        }
    }

    internal bool Add(CompletionCustody row, int otherUnresolved)
    {
        lock (Gate)
        {
            try
            {
                var envelope = ReadEnvelopeLocked();
                var rows = envelope.Rows;
                Validate(row);
                _ = RequireCareerRoundIndex(envelope, row, requireActive: true);
                _ = RequireDraftRoundIndex(envelope, row, requireActive: true);
                var next = rows.Append(row).ToArray();
                if (otherUnresolved < 0
                    || (long)ActiveAdmissionSlots(next, envelope.Rounds) + otherUnresolved > RunnerSessionCoordinator.PendingCreationCompletionCapacity
                    || !FitsAdmissionBytes(next, envelope.Rounds)
                    || rows.Any(x => x.Owner == row.Owner && x.LocalOwner == row.LocalOwner && x.Workspace == row.Workspace))
                    return false;
                WriteLocked(next, envelope.Rounds);
                return true;
            }
            catch { _faulted = true; throw; }
        }
    }

    // Also used for known failures/cancel-safe navigation. Never release an active
    // paid fence here; cold confirmed navigation uses its linked atomic path.
    internal void Retire(CompletionCustody row)
    {
        lock (Gate)
        {
            try
            {
                var envelope = ReadEnvelopeLocked();
                var rows = envelope.Rows;
                if (!rows.Contains(row)) throw new IOException("Completion custody differs.");
                _ = RequireCareerRoundIndex(envelope, row, requireActive: false);
                _ = RequireDraftRoundIndex(envelope, row, requireActive: false);
                WriteLocked(rows.Where(x => x != row).ToArray(), envelope.Rounds);
            }
            catch { _faulted = true; throw; }
        }
    }

    private CompletionCustody[] ReadLocked() => ReadEnvelopeLocked().Rows;

    private Envelope ReadEnvelopeLocked()
    {
        if (_faulted) throw new IOException("Completion custody needs recovery; preserve private state.");
        CheckExpectedState();
        CheckDirectory();
        string path = Path.Combine(_directory, FileName);
        CheckPath(path);
        if (!File.Exists(path)) throw new IOException("Expected completion custody is missing.");
        CheckPermissions(path, directory: false);
        if (new FileInfo(path).Length is <= 0 or > MaximumBytes)
            throw new IOException("Invalid completion custody file.");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is <= 0 or > MaximumBytes) throw new IOException("Invalid completion custody size.");
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new IOException("Completion custody changed during read.");
        var envelope = JsonSerializer.Deserialize<Envelope>(bytes, Json) ?? throw new IOException("Invalid completion custody.");
        // Canonical bytes also reject duplicate/missing fields; private state is only written here.
        if ((!bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(envelope, Json))
            && !bytes.AsSpan().SequenceEqual(SerializeHistoricalEnvelope(envelope)))
            || envelope.Schema != Schema || envelope.Rows is null
            || envelope.Rows.Length > RunnerSessionCoordinator.PendingCreationCompletionCapacity
            || envelope.Digest != CharacterCreationFinalizationDigest.Compute(envelope.Rows))
            throw new IOException("Completion custody integrity differs.");
        foreach (var row in envelope.Rows) Validate(row);
        if (envelope.Rows.Select(x => x.Id).Distinct().Count() != envelope.Rows.Length
            || envelope.Rows.Select(x => (x.Owner, x.LocalOwner, x.Workspace)).Distinct().Count() != envelope.Rows.Length)
            throw new IOException("Duplicate completion custody.");
        ValidateRounds(envelope);
        return envelope;
    }

    private static byte[] SerializeHistoricalEnvelope<T>(T envelope)
    {
        // The accepted pre-join writer placed LifecycleResultSchema immediately
        // before AugmentationEvaluationSchema. Recognize only that exact typed
        // encoding; do not rewrite custody or relax row/digest validation.
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Type != typeof(CompletionOodaRequestSemantics)) return;
            var augmentation = info.Properties.FirstOrDefault(x => x.Name == "AugmentationEvaluationSchema");
            var lifecycle = info.Properties.FirstOrDefault(x => x.Name == "LifecycleResultSchema");
            if (augmentation is null || lifecycle is null) return;
            int index = info.Properties.IndexOf(augmentation);
            if (info.Properties.IndexOf(lifecycle) != index + 1) return;
            info.Properties.Remove(lifecycle);
            info.Properties.Insert(index, lifecycle);
        });
        var historicalJson = new JsonSerializerOptions(Json) { TypeInfoResolver = resolver };
        return JsonSerializer.SerializeToUtf8Bytes(envelope, historicalJson);
    }

    private void WriteLocked(CompletionCustody[] rows, CompletionRoundCustody[]? rounds = null)
    {
        byte[] bytes = SerializeEnvelope(rows, rounds);
        if (bytes.Length > MaximumBytes) throw new IOException("Completion custody capacity exceeded.");
        CheckDirectory();
        string path = Path.Combine(_directory, FileName);
        CheckPath(path);
        // Fixed temporary name: an interrupted write is evidence, never silently swept.
        string temporary = path + ".pending";
        WriteNewPrivateFile(temporary, bytes);
        File.Move(temporary, path, overwrite: true);
        _sync(_directory);
        // A failed sync latches this instance closed. No cleanup can erase uncertainty.
    }

    private static byte[] SerializeEnvelope(CompletionCustody[] rows, CompletionRoundCustody[]? rounds)
        => JsonSerializer.SerializeToUtf8Bytes(new Envelope(Schema, rows,
            CharacterCreationFinalizationDigest.Compute(rows))
        {
            Rounds = rounds,
            RoundsDigest = rounds is null ? null : CharacterCreationFinalizationDigest.Compute(rounds)
        }, Json);

    private static void WriteNewPrivateFile(string path, byte[] bytes)
    {
        using var stream = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
            Options = FileOptions.WriteThrough, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
        });
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    private void CheckDirectory()
    {
        if (!OperatingSystem.IsAndroid() && !OperatingSystem.IsLinux())
            throw new PlatformNotSupportedException("Completion custody requires Android/Linux durability.");
        CheckPath(_directory);
        if (!Directory.Exists(_directory)) throw new IOException("Private storage unavailable.");
        CheckPermissions(_directory, directory: true);
        CheckPath(Path.Combine(_directory, FileName + ".pending"));
        if (File.Exists(Path.Combine(_directory, FileName + ".pending"))
            || Directory.Exists(Path.Combine(_directory, FileName + ".pending")))
            throw new IOException("Interrupted completion custody write; preserve private state.");
    }

    private static void CheckPath(string path)
    {
        for (string? current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            var info = new FileInfo(current);
            if (info.LinkTarget is not null || (info.Exists && (info.Attributes & FileAttributes.ReparsePoint) != 0))
                throw new IOException("Completion custody paths must not contain links.");
        }
        if (Directory.Exists(path) && Path.GetFileName(path).StartsWith(FileName, StringComparison.Ordinal))
            throw new IOException("Completion custody must be a private file.");
    }

    private static void CheckPermissions(string path, bool directory)
    {
        UnixFileMode mode = File.GetUnixFileMode(path);
        const UnixFileMode others = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
            | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
        UnixFileMode required = UnixFileMode.UserRead | UnixFileMode.UserWrite
            | (directory ? UnixFileMode.UserExecute : 0);
        if ((mode & required) != required || (mode & others) != 0
            || (!directory && (mode & UnixFileMode.UserExecute) != 0))
            throw new IOException("Completion custody storage is not private.");
    }

    private static void Validate(CompletionCustody row)
    {
        if (row is null || row.Id == Guid.Empty || !Text(row.Owner) || !Text(row.Authority) || !Text(row.Workspace)
            || !Text(row.Key) || row.Transition < 0 || row.ContentRevision < 0 || row.ContentRevision == long.MaxValue
            || row.SavedRevision < 0 || row.SavedRevision > row.ContentRevision
            || !Hash(row.OwnerStampDigest) || !Hash(row.CommandDigest) || !Hash(row.ReviewDigest)
            || !Hash(row.PlanDigest) || !Hash(row.ExpectedReceiptDigest)) throw new IOException("Invalid completion identity.");
        var owner = row.LocalOwner ? OwnerScope.LocalSingleUser : new OwnerScope(row.Owner);
        if (owner.Value != row.Owner || owner.UsesLocalSingleUserValue != row.LocalOwner
            || row.OwnerStampDigest != CharacterCreationFinalizationDigest.Compute(new OwnerContextStamp(owner, row.Authority, row.Transition)))
            throw new IOException("Invalid original completion owner binding.");
        ValidateCareerRoundLink(row);
        ValidateDraftRoundLink(row);
    }
    private static bool Text(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 256
        && value.Trim() == value && !value.Any(char.IsControl);
    private static bool Hash(string? value) => CharacterCreationFinalizationDigest.IsCanonical(value);
}
