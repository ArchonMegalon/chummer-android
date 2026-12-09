using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;

namespace Chummer.Android.Proof;

/// <summary>
/// Publishes a bounded, read-only observation for the disposable API-36 proof APK. The only
/// external reader is an exact app-private run-as/cat command; this type exposes no command or
/// mutation surface and is not compiled into normal Debug, ARM64, Release, or Play artifacts.
/// </summary>
public sealed class Api36ProofStatePublisher
{
    public const string RelativePath = "api36-proof/state.v2.json";
    public const string ImportRelativePath = "api36-proof/import.v1.json";

    // Diagnostic breadcrumbs only: no runner values, credentials, or authority receipt.
    // This file and its callers are excluded from ordinary/Play builds.
    internal static void TraceCreationDialogStage(string actionId, string stage, long renderGeneration = 0)
    {
        if (!AndroidE2EAuthority.Enabled || !string.Equals(actionId, "create_character", StringComparison.Ordinal))
            return;
        try
        {
            global::Android.Util.Log.Info("ChummerCreateDiag",
                $"CHUMMER_CREATE_DIAGNOSTIC stage={stage} render={renderGeneration} ticks={System.Diagnostics.Stopwatch.GetTimestamp()}");
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Observation must never prevent or replay the user's action.
        }
    }
    private readonly object _sync = new();
    private readonly string _directory;
    private readonly string _path;
    private readonly string _temporaryPath;
    private readonly string _importPath;
    private readonly string _importTemporaryPath;
    private readonly string _processInstanceId = Guid.NewGuid().ToString("D");
    private readonly Api36ProofBuildIdentity _build;
    private long _sequence;
    private long _importSequence;
    private string? _importOperationId;
    private Api36ImportPickerState? _importPicker;
    private Api36ImportStreamState? _importStream;
    private Api36ImportWorkspaceState? _importWorkspace;
    private Api36ImportPostReadState? _importPostRead;
    private string _importStage = "picker-launched";
    private bool _importActivationIssued;
    private string? _importFailureCode;
    private static readonly AsyncLocal<PortableImportObservation?> PortableObservation = new();

    public sealed class DocumentImportOperation
    {
        internal readonly Api36ProofStatePublisher Publisher;
        internal readonly string Id;
        internal readonly long Generation;
        internal readonly long StartedTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        internal DocumentImportOperation(Api36ProofStatePublisher publisher, string id, long generation)
            => (Publisher, Id, Generation) = (publisher, id, generation);
    }

    // The holder is created in the coordinator's async context before document dispatch.
    // The Android hook binds it once, inside BeginDocumentImport's existing lock.
    internal sealed class PortableImportObservation : System.Diagnostics.TraceListener
    {
        private readonly PortableImportObservation? _previous = PortableObservation.Value;
        private readonly object _gate = new();
        private bool _disposed;
        internal DocumentImportOperation? Operation { get; set; }
        internal PortableImportObservation()
        {
            try
            {
                System.Diagnostics.Trace.Listeners.Add(this);
                PortableObservation.Value = this;
            }
            catch
            {
                Dispose();
                throw; // TryObservePortableImport suppresses diagnostic setup failure.
            }
        }

        public override bool IsThreadSafe => true;
        public override void Write(string? message) { }
        public override void WriteLine(string? message) { }
        public override void WriteLine(string? message, string? category)
        {
            try
            {
                lock (_gate)
                {
                    // Task.Run captures this holder's ExecutionContext, including across
                    // the serialized executor's predecessor await. Never infer ownership
                    // from a global "current import" or from the emitting thread alone.
                    if (_disposed || !ReferenceEquals(PortableObservation.Value, this)
                        || Operation is not { } operation || category != "Chummer.RuleUpdate3120"
                        || !Api36ImportProofStateContract.IsReviewTimingStage(message)) return;
                    operation.Publisher.TryForOperation(operation, () =>
                    {
                        TryRecordPortableStage(operation, message!);
                        var publisher = operation.Publisher;
                        if (publisher._importPostRead is not { } recorded || recorded.Stage != message) return;
                        // Existing proof JSON retains the original operation/process/build
                        // binding and digest. Logcat also retains each fixed checkpoint and
                        // the actual monotonic frequency; no character or exception data.
                        try
                        {
                            global::Android.Util.Log.Info("Chummer.RuleUpdate3120",
                                FormattableString.Invariant($"stage={message} elapsedTicks={recorded.ElapsedTicks} frequency={System.Diagnostics.Stopwatch.Frequency} operation={operation.Id} pid={Environment.ProcessId} instance={publisher._processInstanceId} build={publisher._build.ProofBuildId}"));
                        }
                        catch (Exception) { } // Managed stubs/logcat failure cannot affect Core.
                    });
                }
            }
            catch (Exception) { } // Observation never changes Core results or lease release.
        }

