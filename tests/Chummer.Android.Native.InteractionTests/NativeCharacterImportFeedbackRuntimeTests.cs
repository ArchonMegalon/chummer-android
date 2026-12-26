using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Api;
using Chummer.Contracts.Rulesets;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;

internal static partial class AfterRunAuthorityHarness
{
    private sealed class ImportFeedbackDocument(byte[] bytes) : IAndroidDocumentService
    {
        public byte[] Bytes { get; set; } = bytes;
        public string DisplayName { get; set; } = "synthetic.chum5";
        public string MediaType { get; set; } = "application/xml";
        public Func<CancellationToken, Task>? BeforeReturn { get; set; }
        public CancellationToken PickerToken { get; private set; }
        public byte[]? ReturnedBytes { get; set; }
        public bool UseStreamReader { get; set; }
        public bool CaptureExport { get; set; }
        public string ExpectedExportMediaType { get; set; } = "application/json";
        public byte[]? SavedBytes { get; set; }
        public bool RejectPickerOpen { get; set; }
        public int OpenCalls { get; private set; }

        public async Task<AndroidDocument?> OpenAsync(CancellationToken ct)
        {
            OpenCalls++;
            Require(!RejectPickerOpen, "Retained reopen must not open a picker or import another copy.");
            PickerToken = ct;
            if (BeforeReturn is not null) await BeforeReturn(ct);
            // Deliberately model a platform picker returning after cancellation.
            if (UseStreamReader)
            {
                using var source = new ImportStreamProbe(Bytes);
                ReturnedBytes = await AndroidCharacterDocumentReader.ReadAsync(source, ct);
            }
            else ReturnedBytes = Bytes.ToArray();
            return new(DisplayName, "content://synthetic/new-copy", MediaType, ReturnedBytes);
        }
        public Task<bool> SaveAsAsync(string name, string type, Stream stream, CancellationToken ct)
            => throw new NotSupportedException();
        public async Task<bool> SaveAsAsync(string name, string type, Stream stream, Func<bool> isCurrent, CancellationToken ct)
        {
            Require(CaptureExport && isCurrent() && type == ExpectedExportMediaType,
                "Only a current export in its actual stored format may be captured.");
            using var saved = new MemoryStream();
            await stream.CopyToAsync(saved, ct);
            Require(isCurrent(), "Export context changed before capture completed.");
            SavedBytes = saved.ToArray();
            return true;
        }
    }

    private sealed class UnavailableImportOverview(bool cancelled = false) : IWorkspaceOverviewLoader
    {
        public Task<WorkspaceOverviewLoadResult> LoadAsync(IChummerClient client, CharacterWorkspaceId id, CancellationToken ct)
            => cancelled ? throw new OperationCanceledException(ct)
                : throw new IOException("PRIVATE-SENTINEL content://private/character.xml <private-data/>");
    }

