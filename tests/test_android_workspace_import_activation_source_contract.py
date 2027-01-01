from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
COORDINATOR = ROOT / "src/Chummer.Android/Native/RunnerSessionCoordinator.cs"
PORTABLE = COORDINATOR.with_name("RunnerSessionCoordinator.Portable.cs")


def test_import_activation_relies_on_exact_workspace_authority_not_a_new_id() -> None:
    source = COORDINATOR.read_text(encoding="utf-8")

    assert "ActivatedNewWorkspace" not in source
    # XML and exported JSON now share a single presenter call. Bind the
    # checks to that route, so duplicate checks elsewhere cannot satisfy it.
    route = source.split("OpenLocalAsync(", 1)[1].split(
        "private static WorkspaceImportDocument ReadLocalImportDocument", 1
    )[0]
    assert source.count("await _presenter.ImportAsync(") == 1
    assert source.count("NativeWorkspaceActivationKind.LocalFile") == 1
    compact = " ".join(route.split())
    position = 0
    for step in (
        "(importDocument, expectedPayloadSha256) = await Task.Run(() =>",
        "ReadLocalImportDocument(document.Content, cancellationToken, out var digest)",
        "return (imported, digest); }, cancellationToken)",
        "cancellationToken.ThrowIfCancellationRequested(); if (!IsImportViewCurrent(original)) return null; _notice = null",
        "await _presenter.ImportAsync( importDocument, cancellationToken)",
        "if (!IsImportOwnerCurrent()) return null",
        "if (importFailure is not null || !string.IsNullOrWhiteSpace(_presenter.State.Error))",
        "else if (State.WorkspaceId is { } importedWorkspaceId)",
        "TryRefreshWorkspaceAuthorityAsync( importedWorkspaceId, expectedPayloadSha256,",
        "expectedOwner: pickerOwner)",
        "if (!IsImportViewCurrent(importedState)) return null",
        "if (authority is not null)",
        "activatedWorkspaceId = importedWorkspaceId",
        "verifiedAuthority = authority",
        "await SyncShellAsync(cancellationToken)",
        "if (!IsImportViewCurrent(importedState)) return null",
        "if (activatedWorkspaceId is { } stableWorkspaceId && verifiedAuthority?.Matches(State) == true "
        "&& WorkspaceIsActive(State, stableWorkspaceId))",
        "activation = new( NativeWorkspaceActivationKind.LocalFile, stableWorkspaceId)",
    ):
        position = compact.index(step, position) + len(step)


def test_local_picker_cancellation_and_context_fence_precede_import_and_notices() -> None:
    source = COORDINATOR.read_text(encoding="utf-8")
    route = source.split("OpenLocalAsync(", 1)[1].split(
        "private static WorkspaceImportDocument ReadLocalImportDocument", 1
    )[0]
    compact = " ".join(route.split())
    position = 0
    for step in (
        "CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token)",
        "cancellationToken = importCancellation.Token",
        "cancellationToken.ThrowIfCancellationRequested()",
        "TryCaptureWorkspaceOwner(out var pickerOwner)",
        "CharacterOverviewState original = State",
        "currentOwner == pickerOwner",
        "current.WorkspaceId == expected.WorkspaceId",
        "current.Session.ActiveWorkspaceId == expected.Session.ActiveWorkspaceId",
        "current.DisplayOwnerContext == expected.DisplayOwnerContext",
        "current.Session.OwnerContext == expected.Session.OwnerContext",
        "current.ContentRevision == expected.ContentRevision",
        "current.SavedRevision == expected.SavedRevision",
        "await _workspaceActivationGate.WaitAsync(cancellationToken)",
        "cancellationToken.ThrowIfCancellationRequested(); if (!IsImportViewCurrent(original)) return null",
        "document = await _documents.OpenAsync(cancellationToken)",
        "cancellationToken.ThrowIfCancellationRequested(); if (!IsImportViewCurrent(original)) return null",
        "WorkspacePortableRunnerFile.HasHeader(document.Content)",
        "await Task.Run(() =>",
        "catch (Exception exception)",
        "cancellationToken.ThrowIfCancellationRequested(); if (!IsImportViewCurrent(original)) return null",
        'Support code: import-file-invalid-document.',
        "cancellationToken.ThrowIfCancellationRequested(); if (!IsImportViewCurrent(original)) return null; _notice = null",
        "await _presenter.ImportAsync(",
        "CryptographicOperations.ZeroMemory(document.Content)",
        "_workspaceActivationGate.Release()",
    ):
        position = compact.index(step, position) + len(step)
    # Do not detach the worker with a cancellable WaitAsync: finally owns its bytes.
    assert ".WaitAsync(cancellationToken)" not in route.split("await Task.Run(() =>", 1)[1]


def test_local_document_decoder_checks_cancellation_between_cpu_stages() -> None:
    source = COORDINATOR.read_text(encoding="utf-8")
    decoder = source.split("private static WorkspaceImportDocument ReadLocalImportDocument", 1)[1].split(
        "private static bool WorkspaceIsActive", 1
    )[0]
    compact = " ".join(decoder.split())
    position = 0
    for step in (
        "CancellationToken cancellationToken",
        "cancellationToken.ThrowIfCancellationRequested()",
        "AndroidCharacterDocumentReader.Decode(bytes)",
        "cancellationToken.ThrowIfCancellationRequested()",
        "Sha256Hex(text)",
        "cancellationToken.ThrowIfCancellationRequested()",
        "WorkspaceDocumentFormat.NativeXml",
        "System.Text.Json.JsonDocument.Parse(text)",
        "cancellationToken.ThrowIfCancellationRequested()",
        "Sha256Hex(payload.GetString()!)",
        "cancellationToken.ThrowIfCancellationRequested()",
        "WorkspaceDocumentFormat.Json",
    ):
        position = compact.index(step, position) + len(step)