        protected override void Dispose(bool disposing)
        {
            try
            {
                lock (_gate)
                {
                    _disposed = true; // Also fences already captured, late worker contexts.
                    if (ReferenceEquals(PortableObservation.Value, this)) PortableObservation.Value = _previous;
                }
            }
            catch (Exception) { } // Diagnostic disposal must not replace the user's result.
            finally
            {
                try { System.Diagnostics.Trace.Listeners.Remove(this); }
                catch (Exception) { }
                try { base.Dispose(disposing); }
                catch (Exception) { }
            }
        }
    }

    internal static PortableImportObservation? TryObservePortableImport()
    {
        try { return AndroidE2EAuthority.Enabled ? new PortableImportObservation() : null; }
        catch (Exception) { return null; } // Proof must not fail the user action.
    }

    private void TryForOperation(DocumentImportOperation operation, Action record)
    {
        try
        {
            lock (_sync)
            {
                if (!AndroidE2EAuthority.Enabled || !ReferenceEquals(Current(), this)
                    || !ReferenceEquals(operation.Publisher, this)
                    || operation.Id != _importOperationId || operation.Generation != AndroidE2EAuthority.Generation)
                    return;
                record();
            }
        }
        catch (Exception) { } // No diagnostic failure changes product control flow.
    }

    internal static void TryRecordPortableStage(DocumentImportOperation? operation, string stage,
        bool? result = null, IWorkspaceRuleEnvironmentReview? core = null)
    {
        operation?.Publisher.TryForOperation(operation, () =>
        {
            var publisher = operation.Publisher;
            string? outcome = core is null ? publisher._importPostRead?.CoreOutcome : core.Result.Outcome switch
            {
                WorkspaceContinuationRestoreOutcome.Available => "available",
                WorkspaceContinuationRestoreOutcome.Applied => "applied",
                WorkspaceContinuationRestoreOutcome.Recovered => "recovered",
                WorkspaceContinuationRestoreOutcome.AlreadyCurrent => "already-current",
                WorkspaceContinuationRestoreOutcome.Conflict => "conflict",
                WorkspaceContinuationRestoreOutcome.Rejected => "rejected",
                WorkspaceContinuationRestoreOutcome.Unavailable => "unavailable",
                WorkspaceContinuationRestoreOutcome.ReviewConsumed => "review-consumed",
                WorkspaceContinuationRestoreOutcome.ReviewExpired => "review-expired",
                WorkspaceContinuationRestoreOutcome.RecoveryProofMissing => "recovery-proof-missing",
                WorkspaceContinuationRestoreOutcome.Canceled => "canceled",
                _ => "unknown"
            };
            publisher._importPostRead = new(stage,
                Math.Max(0, System.Diagnostics.Stopwatch.GetTimestamp() - operation.StartedTicks), result, outcome,
                stage is "cancellation-exit" or "exception-exit" ? publisher._importPostRead?.Stage : null);
            publisher.PublishImportLocked(publisher._importStage,
                publisher._importActivationIssued, publisher._importFailureCode);
        });
    }

    public Api36ProofStatePublisher()
    {
        _directory = Path.Combine(FileSystem.AppDataDirectory, "api36-proof");
        _path = Path.Combine(FileSystem.AppDataDirectory, RelativePath);
        _temporaryPath = _path + ".tmp";
        _importPath = Path.Combine(FileSystem.AppDataDirectory, ImportRelativePath);
        _importTemporaryPath = _importPath + ".tmp";
        _build = ReadBuildIdentity();
        DeleteObservation();
        DeleteImportObservation();
    }

    public static DocumentImportOperation? TryBeginDocumentImport()
    {
        try { return Current()?.BeginDocumentImport(); }
        catch (Exception) { return null; }
    }

    public static void TryRecordDocumentPickerCallback(
        int requestCode,
        bool resultOk,
        global::Android.Net.Uri? uri)
        => Current()?.RecordDocumentPickerCallback(requestCode, resultOk, uri);