    internal static async Task RunNativeImportFeedback10865Async(string[] args)
    {
        string mode = args[0], content = args[1], directory = args[2], input = args[3], output = args[4];
        if (mode == "stream-boundaries")
        {
            await RunNativeDocumentStreamBoundariesAsync(output);
            return;
        }
        if (mode == "picker-retained-reopen")
        {
            // In this mode input is the private baseline, never a character file.
            await RunNativePickerRetainedReopenAsync(content, directory, input, output);
            return;
        }
        bool jsonBundle = mode.StartsWith("json-", StringComparison.Ordinal);
        if (jsonBundle) mode = mode[5..];
        bool throughStream = mode.StartsWith("stream-", StringComparison.Ordinal);
        if (throughStream) mode = mode[7..];
        Require(mode is "reopen" or "edition-valid-reopen" || !Directory.Exists(directory), "Use a fresh synthetic workspace for each import case.");
        using var account = new ActualAccountFixture();
        await account.Owner.InitializeAsync();
        byte[] bytes = mode == "invalid" && !jsonBundle ? Encoding.UTF8.GetBytes("<not-character/>") : File.ReadAllBytes(input);
        string originalNativePayload = AndroidCharacterDocumentReader.Decode(bytes);
        string expectedNativePayload = originalNativePayload;
        var picker = new ImportFeedbackDocument(bytes) { UseStreamReader = throughStream };
        await using var rt = new NativeRewardRuntime(content, linkedOwners: account.Owner, accountService: account.Account,
            outputDocuments: picker, retainedStateDirectory: directory,
            localRosterMetadata: true, retainedRuleSources: true, productionCreationOverview: true);
        if (jsonBundle)
        {
            if (mode == "oversize")
            {
                // JSON escapes '<' even inside native XML comments. Keep the
                // source codec-valid and small while exercising real export expansion.
                var expanded = XElement.Parse(expectedNativePayload, LoadOptions.PreserveWhitespace);
                expanded.AddFirst(new XComment(new string('<', AndroidCharacterDocumentReader.MaxDocumentBytes / 4)));
                expectedNativePayload = expanded.ToString(SaveOptions.DisableFormatting);
                Require(Encoding.UTF8.GetByteCount(expectedNativePayload) <= AndroidCharacterDocumentReader.MaxDocumentBytes,
                    "The native XML alternative must still fit the normal phone picker.");
            }
            picker.Bytes = CreateNativeJsonImportFixture(rt.Services, expectedNativePayload, mode);
            if (mode == "oversize")
                Require(picker.Bytes.Length > AndroidCharacterDocumentReader.MaxDocumentBytes,
                    "The real JSON export must exceed the outer transport limit.");
            if (mode is "edition-valid" or "edition-valid-reopen")
                expectedNativePayload = JsonNode.Parse(picker.Bytes)![nameof(DataExportBundle.NativeWorkspace)]!
                    [nameof(WorkspacePayloadEnvelope.Payload)]!.GetValue<string>();
            picker.DisplayName = mode == "runner" ? "synthetic.chummer-runner" : "synthetic.json";
            picker.MediaType = "application/json";
        }
        else if (mode == "oversize") picker.Bytes = new byte[AndroidCharacterDocumentReader.MaxDocumentBytes + 1];
        else if (mode == "empty") picker.Bytes = [];
        else if (mode == "malformed-xml") picker.Bytes = Encoding.UTF8.GetBytes("<character><PRIVATE-SENTINEL>");
        else if (mode == "invalid-utf8") picker.Bytes = [0x3c, 0xff, 0x3e];
        else if (mode == "projection") picker.Bytes = Encoding.UTF8.GetBytes("{\"Summary\":null}");
        if (mode == "unreadable")
            picker.BeforeReturn = _ => throw new IOException("PRIVATE-SENTINEL content://private/character.xml <private-data/>");
        await rt.Coordinator.InitializeAsync();
        await AccountStartupTask(rt.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        Require(!AndroidE2EAuthority.Enabled, "Import checks must retain normal owner and XML authority gates.");
        if (mode is "reopen" or "edition-valid-reopen")
        {
            var retained = rt.Coordinator.State.OpenWorkspaces.Single();
            var opened = await rt.Coordinator.SwitchWorkspaceAsync(retained);
            var read = await rt.Client.GetWorkspaceAsync(retained.Id, default);
            Require(opened is not null && read.Success
                && read.Value!.Document.Content == expectedNativePayload
                && read.Value.Document.Format == WorkspaceDocumentFormat.NativeXml,
                "Cold process must open the retained copy with complete original XML, without another import.");
            File.WriteAllText(output, JsonSerializer.Serialize(new { mode = args[0], passed = true, activated = true, rows = 1,
                payloadPreserved = true, savedXmlDiffersFromOriginalInput = read.Value!.Document.Content != originalNativePayload }));
            return;
        }
        Require(rt.Coordinator.State.OpenWorkspaces.Count == 0, "Unexpected initial workspace.");

        if (mode.StartsWith("picker-", StringComparison.Ordinal)
            || mode.StartsWith("token-cancel", StringComparison.Ordinal) || mode.StartsWith("lifetime-cancel", StringComparison.Ordinal))
        {
            await RunNativePickerInterruptionAsync(rt, account, picker, mode, args[0], output);
            return;
        }

        WorkspaceImportFailure? failure = null;
        rt.Presenter.StateChanged += (_, _) => failure ??= rt.Presenter.State.ImportFailure;
        object lifecycle = typeof(CharacterOverviewPresenter).GetField("_workspaceOverviewLifecycleCoordinator", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(rt.Presenter)!;
        var store = (FileWorkspaceStore)rt.Services.GetRequiredService<IWorkspaceStore>();
        FieldInfo root = typeof(FileWorkspaceStore).GetField("_stateDirectory", BindingFlags.Instance | BindingFlags.NonPublic)!;
        string originalRoot = (string)root.GetValue(store)!;
        if (mode == "storage")
        {
            string blocked = Path.Combine(directory, "blocked-store");
            File.WriteAllText(blocked, "synthetic storage obstruction");
            root.SetValue(store, blocked);
        }
        if (mode is "activation" or "cancelled")
            lifecycle.GetType().GetField("_workspaceOverviewLoader", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(lifecycle, new UnavailableImportOverview(mode == "cancelled"));

        if (mode == "conflict")
        {
            Require(await rt.Coordinator.OpenLocalAsync() is not null, "Initial setup import failed.");
            CharacterOverviewState state = rt.Presenter.State;
            var conflict = new WorkspaceConflictState("save", state.ContentRevision, state.ContentRevision, "Synthetic modeled conflict");
            var rows = state.Session.OpenWorkspaces.Select(w => w with { ConflictState = conflict }).ToArray();
            typeof(CharacterOverviewPresenter).GetProperty(nameof(CharacterOverviewPresenter.State))!
                .SetValue(rt.Presenter, state with { Session = state.Session with { OpenWorkspaces = rows }, OpenWorkspaces = rows });
        }

        NativeWorkspaceActivationReceipt? activation;
        if (mode == "owner")
        {
            var gate = ImportFeedbackCredentialGate(account);
            await gate.WaitAsync();
            var pending = rt.Coordinator.OpenLocalAsync();
            try
            {
                await Task.Delay(300);
                Require(!pending.IsCompleted, "Import must wait for the credential writer.");
                ReplaceImportFeedbackOwnerUnderExclusion(account);
            }
            finally { gate.Release(); }
            activation = await pending.WaitAsync(TimeSpan.FromSeconds(45));
        }
        else activation = await rt.Coordinator.OpenLocalAsync().WaitAsync(TimeSpan.FromSeconds(45));
        root.SetValue(store, originalRoot);
        var retainedRows = await rt.Client.ListWorkspacesAsync(default);
        int rowCount = retainedRows.Count;
        bool? savedXmlDiffersFromOriginalInput = null;
        if (rowCount == 1)
        {
            var read = await rt.Client.GetWorkspaceAsync(retainedRows.Single().Id, default);
            Require(read.Success && read.Value!.Document.Content == expectedNativePayload
                && read.Value.Document.Format == WorkspaceDocumentFormat.NativeXml,
                "Every retained copy must preserve the complete original XML.");
            savedXmlDiffersFromOriginalInput = read.Value!.Document.Content != originalNativePayload;
        }
        string notice = rt.Coordinator.Notice ?? "";
        File.WriteAllText(output + ".observed.json", JsonSerializer.Serialize(new {
            mode = args[0], rows = rowCount, activated = activation is not null,
            reasonCode = failure?.ReasonCode, presenterStillHasError = rt.Presenter.State.Error is not null,
            presenterStillHasFailure = rt.Presenter.State.ImportFailure is not null,
            noticeReasonCode = System.Text.RegularExpressions.Regex.Match(notice, @"import-[a-z-]+").Value,
            privateNoticeHasReason = ((string?)typeof(RunnerSessionCoordinator).GetField("_notice", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(rt.Coordinator))?.Contains(failure?.ReasonCode ?? "no-failure", StringComparison.Ordinal),
            noticeHasReasonCode = failure is not null && notice.Contains(failure.ReasonCode, StringComparison.Ordinal)
        }));
        Require(!notice.Contains("PRIVATE-SENTINEL", StringComparison.Ordinal)
            && !notice.Contains("content://", StringComparison.Ordinal)
            && !notice.Contains("<private-data", StringComparison.Ordinal), "Import feedback leaked exception data.");
        if (mode is "success" or "edition-valid")
            Require(activation is not null && rowCount == 1 && failure is null, "Normal import must activate exactly one copy.");
        else if (mode is "oversize" or "unreadable")
        {
            string reason = mode == "oversize" ? "import-file-too-large" : "import-file-unreadable";
            Require(activation is null && rowCount == 0 && failure is null
                && notice.Contains(reason, StringComparison.Ordinal)
                && notice.Contains("No local copy was created", StringComparison.Ordinal),
                "A picker/read failure must be safe, specific and must not invoke Core import.");
            Require(mode == "oversize"
                ? notice.Contains("8 MiB", StringComparison.Ordinal) && notice.Contains("native XML", StringComparison.Ordinal)
                : notice.Contains("offline", StringComparison.Ordinal) && notice.Contains("Files", StringComparison.Ordinal),
                "A file transport failure needs an actionable recovery path.");
            if (jsonBundle && mode == "oversize")
                await VerifyOversizeJsonNativeRoundTripAsync(rt, picker, expectedNativePayload);
        }
        else if (!jsonBundle && (mode is "empty" or "malformed-xml" or "invalid-utf8" or "projection"))
        {
            Require(activation is null && rowCount == 0 && failure is null
                && notice.Contains("import-file-invalid-document", StringComparison.Ordinal)
                && notice.Contains("No local copy was created", StringComparison.Ordinal),
                "Invalid local files must be rejected before admission with safe recovery feedback.");
        }
        else if (jsonBundle && mode is "malformed" or "projection" or "array" or "null-envelope"
            or "missing-ruleset" or "empty-payload" or "wrong-type" or "invalid-utf8" or "invalid-unicode")
        {
            Require(activation is null && rowCount == 0 && failure is null,
                "Invalid JSON transport or a projection-only export must be declined before creating a workspace.");
            Require(notice.Contains("import-file-invalid-document", StringComparison.Ordinal)
                && notice.Contains("No local copy was created", StringComparison.Ordinal),
                "Pre-import rejection must explain safely that no copy was created.");
        }
        else if (jsonBundle && mode == "runner")
        {
            Require(activation is null && rowCount == 0 && failure is null
                && notice.Contains("Import portable runner (.chummer-runner)", StringComparison.Ordinal),
                "The ordinary picker must send runner archives to the separate review flow.");
        }
        else
        {
            Require(activation is null, "A failed/guarded import must never issue an activation receipt.");
            Require(rowCount == (mode is "activation" or "cancelled" or "conflict" ? 1 : 0), "Import copied or discarded a workspace unexpectedly.");
            if (mode == "conflict")
                Require(failure is null && notice.Contains("conflict", StringComparison.OrdinalIgnoreCase), "Preserve the modeled conflict notice.");
            else
            {
                string expected = mode switch
                {
                    "storage" => "import-store-storage-unavailable",
                    "activation" => "import-activation-storage-unavailable",
                    "cancelled" => "import-activation-cancelled",
                    "owner" => "import-store-owner-unavailable",
                    "invalid" => "import-store-invalid-document",
                    "duplicate" or "duplicate-envelope" or "schema" or "schema-type" or "edition"
                        or "edition-alternate" or "edition-conflict" or "unknown-field"
                        => "import-store-invalid-document",
                    _ => throw new InvalidOperationException("Unknown synthetic case.")
                };
                Require(failure?.ReasonCode == expected, "Wrong safe import reason code.");
                if (mode == "owner")
                    Require(!notice.Contains(expected, StringComparison.Ordinal), "An old owner's import failure must not reach the replacement owner.");
                else
                    Require(notice.Contains(expected, StringComparison.Ordinal), "Normal-build Home must retain the safe reason code after shell synchronization.");
                Require(failure!.LocalCopyCreated == (mode is "activation" or "cancelled"), "Created-copy recovery guidance was incorrect.");
                if (mode == "activation") Require(notice.Contains("instead of importing it again", StringComparison.Ordinal), "Do not encourage a duplicate import after commit.");
            }
        }
        Require(picker.ReturnedBytes is null || picker.ReturnedBytes.All(value => value == 0),
            "The coordinator must clear imported bytes on success and failure.");
        File.WriteAllText(output, JsonSerializer.Serialize(new { mode = args[0], passed = true, activated = activation is not null,
            rows = rowCount, reasonCode = failure?.ReasonCode, localCopyCreated = failure?.LocalCopyCreated,
            savedXmlDiffersFromOriginalInput }));
    }

    private static async Task VerifyOversizeJsonNativeRoundTripAsync(NativeRewardRuntime rt,
        ImportFeedbackDocument picker, string nativePayload)
    {
        picker.Bytes = Encoding.UTF8.GetBytes(nativePayload);
        picker.DisplayName = "synthetic.chum5";
        picker.MediaType = "application/xml";
        picker.UseStreamReader = true;
        Require(await rt.Coordinator.OpenLocalAsync() is not null,
            "The native XML alternative must import through the same bounded stream reader.");
        var rows = await rt.Client.ListWorkspacesAsync(default);
        Require(rows.Count == 1, "The rejected JSON must not leave a duplicate copy.");
        var read = await rt.Client.GetWorkspaceAsync(rows.Single().Id, default);
        Require(read.Success && read.Value!.Document.Format == WorkspaceDocumentFormat.NativeXml
            && read.Value.Document.Content == nativePayload, "The native XML fallback changed the original character.");

        // The visible original-file option uses the existing bound download
        // path, and must preserve native XML without turning a projection into XML.
        picker.CaptureExport = true;
        await CaptureOutputAsync(() => rt.Coordinator.DownloadOriginalCharacterAsync(), "application/xml", largeJson: false);
        using (var source = new ImportStreamProbe(picker.SavedBytes!))
            Require(AndroidCharacterDocumentReader.Decode(await AndroidCharacterDocumentReader.ReadAsync(source, default)) == nativePayload,
                "The actual native XML download must fit and preserve the character through the Android reader.");

        // A valid large JSON export remains saveable, with precise phone guidance.
        await CaptureOutputAsync(() => rt.Coordinator.ExportAsync(), "application/json", largeJson: true);
        var exportReceipt = rt.Coordinator.State.PendingExport;
        Require(picker.SavedBytes!.Length > AndroidCharacterDocumentReader.MaxDocumentBytes
            && exportReceipt is not null
            && picker.SavedBytes.AsSpan().SequenceEqual(Convert.FromBase64String(exportReceipt.ContentBase64)),
            "Keep the complete production JSON export even when the phone cannot re-import it.");
        Require(JsonNode.Parse(picker.SavedBytes)![nameof(DataExportBundle.NativeWorkspace)]!
            [nameof(WorkspacePayloadEnvelope.Payload)]!.GetValue<string>() == nativePayload,
            "The preserved JSON export must still contain the original native payload.");
        Require(rt.Coordinator.Notice!.Contains("native XML", StringComparison.Ordinal),
            "The completed oversized export must explain the native XML alternative.");

        async Task CaptureOutputAsync(Func<Task> action, string mediaType, bool largeJson)
        {
            picker.ExpectedExportMediaType = mediaType;
            picker.SavedBytes = null;
            var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Observe(object? sender, EventArgs args)
            {
                string notice = rt.Coordinator.Notice ?? "";
                if (picker.SavedBytes is not null && notice.StartsWith("Saved ", StringComparison.Ordinal)
                    && notice.Contains("This JSON exceeds the 8 MiB", StringComparison.Ordinal) == largeJson)
                    completed.TrySetResult();
            }
            rt.Coordinator.Changed += Observe;
            try
            {
                await action();
                Observe(null, EventArgs.Empty);
                await completed.Task.WaitAsync(TimeSpan.FromSeconds(30));
            }
            finally { rt.Coordinator.Changed -= Observe; }
        }
    }

    // Non-seekable, chunked input; deliberately ignore the token to model a
    // provider that completes its current read after cancellation.
    private sealed class ImportStreamProbe(byte[] bytes, int chunkSize = 4093) : MemoryStream(bytes, writable: false)
    {
        internal int ReadCalls { get; private set; }
        internal int BytesRead { get; private set; }
        internal int LastRequestedCount { get; private set; }
        internal Action<int>? AfterRead { get; set; }
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ReadCalls++;
            LastRequestedCount = buffer.Length;
            int read = base.Read(buffer.Span[..Math.Min(chunkSize, buffer.Length)]);
            BytesRead += read;
            AfterRead?.Invoke(read);
            return ValueTask.FromResult(read);
        }
    }

    private static async Task RunNativeDocumentStreamBoundariesAsync(string output)
    {
        int limit = AndroidCharacterDocumentReader.MaxDocumentBytes;
        foreach (bool xml in new[] { true, false })
        {
            string start = xml ? "<character><!--" : "{\"padding\":\"";
            string end = xml ? "--></character>" : "\"}";
            byte[] exact = Encoding.UTF8.GetBytes(start + new string('x', limit - start.Length - end.Length) + end);
            using var source = new ImportStreamProbe(exact);
            byte[] read = await AndroidCharacterDocumentReader.ReadAsync(source, default);
            Require(read.Length == limit && read.AsSpan().SequenceEqual(exact)
                && source.LastRequestedCount == 1 && source.CanRead,
                "Exactly 8 MiB must survive chunked reads with a one-byte EOF probe; the caller owns the stream.");
            string decoded = AndroidCharacterDocumentReader.Decode(read);
            Require(decoded.StartsWith(xml ? "<" : "{", StringComparison.Ordinal),
                "The transport reader must preserve XML versus JSON format detection.");

            byte[] excessive = new byte[limit + 1];
            exact.CopyTo(excessive, 0);
            excessive[^1] = (byte)' ';
            using var oversized = new ImportStreamProbe(excessive);
            await ExpectReadFailureAsync<AndroidCharacterDocumentTooLargeException>(oversized, default);
            Require(oversized.BytesRead == limit + 1 && oversized.LastRequestedCount == 1 && oversized.CanRead,
                "Reject one byte beyond 8 MiB without consuming a further provider chunk or closing its stream.");
            try
            {
                AndroidCharacterDocumentReader.Decode(excessive);
                throw new InvalidOperationException("Direct callers bypassed the outer byte limit.");
            }
            catch (AndroidCharacterDocumentTooLargeException) { }
        }

        using (var cancellation = new CancellationTokenSource())
        using (var source = new ImportStreamProbe([1]))
        {
            cancellation.Cancel();
            await ExpectReadFailureAsync<OperationCanceledException>(source, cancellation.Token);
            Require(source.ReadCalls == 0, "Pre-cancellation must not read any provider bytes.");
        }
        foreach (bool atEof in new[] { false, true })
        {
            using var cancellation = new CancellationTokenSource();
            using var source = new ImportStreamProbe([1, 2, 3]);
            source.AfterRead = count => { if (!atEof || count == 0) cancellation.Cancel(); };
            await ExpectReadFailureAsync<OperationCanceledException>(source, cancellation.Token);
            Require(source.ReadCalls == (atEof ? 2 : 1), "Cancellation after a read must not return bytes or continue reading.");
        }
        using (var cancellation = new CancellationTokenSource())
        using (var source = new ImportStreamProbe(new byte[limit + 1]))
        {
            source.AfterRead = _ => { if (source.BytesRead > limit) cancellation.Cancel(); };
            await ExpectReadFailureAsync<OperationCanceledException>(source, cancellation.Token);
        }

        string xmlText = "<?xml version=\"1.0\" encoding=\"utf-16\"?><character/>";
        byte[] unicodeXml = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(xmlText)).ToArray();
        using (var source = new ImportStreamProbe(unicodeXml, 1))
            Require(AndroidCharacterDocumentReader.Decode(await AndroidCharacterDocumentReader.ReadAsync(source, default)) == xmlText,
                "Split UTF-16 BOMs and code units must preserve native XML text.");

        string jsonText = "{\"NativeWorkspace\":{\"RulesetId\":\"sr5\",\"Payload\":\"<character/>\"}}";
        byte[] unicodeJson = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(jsonText)).ToArray();
        using (var source = new ImportStreamProbe(unicodeJson, 1))
        {
            byte[] read = await AndroidCharacterDocumentReader.ReadAsync(source, default);
            Require(AndroidCharacterDocumentReader.Decode(read) == jsonText, "UTF-8 BOM JSON must remain JSON.");
            object?[] arguments = [read, CancellationToken.None, null];
            var imported = (WorkspaceImportDocument)typeof(RunnerSessionCoordinator)
                .GetMethod("ReadLocalImportDocument", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, arguments)!;
            Require(imported.Format == WorkspaceDocumentFormat.Json, "The actual import router must not label JSON as native XML.");
        }
        using (var source = new ImportStreamProbe([0x3c, 0xff, 0x3e], 1))
        {
            byte[] read = await AndroidCharacterDocumentReader.ReadAsync(source, default);
            try
            {
                AndroidCharacterDocumentReader.Decode(read);
                throw new InvalidOperationException("Malformed UTF-8 was silently repaired.");
            }
            catch (DecoderFallbackException) { }
        }
        File.WriteAllText(output, JsonSerializer.Serialize(new { mode = "stream-boundaries", passed = true, maximumBytes = limit }));

        static async Task ExpectReadFailureAsync<T>(Stream source, CancellationToken ct) where T : Exception
        {
            try { await AndroidCharacterDocumentReader.ReadAsync(source, ct); }
            catch (T) { return; }
            throw new InvalidOperationException($"Expected {typeof(T).Name} from the shared Android reader.");
        }
    }

    private static async Task RunNativePickerInterruptionAsync(NativeRewardRuntime rt, ActualAccountFixture account,
        ImportFeedbackDocument picker, string mode, string reportedMode, string output)
    {
        string? ending = new[] { "-malformed", "-read-error", "-too-large" }
            .FirstOrDefault(suffix => mode.EndsWith(suffix, StringComparison.Ordinal));
        string scenario = ending is null ? mode : mode[..^ending.Length];
        if (scenario is "picker-active" or "picker-revision")
        {
            Require(await rt.Coordinator.OpenLocalAsync() is not null, "The picker race needs a real active runner.");
            await rt.Presenter.SaveAsync(default);
            Require(!rt.Coordinator.State.IsDirty, "Save the setup runner before opening another picker.");
        }
        var firstWorkspace = rt.Coordinator.State.WorkspaceId;
        if (scenario == "picker-active")
        {
            Require(await rt.Coordinator.OpenLocalAsync() is not null, "The active-runner race needs a second real copy.");
            await rt.Presenter.SaveAsync(default);
            Require(!rt.Coordinator.State.IsDirty, "Save the second setup runner before switching back.");
        }

        if (mode.EndsWith("-malformed", StringComparison.Ordinal))
            picker.Bytes = Encoding.UTF8.GetBytes("{\"PRIVATE-SENTINEL content://private/character.json\":");
        picker.ReturnedBytes = null;
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        picker.BeforeReturn = async _ =>
        {
            entered.TrySetResult(true);
            await release.Task;
            if (ending == "-read-error")
                throw new IOException("PRIVATE-SENTINEL content://private/character.xml <private-data/>");
            if (ending == "-too-large")
                throw new AndroidCharacterDocumentTooLargeException();
        };
        using var cancellation = new CancellationTokenSource();
        var pickerOwner = account.Owner.Capture();
        var pending = rt.Coordinator.OpenLocalAsync(cancellation.Token);
        CharacterOverviewState expectedState;
        string before;
        PickerRetainedBaseline? retainedBaseline = null;
        var noticeField = typeof(RunnerSessionCoordinator).GetField("_notice", BindingFlags.Instance | BindingFlags.NonPublic)!;
        const string retainedNotice = "Current context notice";
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Require(!pending.IsCompleted && picker.PickerToken.CanBeCanceled, "The import must wait in a cancellable picker.");
            if (mode.StartsWith("token-cancel", StringComparison.Ordinal)) cancellation.Cancel();
            else if (scenario == "lifetime-cancel") rt.Coordinator.Dispose();
            else if (mode.StartsWith("picker-owner", StringComparison.Ordinal))
            {
                var credentials = ImportFeedbackCredentialGate(account);
                Require(await credentials.WaitAsync(TimeSpan.FromSeconds(10)),
                    "The picker owner transition must acquire the real credential exclusion.");
                try { ReplaceImportFeedbackOwnerUnderExclusion(account); }
                finally { credentials.Release(); }
                bool admitted = account.Owner.TryAcquireForImport(pickerOwner, default, out var retiredLease);
                using (retiredLease)
                    Require(!admitted, "The pre-picker owner must remain retired after credential exclusion is released.");
            }
            else if (scenario == "picker-active")
            {
                var previous = rt.Coordinator.State.WorkspaceId;
                await rt.Presenter.SwitchWorkspaceAsync(firstWorkspace!.Value, default);
                Require(rt.Coordinator.State.WorkspaceId == firstWorkspace && firstWorkspace != previous,
                    "Switch the active runner while the picker is suspended.");
            }
            else if (scenario == "picker-revision")
            {
                long revision = rt.Coordinator.State.ContentRevision;
                await rt.Presenter.UpdateMetadataAsync(new UpdateWorkspaceMetadata("Picker revision probe", "PROBE", "Synthetic edit"), default);
                Require(rt.Coordinator.State.WorkspaceId == firstWorkspace && rt.Coordinator.State.ContentRevision > revision,
                    "Advance the real active runner revision while the picker is suspended.");
            }
            else throw new InvalidOperationException("Unknown picker interruption case.");

            expectedState = rt.Coordinator.State;
            before = await SnapshotAsync();
            if (scenario is "picker-active" or "picker-revision")
            {
                var retained = await CapturePickerRetainedWorkspacesAsync(rt);
                var active = retained.Single(row => row.Id == expectedState.WorkspaceId!.Value.Value);
                Require(retained.Length == (scenario == "picker-active" ? 2 : 1)
                    && expectedState.Session.ActiveWorkspaceId == expectedState.WorkspaceId
                    && active.ContentRevision == expectedState.ContentRevision
                    && active.SavedRevision == expectedState.SavedRevision,
                    "Capture the exact current runner and all stored copies while the picker is suspended.");
                retainedBaseline = new(1, reportedMode, scenario, active.Id,
                    expectedState.ContentRevision, expectedState.SavedRevision, retained);
                // This expectation predates the late result. Never derive it
                // from the directory in the verifying process or update it later.
                RequirePickerBaselineOutsideState(output + ".picker-retained-baseline.private.json", rt.StateDirectory);
            }
            noticeField.SetValue(rt.Coordinator, retainedNotice);
        }
        finally { release.TrySetResult(true); }

        bool cancelled = false;
        NativeWorkspaceActivationReceipt? activation = null;
        try { activation = await pending.WaitAsync(TimeSpan.FromSeconds(45)); }
        catch (OperationCanceledException) when (picker.PickerToken.IsCancellationRequested) { cancelled = true; }
        bool expectedCancellation = mode.StartsWith("token-cancel", StringComparison.Ordinal) || scenario == "lifetime-cancel";
        Require(cancelled == expectedCancellation && activation is null,
            "Cancellation must propagate; a stale picker must return without activation.");
        Require(await SnapshotAsync() == before, "A cancelled or stale picker must not create, replace or discard any stored runner.");
        CharacterOverviewState actual = rt.Coordinator.State;
        Require(actual.WorkspaceId == expectedState.WorkspaceId
            && actual.Session.ActiveWorkspaceId == expectedState.Session.ActiveWorkspaceId
            && actual.DisplayOwnerContext == expectedState.DisplayOwnerContext
            && actual.Session.OwnerContext == expectedState.Session.OwnerContext
            && actual.ContentRevision == expectedState.ContentRevision && actual.SavedRevision == expectedState.SavedRevision,
            "The late picker must preserve the current runner and its revisions.");
        Require((string?)noticeField.GetValue(rt.Coordinator) == retainedNotice && actual.ImportFailure is null,
            "A cancelled or stale picker must not publish success or invalid-document feedback into the current context.");
        string visibleFeedback = (rt.Coordinator.Notice ?? "") + (actual.Error ?? "");
        Require(!visibleFeedback.Contains("PRIVATE-SENTINEL", StringComparison.Ordinal)
            && !visibleFeedback.Contains("content://", StringComparison.Ordinal)
            && !visibleFeedback.Contains("<private-data", StringComparison.Ordinal),
            "The late picker must not expose private provider or document data.");
        if (scenario == "picker-owner")
            Require(account.Owner.Capture().IsValid && account.Owner.Capture() != pickerOwner
                && actual.WorkspaceId is null && actual.Session.ActiveWorkspaceId is null
                && actual.OpenWorkspaces.Count == 0
                && actual.DisplayOwnerContext != pickerOwner && actual.Session.OwnerContext != pickerOwner
                && account.Requests == 0,
                "Owner loss must hide the old session and keep the replacement generation current.");
        if (retainedBaseline is not null)
            await RequirePickerRetainedWorkspacesAsync(rt, retainedBaseline);
        if (ending is "-read-error" or "-too-large")
            Require(picker.ReturnedBytes is null, "A failing stream must not return partial bytes.");
        else
            Require(picker.ReturnedBytes is { Length: > 0 } returned && returned.All(value => value == 0),
                "Clear returned picker bytes even when cancellation or context changes reject the document.");
        if (retainedBaseline is not null)
            WritePickerRetainedBaseline(output + ".picker-retained-baseline.private.json", rt.StateDirectory, retainedBaseline);
        File.WriteAllText(output, JsonSerializer.Serialize(new { mode = reportedMode, passed = true, activated = false,
            cancelled, rows = (await rt.Client.ListWorkspacesAsync(default)).Count, storedRunnersUnchanged = true, noticeUnchanged = true,
            retainedBaselineCreated = retainedBaseline is not null }));

        async Task<string> SnapshotAsync()
        {
            var rows = await rt.Client.ListWorkspacesAsync(default);
            var saved = new List<string>();
            foreach (var row in rows.OrderBy(row => row.Id.Value, StringComparer.Ordinal))
            {
                var read = await rt.Client.GetWorkspaceAsync(row.Id, default);
                Require(read.Success, "Each retained runner must remain readable.");
                saved.Add(JsonSerializer.Serialize(read.Value));
            }
            return JsonSerializer.Serialize(saved);
        }
    }