def test_portable_restore_activates_only_the_reviewed_owner_and_saved_revisions() -> None:
    source = PORTABLE.read_text(encoding="utf-8")
    assert "ActivatedNewWorkspace" not in source
    assert source.count("NativeWorkspaceActivationKind.LocalFile") == 1
    compact = " ".join(source.split())
    position = compact.index("result = await ConfirmPortableRuleEnvironmentAsync(portable, ct)")
    for step in (
        "if (!await presenter.ActivateRuleEnvironmentAsync(review.Owner, core.Transfer, review.Expected, result.Receipt, ct)",
        "await SyncShellAsync(ct)",
        "var expected = review.Expected.Snapshot.Workspace",
        "if (ct.IsCancellationRequested || _lifetime.IsCancellationRequested "
        "|| !IsContinuationOwnerCurrent(review.Owner) || State.WorkspaceId != expected.Id "
        "|| State.ContentRevision != expected.ContentRevision || State.SavedRevision != expected.SavedRevision) "
        "return new(result, null)",
        "new(NativeWorkspaceActivationKind.LocalFile, expected.Id)",
        "OriginalOwner = review.Owner",
        "ExpectedContentRevision = expected.ContentRevision",
        "ExpectedSavedRevision = expected.SavedRevision",
    ):
        position = compact.index(step, position) + len(step)


def test_local_import_still_fails_closed_when_no_workspace_is_active() -> None:
    source = COORDINATOR.read_text(encoding="utf-8")

    assert 'TryRecordDocumentImportFailure(\n                    "workspace-not-activated")' in source
    assert "NativeWorkspaceActivationKind.LocalFile" in source
    assert "expectedPayloadSha256" in source


def test_local_transport_failure_notices_are_fenced_before_core_admission() -> None:
    source = COORDINATOR.read_text(encoding="utf-8")
    route = source.split("OpenLocalAsync(", 1)[1].split(
        "private static WorkspaceImportDocument ReadLocalImportDocument", 1
    )[0]
    rejection = route.split("RejectLocalFile(string reasonCode, string recovery)", 1)[1].split(
        "await _workspaceActivationGate.WaitAsync", 1
    )[0]
    assert rejection.index("cancellationToken.ThrowIfCancellationRequested()") < rejection.index("_notice =")
    assert rejection.index("if (!IsImportViewCurrent(original)) return null") < rejection.index("_notice =")
    assert "No local copy was created. Keep the original file." in rejection
    before_import = route.split("await _presenter.ImportAsync", 1)[0]
    assert before_import.count("catch (AndroidCharacterDocumentTooLargeException)") == 2
    assert 'RejectLocalFile("import-file-too-large", LocalCharacterImportTooLargeRecovery)' in before_import
    assert 'RejectLocalFile("import-file-unreadable"' in before_import
    assert "exception.Message" not in before_import
    assert "8 MiB phone import limit" in route and "native XML export option" in route
    platform = (ROOT / "src/Chummer.Android/Platforms/Android/AndroidDocumentService.cs").read_text(encoding="utf-8")
    assert "if (!portable && (error is Java.IO.IOException or Java.Lang.SecurityException))" in platform
    assert 'throw new IOException("Android could not read the selected character file.", error)' in platform


def test_character_exports_keep_bytes_and_explain_the_phone_round_trip_limit() -> None:
    source = COORDINATOR.read_text(encoding="utf-8")
    output = source.split("private async Task<string> SaveBoundOutputAsync", 1)[1].split(
        "private async Task SaveBase64Async", 1
    )[0]
    assert output.index("await _documents.SaveAsAsync") < output.index("bytes.Length > AndroidCharacterDocumentReader.MaxDocumentBytes")
    assert 'if (!saved) return "Save cancelled.";' in output
    assert "characterJson && bytes.Length" in output
    assert "native XML export option" in output and "Keep this JSON export" in output
    assert "characterJson: export.Format == WorkspaceDocumentFormat.Json" in source
    assert "Projection-only JSON cannot be opened as a character" in source
    original = source.split("public async Task DownloadOriginalCharacterAsync", 1)[1].split(
        "public async Task ExportAsync", 1
    )[0]
    request = (
        'await PrepareOutputRequestAsync(() => _presenter.ExecuteCommandAsync('
        '"save_character_as", cancellationToken), cancellationToken);'
    )
    assert original.index(request) < original.index("await ProcessPendingOutputsAsync(cancellationToken);")
    prepare = source.split("private async Task PrepareOutputRequestAsync", 1)[1].split(
        "private void CaptureOutputCancellation", 1
    )[0]
    assert (
        prepare.index("new OutputRequest(State.PendingOutputBinding, cancellationToken)")
        < prepare.index("await prepare();")
        < prepare.index("CaptureOutputCancellation();")
        < prepare.index("finally")
        < prepare.index("_outputRequest.Value = previous;")
    )
    assert "MimeType(download.Format), download.ContentBase64, IsCurrent, deliveryToken" in source
    for page in ("HomePage.cs", "MorePage.cs"):
        page_source = COORDINATOR.with_name(page).read_text(encoding="utf-8")
        assert "RunnerSessionCoordinator.CharacterJsonPhoneRoundTripGuidance" in page_source
        assert "Coordinator.DownloadOriginalCharacterAsync()" in page_source
        assert '"Download original file"' in page_source