    public static void TryRecordDocumentStream(DocumentImportOperation? operation, AndroidDocument document)
        => operation?.Publisher.TryForOperation(operation, () => operation.Publisher.RecordDocumentStream(document));

    public static void TryRecordDocumentImportFailure(DocumentImportOperation? operation, string failureCode)
        => operation?.Publisher.TryForOperation(operation,
            () => operation.Publisher.RecordDocumentImportFailure(failureCode));

    public static void TryRecordDocumentWorkspace(
        string expectedPayloadSha256,
        NativeWorkspaceAuthoritySnapshot authority,
        bool activationIssued)
        => Current()?.RecordDocumentWorkspace(
            expectedPayloadSha256,
            authority,
            activationIssued);

    public static void TryRecordDocumentImportFailure(string failureCode)
        => Current()?.RecordDocumentImportFailure(failureCode);

    private static Api36ProofStatePublisher? Current()
        => IPlatformApplication.Current?.Services
            .GetService(typeof(Api36ProofStatePublisher)) as Api36ProofStatePublisher;

    public DocumentImportOperation? BeginDocumentImport()
    {
        if (!AndroidE2EAuthority.Enabled)
        {
            DeleteImportObservation();
            return null;
        }
        lock (_sync)
        {
            _importOperationId = Guid.NewGuid().ToString("D");
            var operation = new DocumentImportOperation(this, _importOperationId, AndroidE2EAuthority.Generation);
            if (PortableObservation.Value is { Operation: null } observation) observation.Operation = operation;
            _importPostRead = null;
            _importPicker = null;
            _importStream = null;
            _importWorkspace = null;
            PublishImportLocked("picker-launched", activationIssued: false, failureCode: null);
            return operation;
        }
    }

    public void RecordDocumentPickerCallback(
        int requestCode,
        bool resultOk,
        global::Android.Net.Uri? uri)
    {
        if (!AndroidE2EAuthority.Enabled
            || requestCode != DocumentIntentBroker.OpenRequestCode)
        {
            return;
        }
        lock (_sync)
        {
            RequireImportOperation();
            bool accepted = resultOk && uri is not null;
            _importPicker = new Api36ImportPickerState(
                requestCode,
                accepted ? "ok" : "cancelled",
                accepted,
                accepted ? Sha256(uri!.ToString() ?? string.Empty) : null);
            PublishImportLocked(
                accepted ? "picker-callback" : "cancelled",
                activationIssued: false,
                failureCode: null);
        }
    }

    public void RecordDocumentStream(AndroidDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        lock (_sync)
        {
            RequireImportOperation();
            if (_importPicker is not { Result: "ok", UriPresent: true })
                throw new InvalidOperationException("Import stream was observed before an accepted picker callback.");
            _importStream = new Api36ImportStreamState(
                document.DisplayName,
                document.MediaType,
                document.Content.LongLength,
                Convert.ToHexString(SHA256.HashData(document.Content)).ToLowerInvariant());
            PublishImportLocked("stream-read", activationIssued: false, failureCode: null);
        }
    }