    private static SemaphoreSlim ImportFeedbackCredentialGate(ActualAccountFixture account)
        => (SemaphoreSlim)typeof(AndroidAccountLinkService)
            .GetField("_credentialCommitGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(account.Account)!;

    // Called only while this fixture's actual account credential writer is
    // excluded. Exercise local -> unavailable -> new local generation, not a
    // fake accessor, presenter stamp rewrite or proof-authority bypass.
    private static void ReplaceImportFeedbackOwnerUnderExclusion(ActualAccountFixture account)
    {
        var previous = account.Owner.Capture();
        Require(ImportFeedbackCredentialGate(account).CurrentCount == 0 && previous.IsValid,
            "The real owner transition requires credential exclusion and a live initial owner.");
        account.Account.OwnerAuthority.Invalidate();
        Require(!account.Owner.Capture().IsValid, "Invalidation must actually remove owner authority.");
        account.Account.OwnerAuthority.PublishLocal();
        var replacement = account.Owner.Capture();
        Require(replacement.IsValid && replacement != previous && replacement.Owner == previous.Owner,
            "Republishing the local owner must issue a new generation, even for the same owner scope.");
    }

    private sealed record PickerRetainedWorkspace(string Id, long ContentRevision, long SavedRevision,
        WorkspaceDocumentFormat Format, string ContentSha256, string SnapshotSha256);

    private sealed record PickerRetainedBaseline(int SchemaVersion, string SourceMode, string Scenario,
        string ActiveWorkspaceId, long ContentRevision, long SavedRevision, PickerRetainedWorkspace[] Workspaces);

    private static async Task<PickerRetainedWorkspace[]> CapturePickerRetainedWorkspacesAsync(NativeRewardRuntime rt)
    {
        var rows = await rt.Client.ListWorkspacesAsync(default);
        var retained = new List<PickerRetainedWorkspace>();
        foreach (var row in rows.OrderBy(row => row.Id.Value, StringComparer.Ordinal))
        {
            var read = await rt.Client.GetWorkspaceAsync(row.Id, default);
            Require(read.Success && read.Value is not null, "Each retained runner must remain readable.");
            var saved = read.Value!;
            retained.Add(new(row.Id.Value, saved.ContentRevision, saved.SavedRevision, saved.Document.Format,
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(saved.Document.Content))),
                Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(saved)))));
        }
        return retained.ToArray();
    }

    private static async Task RequirePickerRetainedWorkspacesAsync(NativeRewardRuntime rt, PickerRetainedBaseline baseline)
        => Require((await CapturePickerRetainedWorkspacesAsync(rt)).SequenceEqual(baseline.Workspaces),
            "Retained runners must match the suspended-picker baseline exactly: ids, revisions, format and content; no extra copy.");

    private static void RequirePickerBaselineOutsideState(string path, string directory)
    {
        string relative = Path.GetRelativePath(Path.GetFullPath(directory), Path.GetFullPath(path));
        Require(Path.IsPathRooted(relative) || relative == ".."
            || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal),
            "The trusted test baseline must be outside the retained application directory.");
    }

    private static void WritePickerRetainedBaseline(string path, string directory, PickerRetainedBaseline baseline)
    {
        RequirePickerBaselineOutsideState(path, directory);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var stream = new FileStream(path, options);
        JsonSerializer.Serialize(stream, baseline);
    }

    private static async Task RunNativePickerRetainedReopenAsync(string content, string directory, string input, string output)
    {
        Require(Directory.Exists(directory), "Retained reopen requires the original case's existing state directory.");
        RequirePickerBaselineOutsideState(input, directory);
        Require(Path.GetFullPath(input) != Path.GetFullPath(output), "Do not overwrite the trusted expected baseline with a receipt.");
        var baseline = JsonSerializer.Deserialize<PickerRetainedBaseline>(File.ReadAllText(input));
        Require(baseline is { SchemaVersion: 1, Scenario: "picker-revision" or "picker-active", Workspaces: not null },
            "Use the private baseline generated by a completed picker revision or active-runner case.");
        var expected = baseline!;
        Require(expected.Workspaces.Length == (expected.Scenario == "picker-active" ? 2 : 1)
            && expected.Workspaces.Select(row => row.Id).Distinct(StringComparer.Ordinal).Count() == expected.Workspaces.Length
            && expected.Workspaces.All(row => row.Format == WorkspaceDocumentFormat.NativeXml)
            && expected.Workspaces.Count(row => row.Id == expected.ActiveWorkspaceId
                && row.ContentRevision == expected.ContentRevision && row.SavedRevision == expected.SavedRevision) == 1,
            "The expected baseline must describe the exact suspended selection and every retained runner.");
        using var account = new ActualAccountFixture();
        await account.Owner.InitializeAsync();
        var picker = new ImportFeedbackDocument([]) { RejectPickerOpen = true };
        await using var rt = new NativeRewardRuntime(content, linkedOwners: account.Owner, accountService: account.Account,
            outputDocuments: picker, retainedStateDirectory: directory,
            localRosterMetadata: true, retainedRuleSources: true, productionCreationOverview: true);
        await rt.Coordinator.InitializeAsync();
        await AccountStartupTask(rt.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        Require(!AndroidE2EAuthority.Enabled, "Retained reopen must use normal owner and XML authority gates.");
        await RequirePickerRetainedWorkspacesAsync(rt, expected);
        Require(rt.Coordinator.State.OpenWorkspaces.Select(row => row.Id.Value).OrderBy(id => id, StringComparer.Ordinal)
            .SequenceEqual(expected.Workspaces.Select(row => row.Id)), "The cold roster must contain exactly the expected runners.");

        // Visit every saved runner, then restore the selection that was current
        // during the suspended dialog. Cold startup has fresh process preferences.
        foreach (var row in expected.Workspaces.OrderBy(row => row.Id == expected.ActiveWorkspaceId ? 0 : 1))
            await OpenRetainedAsync(row);
        if (expected.Workspaces.Length > 1)
            await OpenRetainedAsync(expected.Workspaces.Single(row => row.Id == expected.ActiveWorkspaceId));
        Require(rt.Coordinator.State.WorkspaceId?.Value == expected.ActiveWorkspaceId
            && rt.Coordinator.State.ContentRevision == expected.ContentRevision
            && rt.Coordinator.State.SavedRevision == expected.SavedRevision && picker.OpenCalls == 0,
            "Cold reopen must restore the suspended current runner without invoking the picker.");
        File.WriteAllText(output, JsonSerializer.Serialize(new { mode = "picker-retained-reopen", passed = true,
            rows = expected.Workspaces.Length, reopenedRunners = expected.Workspaces.Length,
            storedRunnersUnchanged = true, pickerOpened = false }));

        async Task OpenRetainedAsync(PickerRetainedWorkspace row)
        {
            var workspace = rt.Coordinator.State.OpenWorkspaces.Single(candidate => candidate.Id.Value == row.Id);
            var activation = await rt.Coordinator.SwitchWorkspaceAsync(workspace).WaitAsync(TimeSpan.FromSeconds(45));
            var state = rt.Coordinator.State;
            var owner = account.Owner.Capture();
            Require(activation is not null && state.WorkspaceId == workspace.Id && state.Session.ActiveWorkspaceId == workspace.Id
                && state.ContentRevision == row.ContentRevision && state.SavedRevision == row.SavedRevision
                && owner.IsValid && state.DisplayOwnerContext == owner && state.Session.OwnerContext == owner
                && state.Error is null && state.ImportFailure is null,
                "Each retained runner must activate under the real current owner with its exact suspended revisions.");
            await RequirePickerRetainedWorkspacesAsync(rt, expected);
        }
    }

    // Reuse --native-import-feedback with json-<case>; success/reopen and the
    // existing storage, activation, cancelled, conflict and owner cases also run
    // through this fixture. The input remains a real, codec-valid XML character.
    private static byte[] CreateNativeJsonImportFixture(IServiceProvider services, string payload, string mode)
    {
        var document = new WorkspaceImportDocument(payload, string.Empty, WorkspaceDocumentFormat.NativeXml);
        // Generate a real Core export in a separate, disposable memory store;
        // the Android store must remain empty until the picker import commits.
        var exporter = new WorkspaceService(new InMemoryWorkspaceStore(),
            services.GetRequiredService<IRulesetWorkspaceCodecResolver>(),
            services.GetRequiredService<IWorkspaceImportRulesetDetector>());
        WorkspaceImportResult source = exporter.Import(document);
        var exported = exporter.Export(source.Id);
        Require(exported.Success && exported.Value is not null, "The production JSON export must succeed.");
        byte[] exportBytes = Convert.FromBase64String(exported.Value!.ContentBase64);
        JsonObject bundle = JsonNode.Parse(exportBytes)!.AsObject();
        JsonObject native = bundle[nameof(DataExportBundle.NativeWorkspace)]!.AsObject();
        Require(native[nameof(WorkspacePayloadEnvelope.Payload)]!.GetValue<string>() == payload,
            "Use the production JSON exporter with the complete original native payload.");
        switch (mode)
        {
            case "malformed":
                return Encoding.UTF8.GetBytes("{\"PRIVATE-SENTINEL content://private/character.json\":");
            case "invalid-utf8":
                return [0x7b, 0x22, 0xff, 0x22, 0x7d];
            case "invalid-unicode":
                return Encoding.UTF8.GetBytes("{\"NativeWorkspace\":{\"RulesetId\":"
                    + JsonSerializer.Serialize(source.RulesetId) + ",\"Payload\":\"\\uD800\"}}");
            case "array":
                return Encoding.UTF8.GetBytes("[]");
            case "projection":
                bundle.Remove(nameof(DataExportBundle.NativeWorkspace));
                break;
            case "null-envelope":
                bundle[nameof(DataExportBundle.NativeWorkspace)] = null;
                break;
            case "missing-ruleset":
                native.Remove(nameof(WorkspacePayloadEnvelope.RulesetId));
                break;
            case "empty-payload":
                native[nameof(WorkspacePayloadEnvelope.Payload)] = " ";
                break;
            case "wrong-type":
                native[nameof(WorkspacePayloadEnvelope.Payload)] = 42;
                break;
            case "invalid":
                native[nameof(WorkspacePayloadEnvelope.Payload)] = "<not-character/>";
                break;
            case "schema":
                native[nameof(WorkspacePayloadEnvelope.SchemaVersion)] =
                    native[nameof(WorkspacePayloadEnvelope.SchemaVersion)]!.GetValue<int>() + 1;
                break;
            case "schema-type":
                native[nameof(WorkspacePayloadEnvelope.SchemaVersion)] = "1";
                break;
            case "edition":
                var character = System.Xml.Linq.XElement.Parse(payload, System.Xml.Linq.LoadOptions.PreserveWhitespace);
                character.SetElementValue("gameedition", source.RulesetId == RulesetDefaults.Sr5 ? "SR6" : "SR5");
                native[nameof(WorkspacePayloadEnvelope.Payload)] = character.ToString(System.Xml.Linq.SaveOptions.DisableFormatting);
                break;
            case "edition-alternate":
            case "edition-conflict":
            case "edition-valid":
            case "edition-valid-reopen":
                var alternate = XElement.Parse(payload, LoadOptions.PreserveWhitespace);
                alternate.Elements("gameedition").Remove();
                bool validEdition = mode is "edition-valid" or "edition-valid-reopen";
                alternate.SetElementValue("edition", source.RulesetId == RulesetDefaults.Sr5
                    ? validEdition ? "SR5" : "SR6" : validEdition ? "SR6" : "SR5");
                if (mode == "edition-conflict")
                    alternate.SetElementValue("gameedition", source.RulesetId == RulesetDefaults.Sr5 ? "SR5" : "SR6");
                native[nameof(WorkspacePayloadEnvelope.Payload)] = alternate.ToString(SaveOptions.DisableFormatting);
                break;
            case "unknown-field":
                bundle["PRIVATE-SENTINEL"] = "content://private/character.json";
                break;
            case "duplicate":
                return Encoding.UTF8.GetBytes("{\"Summary\":null," + bundle.ToJsonString()[1..]);
            case "duplicate-envelope":
                // Identical duplicate payloads still fail closed; accepting either
                // occurrence would otherwise satisfy the native digest check.
                return Encoding.UTF8.GetBytes("{\"NativeWorkspace\":" + native.ToJsonString()[..^1]
                    + ",\"Payload\":" + JsonSerializer.Serialize(payload) + "}}");
            default:
                return exportBytes;
        }
        return Encoding.UTF8.GetBytes(bundle.ToJsonString());
    }
}