    public void RecordDocumentWorkspace(
        string expectedPayloadSha256,
        NativeWorkspaceAuthoritySnapshot authority,
        bool activationIssued)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedPayloadSha256);
        ArgumentNullException.ThrowIfNull(authority);
        lock (_sync)
        {
            RequireImportOperation();
            if (_importStream is null)
                throw new InvalidOperationException("Import workspace was observed before its document stream.");
            _importWorkspace = new Api36ImportWorkspaceState(
                expectedPayloadSha256,
                new Api36ProofWorkspaceState(
                    authority.WorkspaceId,
                    authority.ContentRevision,
                    authority.SavedRevision,
                    authority.PayloadSha256,
                    authority.DocumentSha256,
                    null));
            PublishImportLocked(
                activationIssued ? "activation-issued" : "workspace-verified",
                activationIssued,
                failureCode: null);
        }
    }

    public void RecordDocumentImportFailure(string failureCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(failureCode);
        lock (_sync)
        {
            if (_importOperationId is null || !AndroidE2EAuthority.Enabled)
                return;
            PublishImportLocked("failed", activationIssued: false, failureCode);
        }
    }

    private void PublishImportLocked(
        string stage,
        bool activationIssued,
        string? failureCode)
    {
        string operationId = RequireImportOperation();
        _importStage = stage;
        _importActivationIssued = activationIssued;
        _importFailureCode = failureCode;
        Api36ImportProofState state = Api36ImportProofStateContract.Create(
            checked(++_importSequence),
            Environment.ProcessId,
            _processInstanceId,
            AndroidE2EAuthority.Generation,
            _build,
            operationId,
            stage,
            _importPicker,
            _importStream,
            _importWorkspace,
            activationIssued,
            failureCode,
            _importPostRead);
        WriteAtomically(
            _importPath,
            _importTemporaryPath,
            Api36ImportProofStateContract.Serialize(state));
    }

    private string RequireImportOperation()
        => _importOperationId
           ?? throw new InvalidOperationException("No API-36 document import operation is active.");

    public static void TryPublishTableWizard(
        Page page,
        RunnerSessionCoordinator coordinator,
        string shellDestination,
        Sr5TableWizardLane? lane,
        string stage,
        bool settled,
        Sr5TableWizardCheckpointReadStatus checkpointReadStatus,
        Sr5TableWizardSession? session,
        Sr5TableWizardTransactionJournal? transaction,
        string? statusCode)
    {
        ArgumentNullException.ThrowIfNull(page);
        // A cached or disappearing page may finish a read-only load after Shell has already
        // presented another destination. Its visual tree is no longer authoritative and must
        // never overwrite the proof state emitted by the actually visible page.
        if (!ReferenceEquals(Shell.Current?.CurrentPage, page))
        {
            return;
        }

        Api36ProofStatePublisher? publisher = IPlatformApplication.Current?.Services
            .GetService(typeof(Api36ProofStatePublisher)) as Api36ProofStatePublisher;
        publisher?.PublishTableWizard(
            coordinator,
            shellDestination,
            string.IsNullOrWhiteSpace(page.AutomationId) ? "unknown-page" : page.AutomationId,
            page.Navigation.NavigationStack.Count,
            lane,
            stage,
            settled,
            checkpointReadStatus,
            session,
            transaction,
            statusCode);
    }

    public void PublishTableWizard(
        RunnerSessionCoordinator coordinator,
        string shellDestination,
        string pageAutomationId,
        int navigationDepth,
        Sr5TableWizardLane? lane,
        string stage,
        bool settled,
        Sr5TableWizardCheckpointReadStatus checkpointReadStatus,
        Sr5TableWizardSession? session,
        Sr5TableWizardTransactionJournal? transaction,
        string? statusCode)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        if (!AndroidE2EAuthority.Enabled)
        {
            DeleteObservation();
            return;
        }

        NativeWorkspaceAuthoritySnapshot? authority = coordinator.DebugWorkspaceAuthority;
        Sr5TableWizardActionState? action = transaction?.Quote ?? session?.State.SelectedAction;
        Sr5TableWizardTransactionReceipt? receipt = transaction?.Receipt;
        Api36ProofWorkspaceState? workspace = authority is null
            ? null
            : new Api36ProofWorkspaceState(
                authority.WorkspaceId,
                authority.ContentRevision,
                authority.SavedRevision,
                authority.PayloadSha256,
                authority.DocumentSha256,
                session?.State.Snapshot.SnapshotDigest);
        Api36ProofTransactionState? transactionState = transaction is null && session is null
            ? null
            : new Api36ProofTransactionState(
                Token(checkpointReadStatus),
                transaction is null ? null : Token(transaction.Phase),
                transaction?.Version,
                transaction?.TransactionId.ToString("D"),
                transaction?.JournalDigest,
                action?.Identity.ActionId,
                action is null ? null : Token(action.Identity.Kind),
                action?.Identity.ActionDigest,
                transaction?.Review.WorkspaceRevision,
                receipt?.AppliedWorkspaceRevision,
                transaction?.ExpectedPostconditionDigest,
                receipt?.ObservedPostconditionDigest,
                receipt?.ReceiptDigest,
                session?.State.Resume.Restored == true,
                session?.State.CanConfirm == true,
                statusCode);
        Api36ProofSurfaceState surface = new(
            shellDestination,
            pageAutomationId,
            navigationDepth,
            lane is null ? null : Token(lane.Value),
            stage,
            settled);

        lock (_sync)
        {
            Api36ProofState state = Api36ProofStateContract.Create(
                checked(++_sequence),
                Environment.ProcessId,
                _processInstanceId,
                AndroidE2EAuthority.Generation,
                _build,
                surface,
                workspace,
                transactionState);
            WriteAtomically(_path, _temporaryPath, Api36ProofStateContract.Serialize(state));
        }
    }

    public static bool TryPublishCreationPrerequisiteAttachment(
        Page page,
        RunnerSessionCoordinator coordinator,
        string workspaceId,
        long contentRevision,
        long savedRevision,
        string rawCharacterXmlDigest,
        string snapshotDigest,
        bool prerequisiteAuthorityReady)
    {
        ArgumentNullException.ThrowIfNull(page);
        Api36ProofStatePublisher? publisher = Current();
        return publisher?.PublishCreationPrerequisiteAttachment(
            page,
            coordinator,
            workspaceId,
            contentRevision,
            savedRevision,
            rawCharacterXmlDigest,
            snapshotDigest,
            prerequisiteAuthorityReady) == true;
    }

    public bool PublishCreationPrerequisiteAttachment(
        Page page,
        RunnerSessionCoordinator coordinator,
        string workspaceId,
        long contentRevision,
        long savedRevision,
        string rawCharacterXmlDigest,
        string snapshotDigest,
        bool prerequisiteAuthorityReady)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(coordinator);

        IReadOnlyList<Page> navigationStack = page.Navigation.NavigationStack;
        NativeWorkspaceAuthoritySnapshot? authority = coordinator.DebugWorkspaceAuthority;
        bool exactAttachment = page.IsLoaded
            && page.Handler is not null
            && page.Window is not null
            && navigationStack.Count >= 2
            && ReferenceEquals(navigationStack[^1], page)
            && navigationStack.Count(candidate => ReferenceEquals(candidate, page)) == 1;
        bool exactAuthority = authority is not null
            && prerequisiteAuthorityReady
            && string.Equals(
                page.AutomationId,
                "creation-prerequisite-page",
                StringComparison.Ordinal)
            && string.Equals(
                workspaceId,
                authority.WorkspaceId,
                StringComparison.Ordinal)
            && contentRevision == authority.ContentRevision
            && savedRevision == authority.SavedRevision
            && string.Equals(
                rawCharacterXmlDigest,
                $"sha256:{authority.PayloadSha256}",
                StringComparison.Ordinal);
        if (!AndroidE2EAuthority.Enabled || !exactAttachment || !exactAuthority)
        {
            DeleteObservation();
            return false;
        }

        var surface = new Api36ProofSurfaceState(
            PhoneShellRoutes.Runner,
            page.AutomationId,
            navigationStack.Count,
            "creation-prerequisite",
            "attachment-authority-ready",
            Settled: true);
        var workspace = new Api36ProofWorkspaceState(
            authority!.WorkspaceId,
            authority.ContentRevision,
            authority.SavedRevision,
            authority.PayloadSha256,
            authority.DocumentSha256,
            snapshotDigest);

        lock (_sync)
        {
            Api36ProofState proof = Api36ProofStateContract.Create(
                checked(++_sequence),
                Environment.ProcessId,
                _processInstanceId,
                AndroidE2EAuthority.Generation,
                _build,
                surface,
                workspace,
                transaction: null);
            WriteAtomically(_path, _temporaryPath, Api36ProofStateContract.Serialize(proof));
        }
        return true;
    }

    public static void TryPublishCreationResources(
        Page page,
        RunnerSessionCoordinator coordinator,
        CharacterCreationResourcesBinding binding,
        CharacterCreationResourcesDraft? pendingDraft,
        CharacterCreationResourcesBudget budget,
        string snapshotDigest)
    {
        ArgumentNullException.ThrowIfNull(page);
        Api36ProofStatePublisher? publisher = IPlatformApplication.Current?.Services
            .GetService(typeof(Api36ProofStatePublisher)) as Api36ProofStatePublisher;
        publisher?.PublishCreationResources(
            coordinator,
            string.IsNullOrWhiteSpace(page.AutomationId) ? "unknown-page" : page.AutomationId,
            page.Navigation.NavigationStack.Count,
            binding,
            pendingDraft,
            budget,
            snapshotDigest);
    }

    public void PublishCreationResources(
        RunnerSessionCoordinator coordinator,
        string pageAutomationId,
        int navigationDepth,
        CharacterCreationResourcesBinding binding,
        CharacterCreationResourcesDraft? pendingDraft,
        CharacterCreationResourcesBudget budget,
        string snapshotDigest)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(budget);
        if (!AndroidE2EAuthority.Enabled
            || coordinator.DebugWorkspaceAuthority is not { } authority
            || !string.Equals(binding.WorkspaceId.Value, authority.WorkspaceId,
                StringComparison.Ordinal)
            || binding.ContentRevision != authority.ContentRevision
            || binding.SavedRevision != authority.SavedRevision)
        {
            DeleteObservation();
            return;
        }

        var surface = new Api36ProofSurfaceState(
            PhoneShellRoutes.Runner,
            pageAutomationId,
            navigationDepth,
            "creation-resources",
            "authority-ready",
            Settled: true);
        var workspace = new Api36ProofWorkspaceState(
            authority.WorkspaceId,
            authority.ContentRevision,
            authority.SavedRevision,
            authority.PayloadSha256,
            authority.DocumentSha256,
            snapshotDigest);
        var resources = new Api36ProofCreationResourcesState(
            pageAutomationId,
            binding.WorkspaceId.Value,
            binding.WorkspaceRevision,
            binding.ContentRevision,
            binding.SavedRevision,
            binding.AuthorityDigest,
            binding.SourceDigest,
            binding.RulesDigest,
            binding.RuntimeDigest,
            snapshotDigest,
            binding.RawCharacterXmlDigest,
            binding.AuxiliaryStateDigest,
            binding.PrerequisiteDraftRevision,
            binding.PrerequisiteDraftDigest,
            budget.PriorityNuyen,
            budget.TotalStartingNuyen,
            pendingDraft?.SelectedOptionId,
            pendingDraft?.DraftRevision,
            pendingDraft?.DraftDigest);

        lock (_sync)
        {
            Api36ProofState state = Api36ProofStateContract.Create(
                checked(++_sequence),
                Environment.ProcessId,
                _processInstanceId,
                AndroidE2EAuthority.Generation,
                _build,
                surface,
                workspace,
                transaction: null,
                creationResources: resources);
            WriteAtomically(_path, _temporaryPath, Api36ProofStateContract.Serialize(state));
        }
    }

    private void WriteAtomically(string path, string temporaryPath, byte[] payload)
    {
        Directory.CreateDirectory(_directory);
        try
        {
            using (var stream = new FileStream(
                       temporaryPath,
                       FileMode.Create,
                       FileAccess.Write,
                       FileShare.None,
                       4096,
                       FileOptions.WriteThrough))
            {
                stream.Write(payload);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    private void DeleteObservation()
    {
        lock (_sync)
        {
            if (File.Exists(_temporaryPath))
                File.Delete(_temporaryPath);
            if (File.Exists(_path))
                File.Delete(_path);
        }
    }

    private void DeleteImportObservation()
    {
        lock (_sync)
        {
            if (File.Exists(_importTemporaryPath))
                File.Delete(_importTemporaryPath);
            if (File.Exists(_importPath))
                File.Delete(_importPath);
            _importOperationId = null;
            _importPostRead = null;
            _importPicker = null;
            _importStream = null;
            _importWorkspace = null;
        }
    }

    private static string Sha256(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static Api36ProofBuildIdentity ReadBuildIdentity()
    {
        Dictionary<string, string> metadata = typeof(Api36ProofStatePublisher).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .ToDictionary(static value => value.Key, static value => value.Value ?? string.Empty,
                StringComparer.Ordinal);
        return new Api36ProofBuildIdentity(
            Required(metadata, "ChummerApi36ProofSourceCommit"),
            Required(metadata, "ChummerApi36ProofSourceTree"),
            Required(metadata, "ChummerApi36ProofGateContractSha256"),
            Required(metadata, "ChummerApi36ProofBuildId"),
            AppInfo.Current.PackageName,
            AppInfo.Current.VersionString,
            AppInfo.Current.BuildString,
            Required(metadata, "ChummerApi36ProofRuntimeIdentifier"));
    }

    private static string Required(IReadOnlyDictionary<string, string> values, string key)
        => values.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"Required API-36 proof build identity {key} is absent.");

    private static string Token<T>(T value) where T : struct, Enum
        => string.Concat(value.ToString().Select(static (character, index) =>
            index > 0 && char.IsUpper(character)
                ? $"-{char.ToLowerInvariant(character)}"
                : char.ToLowerInvariant(character).ToString()));
}
