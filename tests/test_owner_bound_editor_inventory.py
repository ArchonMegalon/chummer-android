"""Source recognition only: these tests grant no package, CI or device authority.

Before UI adoption, an explicit CHUMMER_OWNER_EDITOR_FORWARD_ROOT may point to
the forthcoming reviewed source. Never substitute that path for the generator's
declared presentation_root. The historical negative uses exact hash-bound c86
interface bytes offline, without assuming Git history in a shallow checkout.
"""
import ast
import hashlib
import importlib.util
import inspect
import json
import os
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch


REPO = Path(__file__).resolve().parents[1]
ANDROID = Path(os.environ.get("CHUMMER_OWNER_EDITOR_ANDROID_ROOT", REPO))
WORKSPACE = Path(os.environ.get("CHUMMER_COMPLETE_ROOT", ANDROID.parent))
FORWARD = Path(os.environ.get("CHUMMER_OWNER_EDITOR_FORWARD_ROOT", WORKSPACE / "chummer-presentation"))
SCRIPT = REPO / "scripts/materialize_chummer5_editability_inventory.py"
SPEC = importlib.util.spec_from_file_location("owner_editor_inventory", SCRIPT)
inventory = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(inventory)
UI_FILES = (
    "Chummer.Presentation/IOwnerBoundWorkspaceMutationClient.cs",
    "Chummer.Presentation/IOwnerBoundWorkspacePersistenceClient.cs",
    "Chummer.Presentation/Overview/CharacterOverviewPresenter.WorkspaceMutations.cs",
    "Chummer.Presentation/Overview/CharacterOverviewPresenter.Persistence.cs",
    "Chummer.Presentation/Overview/CharacterOverviewPresenter.ConditionMonitor.cs",
)


class OwnerBoundEditorInventoryTests(unittest.TestCase):
    @staticmethod
    def declaring_type(path):
        if path.name.startswith("CharacterOverviewPresenter."):
            return "public sealed partial class CharacterOverviewPresenter"
        return {
            "RunnerSessionCoordinator.cs": "public sealed partial class RunnerSessionCoordinator",
            "BuildPage.cs": "public sealed class BuildPage",
            "ConditionMonitorEditPage.cs": "public sealed class ConditionMonitorEditPage",
            "PrimaryArmPage.cs": "public sealed class PrimaryArmPage",
            "TabletBuildPage.cs": "public sealed partial class TabletBuildPage",
            "Sr5PlaytimeDamageWizardPage.cs": "public sealed class Sr5PlaytimeDamageReviewPage",
        }[path.name]

    def setUp(self):
        self.native = ANDROID / "src/Chummer.Android/Native"
        self.coordinator = self.native / "RunnerSessionCoordinator.cs"
        self.presenter = FORWARD / UI_FILES[2]
        self.condition_presenter = FORWARD / UI_FILES[4]
        self.original_read = inventory._read_text
        # A hostile case must start from a complete source-positive chain.
        # This is explicitly not an installed-package or successful-run claim.
        self.assertTrue(inventory._native_primary_arm_owner_guarded(self.native, FORWARD))
        self.assertTrue(inventory._native_condition_owner_guarded(self.native, FORWARD))
        self.assertTrue(inventory._native_condition_owner_guarded(self.native, FORWARD, tablet=True))

    def reject_change(self, path, method, declaration, old, new, check):
        source = self.original_read(path)
        body = inventory._csharp_method_source(path, method, declaration, declaring_type=self.declaring_type(path))
        self.assertIsNotNone(body)
        self.assertIn(old, body)
        changed = source.replace(body, body.replace(old, new, 1), 1)
        with patch.object(inventory, "_read_text", side_effect=lambda p:
                          changed if p == path else self.original_read(p)):
            self.assertFalse(check())

    def primary(self):
        return inventory._native_primary_arm_owner_guarded(self.native, FORWARD)

    def condition(self):
        return inventory._native_condition_owner_guarded(self.native, FORWARD)

    def test_exact_c86_interface_rejects_forthcoming_mutation_chain(self):
        fixture = json.loads((REPO / "tests/fixtures/ui-c86-owner-mutation-interface.json").read_text())
        self.assertEqual({"repository", "commit", "path", "sha256", "source"}, set(fixture))
        self.assertEqual("https://github.com/ArchonMegalon/chummer6-ui", fixture["repository"])
        self.assertEqual("c86fabcb3168615d95f3732cfc6d544eb7fa1d0d", fixture["commit"])
        self.assertEqual(UI_FILES[0], fixture["path"])
        self.assertEqual("3d4e9c92b607b31423e882ba06cffbd0b30b118153489168a6901d9f433c761f", fixture["sha256"])
        self.assertEqual(fixture["sha256"], hashlib.sha256(fixture["source"].encode("utf-8")).hexdigest())
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            for relative in UI_FILES:
                destination = root / relative
                destination.parent.mkdir(parents=True, exist_ok=True)
                destination.write_bytes((FORWARD / relative).read_bytes())
            (root / UI_FILES[0]).write_text(fixture["source"], encoding="utf-8")
            # The real historical declared interface must fail even with the
            # forthcoming implementation present; this is not a c86 build.
            self.assertIn("ApplyCareerReputationEditAsync(", (root / UI_FILES[0]).read_text())
            for kind in ("PrimaryArm", "ConditionMonitor"):
                self.assertFalse(inventory._owner_bound_editor_presenter_guarded(root, kind))
            self.assertFalse(inventory._native_primary_arm_owner_guarded(self.native, root))
            self.assertFalse(inventory._native_condition_owner_guarded(self.native, root))
            self.assertFalse(inventory._native_condition_owner_guarded(self.native, root, tablet=True))

    def test_missing_or_invalid_declared_root_does_not_use_forward_fixture(self):
        with tempfile.TemporaryDirectory() as directory:
            self.assertFalse(inventory._native_primary_arm_owner_guarded(self.native, Path(directory) / "missing"))
            self.assertFalse(inventory._native_condition_owner_guarded(self.native, Path(directory)))

    def test_interface_defaults_or_adjacent_concrete_methods_are_insufficient(self):
        for kind in ("PrimaryArm", "ConditionMonitor"):
            presenter = self.presenter if kind == "PrimaryArm" else self.condition_presenter
            source = self.original_read(presenter)
            method = f"Apply{kind}EditAsync"
            declaration = f"public Task<CommandResult<WorkspaceRevisionReceipt>> {method}("
            body = inventory._csharp_method_source(presenter, method, declaration,
                declaring_type=self.declaring_type(presenter))
            self.assertIsNotNone(body)
            dispatch = ("ApplyOriginalWorkspaceXmlMutationAsync" if kind == "PrimaryArm"
                        else "ApplyConditionMonitorMutationAsync")
            variants = {
                "default-only": source.replace(body, "", 1),
                "duplicate": source.replace(body, body + "\n" + body, 1),
                "unbound": source.replace(body, body.replace("expectedOwner", "ignoredOwner"), 1),
                "adjacent-type": source.replace(body, "", 1) + "\npublic sealed class Unrelated\n{\n" + body + "\n}\n",
                "adjacent-method": source.replace(body, body.replace(dispatch, "UnboundMutation"), 1)
                    + "\npublic sealed class Other\n{\n" + body.replace(method, "UnrelatedMutation") + "\n}\n",
            }
            for name, changed in variants.items():
                with self.subTest(kind=kind, corruption=name), patch.object(inventory, "_read_text",
                        side_effect=lambda p: changed if p == presenter else self.original_read(p)):
                    self.assertFalse(inventory._owner_bound_editor_presenter_guarded(FORWARD, kind))
            interface = FORWARD / UI_FILES[0]
            original = self.original_read(interface)
            changed = original.replace(f"> {method}(", f"> Missing{method}(", 1)
            self.assertNotEqual(original, changed)
            with patch.object(inventory, "_read_text", side_effect=lambda p:
                              changed if p == interface else self.original_read(p)):
                self.assertFalse(inventory._owner_bound_editor_presenter_guarded(FORWARD, kind))

    def test_common_ui_observer_and_original_owner_cannot_be_removed(self):
        interface = FORWARD / UI_FILES[1]
        original = self.original_read(interface)
        head, body = original.split("public interface IOwnerBoundWorkspacePersistencePresenter", 1)
        declaration = "Task<CommandResult<WorkspaceSaveReceipt>> SaveAsync(\n"
        self.assertEqual(1, body.count(declaration))
        changed = head + "public interface IOwnerBoundWorkspacePersistencePresenter" + body.replace(
            declaration, declaration.replace(" SaveAsync(", " MissingSaveAsync("), 1)
        # The identical Save signature still present on the client is not the
        # required presenter capability and cannot satisfy its missing member.
        with patch.object(inventory, "_read_text", side_effect=lambda p:
                          changed if p == interface else self.original_read(p)):
            self.assertTrue(self.condition())
            self.assertFalse(self.primary())
            with self.assertRaises(AssertionError):
                self.assert_damage_chain()
        persistence = FORWARD / UI_FILES[3]
        original = self.original_read(persistence)
        core = inventory._csharp_method_source(persistence, "SaveCoreAsync", "private async Task SaveCoreAsync(",
            declaring_type=self.declaring_type(persistence))
        self.assertIsNotNone(core)
        changed = original.replace(core, "", 1)
        with patch.object(inventory, "_read_text", side_effect=lambda p:
                          changed if p == persistence else self.original_read(p)):
            self.assertTrue(self.condition())
            self.assertFalse(self.primary())
            with self.assertRaises(AssertionError):
                self.assert_damage_chain()
        cases = (
            ("ApplyOriginalWorkspaceXmlMutationAsync", "private async Task ApplyOriginalWorkspaceXmlMutationAsync(", self.primary,
             "expectedOwner: originalOwner", "expectedOwner: null"),
            ("ApplyOriginalWorkspaceXmlMutationAsync", "private async Task ApplyOriginalWorkspaceXmlMutationAsync(", self.primary,
             "observeCanonical: observe", "observeCanonical: null"),
            ("ApplyWorkspaceXmlMutationAsync", "private async Task ApplyWorkspaceXmlMutationAsync(", self.condition,
             "if (expectedOwner.HasValue && boundClient is null)", "if (false)"),
            ("ApplyWorkspaceXmlMutationAsync", "private async Task ApplyWorkspaceXmlMutationAsync(", self.condition,
             "read.Value.ContentRevision != expectedContentRevision", "false"),
            ("ApplyWorkspaceXmlMutationAsync", "private async Task ApplyWorkspaceXmlMutationAsync(", self.condition,
             "observeCanonical?.Invoke(replacementResult);", ""),
        )
        for method, declaration, check, old, new in cases:
            with self.subTest(guard=old):
                self.reject_change(self.presenter, method, declaration, old, new, check)

    def test_primary_arm_original_capture_gate_receipts_and_save_are_required(self):
        cases = (
            ("BuildPage.cs", "AddDossier", "private void AddDossier(",
             "Coordinator.PreparePrimaryArmEditAsync(original)", "Coordinator.PreparePrimaryArmEditAsync()"),
            ("PrimaryArmPage.cs", "SaveAsync", "private async Task SaveAsync(",
             "_editor, value, () => IsCurrentAppearanceGeneration(appearance)", "_editor, value, () => true"),
            ("RunnerSessionCoordinator.cs", "PreparePrimaryArmEditAsync", "internal async Task<PrimaryArmEditorState?> PreparePrimaryArmEditAsync(",
             "_primaryArmEditors.GetValue(editor, _ => original);", "_primaryArmEditors.GetValue(editor, _ => State);"),
            ("RunnerSessionCoordinator.cs", "TryApplyBoundPrimaryArmEditAsync", "internal Task<bool> TryApplyBoundPrimaryArmEditAsync(",
             "return WithWorkspaceActivationGateAsync(", "return RunWithoutGate("),
            ("RunnerSessionCoordinator.cs", "ApplyPrimaryArmEditCoreAsync", "private async Task<bool> ApplyPrimaryArmEditCoreAsync(",
             "original.ContentRevision != request.ExpectedContentRevision", "false"),
            ("RunnerSessionCoordinator.cs", "ApplyPrimaryArmEditCoreAsync", "private async Task<bool> ApplyPrimaryArmEditCoreAsync(",
             "committed.Id != request.WorkspaceId", "false"),
            ("RunnerSessionCoordinator.cs", "ApplyPrimaryArmEditCoreAsync", "private async Task<bool> ApplyPrimaryArmEditCoreAsync(",
             "committed.SavedRevision != original.SavedRevision", "false"),
            ("RunnerSessionCoordinator.cs", "ApplyPrimaryArmEditCoreAsync", "private async Task<bool> ApplyPrimaryArmEditCoreAsync(",
             "owner, committed.Id, committed.ContentRevision, cancellationToken", "State.DisplayOwnerContext.Value, committed.Id, committed.ContentRevision, cancellationToken"),
            ("RunnerSessionCoordinator.cs", "ApplyPrimaryArmEditCoreAsync", "private async Task<bool> ApplyPrimaryArmEditCoreAsync(",
             "receipt.SavedRevision != committed.ContentRevision", "false"),
        )
        for relative, method, declaration, old, new in cases:
            with self.subTest(guard=old):
                self.reject_change(self.native / relative, method, declaration, old, new, self.primary)
        self.reject_change(self.presenter, "PreparePrimaryArmEditAsync",
            "public async Task<PrimaryArmEditorState?> PreparePrimaryArmEditAsync(",
            "read.Value.SavedRevision != expectedSavedRevision", "false", self.primary)

    def test_split_condition_dispatch_requires_original_frame_and_typed_authority(self):
        self.reject_change(self.condition_presenter, "ApplyConditionMonitorEditAsync",
            "public Task<CommandResult<WorkspaceRevisionReceipt>> ApplyConditionMonitorEditAsync(",
            "expectedContentRevision, expectedOwner, observe, operation.Token",
            "expectedContentRevision, State.DisplayOwnerContext, observe, operation.Token", self.condition)
        for old, new in (
            ("LastWizardMutationResult?.Outcome == WorkspaceWizardOutcome.Unknown", "false"),
            ('bound, original, "conditionmonitor"', 'bound, State, "conditionmonitor"'),
            ("original.DisplayOwnerContext == stamp", "true"),
            ("else if (_client is IOwnerBoundWorkspaceMutationClient)", "else if (false)"),
            ("_client is IWorkspaceWizardMutationClient && monitor is { SourceDerivedEditAvailable: true }", "false"),
            ("typed ? !monitor.SourceDerivedEditAvailable : !monitor.LegacySavedEditAvailable", "false"),
            ("!IsDisplayGenerationCurrent(generation)", "false"),
            ("State.WorkspaceId != id || State.ContentRevision != revision", "false"),
            ("!IsOriginalPersistenceOwnerCurrent(owner)", "false"),
            ("original.SavedRevision != revision", "false"),
            ("tracks.Length != 1", "false"),
            ("monitor.Tracks.Any(track => track.ActsAsAlternateTrack)", "false"),
            ("string.IsNullOrWhiteSpace(monitor.SourceAuthorityDigest)", "false"),
            ("request.Filled == track.Filled", "false"),
            ("reviewed.SourceAuthorityDigest != monitor.SourceAuthorityDigest", "false"),
            ("Confirmed: true", "Confirmed: false"),
            ("expectedOwner: owner", "expectedOwner: State.DisplayOwnerContext"),
            ("typedAction: typedAction", "typedAction: null"),
            ("conditionReview: typedAction is WorkspaceConditionCorrection ? reviewRead : null", "conditionReview: null"),
            ("result.Outcome != WorkspaceOperationOutcome.Success", "false"),
            ("receipt.Id != id", "false"),
            ("receipt.ContentRevision != revision + 1", "false"),
            ("receipt.SavedRevision != original.SavedRevision", "false"),
            ("observe?.Invoke(result);", ""),
            ("await ApplyWorkspaceXmlMutationAsync(id, revision,", "await ApplyOriginalWorkspaceXmlMutationAsync(id, revision,"),
        ):
            with self.subTest(guard=old):
                self.reject_change(self.condition_presenter, "ApplyConditionMonitorMutationAsync",
                    "private async Task ApplyConditionMonitorMutationAsync(", old, new, self.condition)

    def test_condition_shared_dispatch_requires_saved_sr5_and_never_falls_back_after_typed_result(self):
        for old, new in (
            ("observeCanonical = null,", "observeCanonical = null)"),
            ("originalOwner != conditionReview.Owner", "false"),
            ("!IsOriginalPersistenceOwnerCurrent(conditionReview.Owner)", "false"),
            ("!IsDisplayGenerationCurrent(conditionReview.Generation)", "false"),
            ("read.Value.SavedRevision != expectedContentRevision", "false"),
            ('string.Equals(read.Value.Document.RulesetId, "sr5", StringComparison.OrdinalIgnoreCase)', "true"),
            ('|| !string.Equals(read.Value.Document.RulesetId, "sr5", StringComparison.OrdinalIgnoreCase)', '|| string.Equals(read.Value.Document.RulesetId, "sr5", StringComparison.OrdinalIgnoreCase)'),
            ("new WorkspaceWizardRequest(expectedWorkspaceId, expectedContentRevision,", "new WorkspaceWizardRequest(expectedWorkspaceId, State.ContentRevision,"),
            ("expectedWorkspaceId, expectedContentRevision, typedAction), typedAction)", "expectedWorkspaceId, expectedContentRevision, typedAction), OtherAction)"),
            ("typedClient.ApplyWizardMutationAsync(typedOwner, request,", "typedClient.ApplyWizardMutationAsync(CurrentOwner, request,"),
            ("LastWizardMutationResult = new(WorkspaceWizardOutcome.Unknown,", "LastWizardMutationResult = new(WorkspaceWizardOutcome.Rejected,"),
            ("dispatched ? WorkspaceWizardOutcome.Unknown : WorkspaceWizardOutcome.Rejected", "WorkspaceWizardOutcome.Rejected"),
            ("result.Outcome == WorkspaceWizardOutcome.Legacy && dispatched", "false"),
            ("!MatchesConditionWizardReceipt(result, request, typedOwner)", "false"),
            ("if (result.Outcome != WorkspaceWizardOutcome.Legacy)", "if (result.Applied)"),
            ("!result.Applied || result.Receipt is not { } receipt", "result.Receipt is not { } receipt"),
            ("observeCanonical?.Invoke(applied);", ""),
            ("if (typedAction is WorkspaceConditionCorrection)\n                            return new(false, null,", "if (false)\n                            return new(false, null,"),
        ):
            with self.subTest(guard=old):
                self.reject_change(self.presenter, "ApplyWorkspaceXmlMutationAsync",
                    "private async Task ApplyWorkspaceXmlMutationAsync(", old, new, self.condition)
        for old in ("receipt.WorkspaceId == request.WorkspaceId", "receipt.OwnerId == owner.Owner.NormalizedValue",
                    "receipt.OperationId == request.OperationId", "receipt.PreviousRevision == request.ExpectedContentRevision",
                    "receipt.CommandDigest == Chummer.Application.Workspaces.WorkspaceWizardTransaction.RequestDigest(request)",
                    "Chummer.Application.Workspaces.WorkspaceWizardTransaction.ValidLedger("):
            with self.subTest(receipt=old):
                self.reject_change(self.condition_presenter, "MatchesConditionWizardReceipt",
                    "private static bool MatchesConditionWizardReceipt(", old, "true", self.condition)

    def test_condition_original_render_gate_receipts_and_dirty_semantics_are_required(self):
        for old, new in (
            ("CharacterOverviewState original = Coordinator.State;", "CharacterOverviewState original = LaterState;"),
            ("original, () => generation == _renderGeneration", "Coordinator.State, () => generation == _renderGeneration"),
            ("Coordinator.TryApplyBoundConditionMonitorEditAsync(", "Coordinator.ApplyConditionMonitorEditAsync("),
        ):
            with self.subTest(guard=old):
                self.reject_change(self.native / "ConditionMonitorEditPage.cs", "Refresh",
                    "protected override void Refresh(", old, new, self.condition)
        for old in ("!IsNativeEditDisplayCurrent(expected)", "current.SavedRevision != expected.SavedRevision",
                    "!ReferenceEquals(current.ActiveConditionMonitor, expected.ActiveConditionMonitor)",
                    "monitor.Tracks.Count(track => track.Track == request.Track) != 1", "!isCurrentInspector()"):
            with self.subTest(guard=old):
                self.reject_change(self.coordinator, "TryApplyBoundConditionMonitorEditAsync",
                    "internal Task<bool> TryApplyBoundConditionMonitorEditAsync(", old, "false", self.condition)
        for old, new in (
            ("request, owner, workspaceId, original.ContentRevision", "request, owner, workspaceId, State.ContentRevision"),
            ("!result.Success", "false"),
            ("result.Outcome != WorkspaceOperationOutcome.Success", "false"),
            ("receipt.Id != workspaceId", "false"),
            ("receipt.ContentRevision != original.ContentRevision + 1", "false"),
            ("receipt.SavedRevision != original.SavedRevision", "false"),
            ("await SyncShellAsync(cancellationToken);", "await _presenter.SaveAsync(cancellationToken);\n        await SyncShellAsync(cancellationToken);"),
        ):
            with self.subTest(guard=old):
                self.reject_change(self.coordinator, "ApplyConditionMonitorEditCoreAsync",
                    "private async Task<bool> ApplyConditionMonitorEditCoreAsync(", old, new, self.condition)

    def test_live_owner_frame_guard_cannot_borrow_adjacent_member(self):
        for old in ("State.DisplayOwnerContext == original.DisplayOwnerContext",
                    "State.Session.OwnerContext == original.DisplayOwnerContext",
                    "_shellPresenter.State.OwnerContext == original.DisplayOwnerContext",
                    "IsNativePersistenceOwnerCurrent(original.DisplayOwnerContext)"):
            with self.subTest(guard=old):
                self.reject_change(self.coordinator, "IsNativeEditDisplayCurrent",
                    "private bool IsNativeEditDisplayCurrent(", old, "true", self.condition)
        source = self.original_read(self.coordinator)
        body = inventory._csharp_method_source(self.coordinator, "ApplyConditionMonitorEditCoreAsync",
            "private async Task<bool> ApplyConditionMonitorEditCoreAsync(", declaring_type=self.declaring_type(self.coordinator))
        missing = body.replace("receipt.SavedRevision != original.SavedRevision", "false")
        changed = source.replace(body, missing + "\n" + body.replace("ApplyConditionMonitorEditCoreAsync", "UnrelatedCoreAsync"), 1)
        with patch.object(inventory, "_read_text", side_effect=lambda p:
                          changed if p == self.coordinator else self.original_read(p)):
            self.assertFalse(self.condition())

    def test_type_scoped_selector_rejects_duplicate_and_neighbouring_refresh(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "Page.cs"
            wanted = "public sealed class Wanted\n{\n    protected override void Refresh() { Missing(); }\n}\n"
            other = "public sealed class Other\n{\n    protected override void Refresh() { Bound(); }\n}\n"
            path.write_text(wanted + other)
            self.assertFalse(inventory._csharp_method_contains(path, "Refresh", "protected override void Refresh(",
                "Bound();", declaring_type="public sealed class Wanted"))
            path.write_text(wanted + wanted + other)
            self.assertIsNone(inventory._csharp_method_source(path, "Refresh", "protected override void Refresh(",
                declaring_type="public sealed class Wanted"))

    def test_partial_members_must_be_unique_and_remain_in_the_owned_file(self):
        persistence = FORWARD / UI_FILES[3]
        cases = (
            (self.condition_presenter, "ApplyConditionMonitorEditAsync", "public Task<CommandResult<WorkspaceRevisionReceipt>> ApplyConditionMonitorEditAsync(", self.condition),
            (self.condition_presenter, "ApplyConditionMonitorMutationAsync", "private async Task ApplyConditionMonitorMutationAsync(", self.condition),
            (self.condition_presenter, "MatchesConditionWizardReceipt", "private static bool MatchesConditionWizardReceipt(", self.condition),
            (self.presenter, "ApplyPrimaryArmEditAsync", "public Task<CommandResult<WorkspaceRevisionReceipt>> ApplyPrimaryArmEditAsync(", self.primary),
            (self.presenter, "ApplyOriginalWorkspaceXmlMutationAsync", "private async Task ApplyOriginalWorkspaceXmlMutationAsync(", self.primary),
            (self.presenter, "PreparePrimaryArmEditAsync", "public async Task<PrimaryArmEditorState?> PreparePrimaryArmEditAsync(", self.primary),
            (self.presenter, "ApplyWorkspaceXmlMutationAsync", "private async Task ApplyWorkspaceXmlMutationAsync(", self.condition),
            (persistence, "RunOriginalPersistenceGestureAsync<T>", "private async Task<CommandResult<T>> RunOriginalPersistenceGestureAsync<T>(", self.condition),
            (persistence, "IsOriginalPersistenceOwnerCurrent", "private bool IsOriginalPersistenceOwnerCurrent(", self.condition),
            (persistence, "SaveAsync", "public Task<CommandResult<WorkspaceSaveReceipt>> SaveAsync(", self.primary),
            (persistence, "SaveCoreAsync", "private async Task SaveCoreAsync(", self.primary),
        )
        for path, method, declaration, check in cases:
            source = self.original_read(path)
            body = inventory._csharp_method_source(path, method, declaration, declaring_type=self.declaring_type(path))
            self.assertIsNotNone(body)
            for other in (self.presenter, self.condition_presenter, persistence):
                if other == path:
                    continue
                original_other = self.original_read(other)
                opening = original_other.index("{", original_other.index(self.declaring_type(other))) + 1
                alternate = (body.replace("async ", "", 1) if "async " in declaration
                             else body.replace("public ", "public async ", 1)
                             if declaration.startswith("public ") else body)
                for copies, moved, member in ((1, False, body), (2, False, body), (1, True, body),
                                               (1, False, alternate)):
                    changes = {other: original_other[:opening] + "\n" + (member + "\n") * copies + original_other[opening:]}
                    if moved:
                        changes[path] = source.replace(body, "", 1)
                    with self.subTest(method=method, other=other.name, copies=copies, moved=moved,
                                      async_variant=member != body), patch.object(
                            inventory, "_read_text", side_effect=lambda p: changes[p] if p in changes else self.original_read(p)):
                        self.assertFalse(check())
                # The same signature on an unrelated type grants no authority
                # and does not create an ambiguity in the presenter partials.
                changed = original_other + "\npublic sealed class Foreign\n{\n" + body + "\n}\n"
                with self.subTest(method=method, other=other.name, unrelated=True), patch.object(inventory, "_read_text",
                        side_effect=lambda p: changed if p == other else self.original_read(p)):
                    self.assertTrue(check())

    def assert_damage_chain(self):
        self.assertTrue(inventory._owner_bound_editor_presenter_guarded(FORWARD, "ConditionMonitor"))
        self.assertTrue(inventory._owner_bound_editor_save_guarded(FORWARD))
        page = self.native / "Sr5PlaytimeDamageWizardPage.cs"
        declaring = "public sealed class Sr5PlaytimeDamageReviewPage"
        self.assertTrue(inventory._csharp_method_contains(page, "Sr5PlaytimeDamageReviewPage",
            "public Sr5PlaytimeDamageReviewPage(",
            ": this(coordinator, store, journal, TimeProvider.System, null)", declaring_type=declaring))
        self.assertTrue(inventory._csharp_method_contains(page, "Sr5PlaytimeDamageReviewPage",
            "internal Sr5PlaytimeDamageReviewPage(", "_reviewFrame = coordinator.State;",
            "_originalOwner = _reviewFrame.DisplayOwnerContext;",
            "_originalOwner is not { IsValid: true } displayed",
            "displayed.Owner != _journal.Quote.Original.AccountOwner",
            "!_store.IsBoundTo(displayed.Owner, _journal.Quote.Original.WorkspaceId, _journal.Quote.Original.Track)",
            declaring_type=declaring))
        self.assertTrue(inventory._csharp_method_contains(page, "Refresh", "protected override void Refresh(",
            "long renderGeneration = ++_renderGeneration;", "long appearanceGeneration = CaptureAppearanceGeneration();",
            "ConfirmAsync(renderGeneration, appearanceGeneration, identity, confirm, progress)", declaring_type=declaring))
        confirm = inventory._csharp_method_source(page, "ConfirmAsync", "private async Task ConfirmAsync(", declaring_type=declaring)
        self.assertIsNotNone(confirm)
        self.assertNotIn("TryReturnToReview(", confirm)
        self.assertNotIn("Coordinator.SaveAsync(", confirm)
        self.assertEqual(1, confirm.count("Coordinator.TryApplyAndSaveBoundConditionMonitorEditAsync("))
        self.assertTrue(inventory._csharp_method_contains(page, "ConfirmAsync", "private async Task ConfirmAsync(",
            "IsCurrentAppearanceGeneration(appearanceGeneration)", "_store.TryBeginApplying(", "_journal = applying;",
            "Coordinator.TryApplyAndSaveBoundConditionMonitorEditAsync(", "_reviewFrame,", "IsCurrentReview,",
            "if (saved is null || observed is null", "saved.Id != applying.Quote.Original.WorkspaceId",
            "saved.ContentRevision != observed.WorkspaceRevision", "saved.SavedRevision != observed.WorkspaceRevision",
            "_store.TryComplete(", 'Text("Damage saved")',
            "if (IsCurrentReview() && _journal == applied && ProjectCurrent() == observed)", "await Navigation.PopAsync();",
            declaring_type=declaring))
        helper = inventory._csharp_method_source(self.coordinator, "TryApplyAndSaveBoundConditionMonitorEditAsync",
            "internal Task<WorkspaceSaveReceipt?> TryApplyAndSaveBoundConditionMonitorEditAsync(",
            declaring_type=self.declaring_type(self.coordinator))
        self.assertIsNotNone(helper)
        self.assertEqual(1, helper.count("await bound.ApplyConditionMonitorEditAsync("))
        self.assertEqual(1, helper.count("await persistence.SaveAsync("))
        self.assertNotIn("_presenter.SaveAsync(", helper)
        self.assertTrue(inventory._csharp_method_contains(self.coordinator, "TryApplyAndSaveBoundConditionMonitorEditAsync",
            "internal Task<WorkspaceSaveReceipt?> TryApplyAndSaveBoundConditionMonitorEditAsync(",
            "WithWorkspaceActivationGateAsync<WorkspaceSaveReceipt?>", "!IsNativeEditDisplayCurrent(expected)",
            "expected.ContentRevision != expected.SavedRevision", "expected.DisplayOwnerContext is not { IsValid: true } owner",
            "!isCurrentReview()", "await bound.ApplyConditionMonitorEditAsync(",
            "request, owner, workspaceId, expected.ContentRevision",
            "!mutation.Success || mutation.Outcome != WorkspaceOperationOutcome.Success", "committed.Id != workspaceId",
            "committed.ContentRevision != expected.ContentRevision + 1", "committed.SavedRevision != expected.SavedRevision",
            "committed.SavedRevision != committed.ContentRevision",
            "CommandResult<WorkspaceSaveReceipt> saved = committed.SavedRevision == committed.ContentRevision",
            "? await ReadConditionCheckpointAsync(owner, workspaceId, committed, cancellationToken)",
            ": await persistence.SaveAsync(owner, workspaceId, committed.ContentRevision, cancellationToken)",
            "!saved.Success || saved.Outcome != WorkspaceOperationOutcome.Success",
            "receipt.Id != workspaceId", "receipt.ContentRevision != committed.ContentRevision",
            "receipt.SavedRevision != committed.ContentRevision", "return receipt;",
            declaring_type=self.declaring_type(self.coordinator)))
        self.assertEqual(1, helper.count("!isCurrentReview()"))  # No new page cancellation after dispatch.
        self.assertTrue(inventory._csharp_method_contains(self.coordinator, "ReadConditionCheckpointAsync",
            "private async Task<CommandResult<WorkspaceSaveReceipt>> ReadConditionCheckpointAsync(",
            "IOwnerBoundWorkspaceMutationClient client", "await client.GetWorkspaceAsync(owner, id, token)",
            "!observed.Success || observed.Outcome != WorkspaceOperationOutcome.Success",
            "observed.Value is not { } saved || saved.Id != id",
            "saved.ContentRevision != committed.ContentRevision || saved.SavedRevision != committed.ContentRevision",
            "return new(true, new(id,", declaring_type=self.declaring_type(self.coordinator)))

    def test_same_signature_sibling_or_nested_members_cannot_supply_actual_authority(self):
        persistence = FORWARD / UI_FILES[3]
        cases = (
            (self.coordinator, "IsNativeEditDisplayCurrent", "private bool IsNativeEditDisplayCurrent(", self.condition),
            (self.coordinator, "ApplyConditionMonitorEditCoreAsync", "private async Task<bool> ApplyConditionMonitorEditCoreAsync(", self.condition),
            (self.coordinator, "TryApplyBoundConditionMonitorEditAsync", "internal Task<bool> TryApplyBoundConditionMonitorEditAsync(", self.condition),
            (self.coordinator, "ApplyPrimaryArmEditCoreAsync", "private async Task<bool> ApplyPrimaryArmEditCoreAsync(", self.primary),
            (self.coordinator, "PreparePrimaryArmEditAsync", "internal async Task<PrimaryArmEditorState?> PreparePrimaryArmEditAsync(", self.primary),
            (self.coordinator, "TryApplyBoundPrimaryArmEditAsync", "internal Task<bool> TryApplyBoundPrimaryArmEditAsync(", self.primary),
            (persistence, "RunOriginalPersistenceGestureAsync<T>", "private async Task<CommandResult<T>> RunOriginalPersistenceGestureAsync<T>(", self.condition),
            (persistence, "IsOriginalPersistenceOwnerCurrent", "private bool IsOriginalPersistenceOwnerCurrent(", self.condition),
            (persistence, "SaveAsync", "public Task<CommandResult<WorkspaceSaveReceipt>> SaveAsync(", self.primary),
            (persistence, "SaveCoreAsync", "private async Task SaveCoreAsync(", self.primary),
            (self.condition_presenter, "ApplyConditionMonitorEditAsync", "public Task<CommandResult<WorkspaceRevisionReceipt>> ApplyConditionMonitorEditAsync(", self.condition),
            (self.condition_presenter, "ApplyConditionMonitorMutationAsync", "private async Task ApplyConditionMonitorMutationAsync(", self.condition),
            (self.condition_presenter, "MatchesConditionWizardReceipt", "private static bool MatchesConditionWizardReceipt(", self.condition),
            (self.presenter, "ApplyWorkspaceXmlMutationAsync", "private async Task ApplyWorkspaceXmlMutationAsync(", self.condition),
            (self.native / "ConditionMonitorEditPage.cs", "Refresh", "protected override void Refresh(", self.condition),
            (self.native / "PrimaryArmPage.cs", "SaveAsync", "private async Task SaveAsync(", self.primary),
        )
        for path, method, declaration, check in cases:
            original = self.original_read(path)
            declaring = self.declaring_type(path)
            body = inventory._csharp_method_source(path, method, declaration, declaring_type=declaring)
            self.assertIsNotNone(body)
            missing = original.replace(body, "", 1)
            opening = missing.index("{", missing.index(declaring) + len(declaring)) + 1
            variants = {
                "sibling": missing + "\npublic sealed class Foreign\n{\n" + body + "\n}\n",
                # Deliberately retain the outer member's indentation. Structural
                # direct-member depth, not a formatting convention, must reject it.
                "nested-flat": missing[:opening] + "\n    private sealed class Foreign\n    {\n" + body
                    + "\n    }\n" + missing[opening:],
            }
            for variant, changed in variants.items():
                with self.subTest(method=method, variant=variant), patch.object(inventory, "_read_text",
                        side_effect=lambda p: changed if p == path else self.original_read(p)):
                    self.assertFalse(check())

    def test_direct_member_body_cannot_borrow_nested_guards_or_nested_declaring_type(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "Member.cs"
            actual = "public sealed class Wanted\n{\n    public void Apply() { Missing(); }\n"
            nested = "    private sealed class Foreign\n    {\n    public void Apply() { Bound(); }\n    }\n}\n"
            path.write_text(actual + nested)
            self.assertFalse(inventory._csharp_method_contains(path, "Apply", "public void Apply(", "Bound();",
                declaring_type="public sealed class Wanted"))
            # Even the requested type name is insufficient when it is nested.
            path.write_text("public sealed class Outer\n{\n" + actual + "}\n}\n")
            self.assertIsNone(inventory._csharp_method_source(path, "Apply", "public void Apply(",
                declaring_type="public sealed class Wanted"))
            # Comments and literal braces cannot change structural membership.
            path.write_text('public sealed class Wanted\n{\n    public void Apply() { var x = "}"; /* } */ Bound(); }\n}\n')
            self.assertTrue(inventory._csharp_method_contains(path, "Apply", "public void Apply(", "Bound();",
                declaring_type="public sealed class Wanted"))
            path.write_text('public sealed class Wanted\n{\n    public string Apply() => "}";\n    private void Other() { Bound(); }\n}\n')
            self.assertFalse(inventory._csharp_method_contains(path, "Apply", "public string Apply(", "Bound();",
                declaring_type="public sealed class Wanted"))

    def test_damage_confirmation_save_is_distinct_from_generic_edit_and_e2e_claim(self):
        self.assert_damage_chain()
        recognition = inventory._sr5_contextual_mutation_api36_recognition({"sourceAuthorityStatus": "ready", "blockers": []})
        self.assertIn("playtime.damage-conditions", recognition["explicitBlockers"])
        self.assertNotIn("playtime.damage-conditions", recognition["supportedTypedMutations"])
        self.assertEqual("not_executed", recognition["executionStatus"])
        self.assertFalse(recognition["releaseClaim"])
        self.assertEqual(0, recognition["completionCountContribution"])

    def test_damage_confirmation_rejects_owner_receipt_save_and_navigation_drift(self):
        cases = (
            (self.native / "Sr5PlaytimeDamageWizardPage.cs", "Sr5PlaytimeDamageReviewPage", "public Sr5PlaytimeDamageReviewPage(",
             ": this(coordinator, store, journal, TimeProvider.System, null)", ": this(OtherCoordinator, store, journal, TimeProvider.System, null)"),
            (self.native / "Sr5PlaytimeDamageWizardPage.cs", "Sr5PlaytimeDamageReviewPage", "internal Sr5PlaytimeDamageReviewPage(",
             "_reviewFrame = coordinator.State;", "_reviewFrame = LaterState;"),
            (self.native / "Sr5PlaytimeDamageWizardPage.cs", "Refresh", "protected override void Refresh(",
             "ConfirmAsync(renderGeneration, appearanceGeneration, identity, confirm, progress)", "ConfirmAsync(renderGeneration, appearanceGeneration, identity, OtherConfirm, progress)"),
            (self.coordinator, "TryApplyAndSaveBoundConditionMonitorEditAsync", "internal Task<WorkspaceSaveReceipt?> TryApplyAndSaveBoundConditionMonitorEditAsync(",
             "!mutation.Success", "false"),
            (self.coordinator, "TryApplyAndSaveBoundConditionMonitorEditAsync", "internal Task<WorkspaceSaveReceipt?> TryApplyAndSaveBoundConditionMonitorEditAsync(",
             "mutation.Outcome != WorkspaceOperationOutcome.Success", "false"),
            (self.coordinator, "TryApplyAndSaveBoundConditionMonitorEditAsync", "internal Task<WorkspaceSaveReceipt?> TryApplyAndSaveBoundConditionMonitorEditAsync(",
             "committed.SavedRevision == committed.ContentRevision", "false"),
            (self.coordinator, "TryApplyAndSaveBoundConditionMonitorEditAsync", "internal Task<WorkspaceSaveReceipt?> TryApplyAndSaveBoundConditionMonitorEditAsync(",
             "ReadConditionCheckpointAsync(owner, workspaceId, committed, cancellationToken)", "persistence.SaveAsync(owner, workspaceId, committed.ContentRevision, cancellationToken)"),
            (self.coordinator, "TryApplyAndSaveBoundConditionMonitorEditAsync", "internal Task<WorkspaceSaveReceipt?> TryApplyAndSaveBoundConditionMonitorEditAsync(",
             "owner, workspaceId, committed.ContentRevision", "State.DisplayOwnerContext.Value, workspaceId, committed.ContentRevision"),
            (self.coordinator, "TryApplyAndSaveBoundConditionMonitorEditAsync", "internal Task<WorkspaceSaveReceipt?> TryApplyAndSaveBoundConditionMonitorEditAsync(",
             "receipt.SavedRevision != committed.ContentRevision", "false"),
            (self.coordinator, "ReadConditionCheckpointAsync", "private async Task<CommandResult<WorkspaceSaveReceipt>> ReadConditionCheckpointAsync(",
             "client.GetWorkspaceAsync(owner, id, token)", "client.GetWorkspaceAsync(CurrentOwner, id, token)"),
            (self.coordinator, "ReadConditionCheckpointAsync", "private async Task<CommandResult<WorkspaceSaveReceipt>> ReadConditionCheckpointAsync(",
             "observed.Outcome != WorkspaceOperationOutcome.Success", "false"),
            (self.coordinator, "ReadConditionCheckpointAsync", "private async Task<CommandResult<WorkspaceSaveReceipt>> ReadConditionCheckpointAsync(",
             "saved.SavedRevision != committed.ContentRevision", "false"),
            (self.native / "Sr5PlaytimeDamageWizardPage.cs", "ConfirmAsync", "private async Task ConfirmAsync(",
             "_reviewFrame,", "Coordinator.State,"),
            (self.native / "Sr5PlaytimeDamageWizardPage.cs", "ConfirmAsync", "private async Task ConfirmAsync(",
             "if (IsCurrentReview() && _journal == applied && ProjectCurrent() == observed)", "if (true)"),
        )
        for path, method, declaration, old, new in cases:
            with self.subTest(guard=old):
                source = self.original_read(path)
                body = inventory._csharp_method_source(path, method, declaration,
                    declaring_type=self.declaring_type(path))
                self.assertIsNotNone(body)
                self.assertIn(old, body)
                changed = source.replace(body, body.replace(old, new, 1), 1)
                with patch.object(inventory, "_read_text", side_effect=lambda p:
                                  changed if p == path else self.original_read(p)):
                    with self.assertRaises(AssertionError):
                        self.assert_damage_chain()

    def test_comments_strings_and_identifier_suffixes_cannot_supply_editor_guards(self):
        cases = (
            (self.presenter, "ApplyWorkspaceXmlMutationAsync", "private async Task ApplyWorkspaceXmlMutationAsync(",
             "if (expectedOwner.HasValue && boundClient is null)", "if (false)", self.primary),
            (self.presenter, "ApplyWorkspaceXmlMutationAsync", "private async Task ApplyWorkspaceXmlMutationAsync(",
             "observeCanonical?.Invoke(replacementResult);", "return replacementResult;", self.condition),
            (self.condition_presenter, "ApplyConditionMonitorMutationAsync", "private async Task ApplyConditionMonitorMutationAsync(",
             "if (_client is IOwnerBoundWorkspaceProjectionClient bound)", "if (false)", self.condition),
        )
        for path, method, declaration, marker, replacement, check in cases:
            for decoy in ("// " + marker + "\n", "/* " + marker + " */ ",
                          "string decoy = " + json.dumps(marker) + "; ",
                          'string decoy = @"' + marker.replace('"', '""') + '"; '):
                with self.subTest(method=method, decoy=decoy):
                    self.reject_change(path, method, declaration, marker, decoy + replacement, check)
        for method in ("GetWorkspaceAsync", "ReplaceWorkspaceDocumentAsync"):
            for check in (self.primary, self.condition):
                with self.subTest(method=method, check=check.__name__):
                    self.reject_change(self.presenter, "ApplyWorkspaceXmlMutationAsync",
                        "private async Task ApplyWorkspaceXmlMutationAsync(",
                        "boundClient." + method + "(", "unboundClient." + method + "(", check)

    def test_empty_interfaces_cannot_borrow_commented_or_quoted_contracts(self):
        for filename, declaring, checks in (
            (UI_FILES[0], "public interface IOwnerBoundWorkspaceMutationPresenter",
             (self.primary, self.condition)),
            (UI_FILES[1], "public interface IOwnerBoundWorkspacePersistencePresenter",
             (lambda: inventory._owner_bound_editor_save_guarded(FORWARD),)),
        ):
            interface = FORWARD / filename
            original = self.original_read(interface)
            contract = inventory._csharp_declaring_type_source(original, declaring)[0]
            empty = declaring + " { }\n"
            for decoy in ("", "/*\n" + contract + "\n*/", "\n".join("// " + line for line in contract.splitlines()),
                          'class Decoy { const string Text = @"' + contract.replace('"', '""') + '"; }'):
                changed = original.replace(contract, empty + decoy, 1)
                with self.subTest(interface=filename, decoy=decoy[:20]), patch.object(inventory, "_read_text",
                        side_effect=lambda p: changed if p == interface else self.original_read(p)):
                    for check in checks:
                        self.assertFalse(check())

    def test_primary_arm_does_not_require_condition_partial_or_dispatch_parameters(self):
        is_file = Path.is_file
        with patch.object(Path, "is_file", lambda p: p != self.condition_presenter and is_file(p)):
            self.assertTrue(self.primary())
            self.assertFalse(self.condition())
        source = self.original_read(self.presenter)
        changed = source.replace("WorkspaceWizardAction? typedAction = null,", "")
        changed = changed.replace("ConditionReviewRead? conditionReview = null)", ")")
        self.assertNotEqual(source, changed)
        with patch.object(inventory, "_read_text", side_effect=lambda p:
                          changed if p == self.presenter else self.original_read(p)):
            self.assertTrue(self.primary())

    def test_condition_partial_is_hash_bound_and_referenced_for_phone_and_tablet(self):
        tree = ast.parse(SCRIPT.read_text())
        build = next(node for node in tree.body if isinstance(node, ast.FunctionDef) and node.name == "build_inventory")
        inputs = next(node for node in ast.walk(build) if isinstance(node, ast.Assign)
                      and any(isinstance(target, ast.Name) and target.id == "android_inputs" for target in node.targets))
        self.assertEqual(1, sum(isinstance(node, ast.Constant)
            and node.value == "CharacterOverviewPresenter.ConditionMonitor.cs" for node in ast.walk(inputs.value)))
        mapping = next(node for node in tree.body if isinstance(node, ast.FunctionDef) and node.name == "_known_phone_mapping")
        condition_refs = []
        for node in ast.walk(mapping):
            if isinstance(node, ast.Dict):
                for key, value in zip(node.keys, node.values):
                    if isinstance(key, ast.Constant) and key.value == "sourceRefs" and isinstance(value, ast.List):
                        refs = [entry.value for entry in value.elts if isinstance(entry, ast.Constant)]
                        if "chummer-presentation/Chummer.Presentation/Overview/ConditionMonitorEditorState.cs" in refs:
                            self.assertEqual(len(value.elts), len(refs))
                            condition_refs.append(refs)
        self.assertEqual(2, len(condition_refs))
        for refs in condition_refs:
            self.assertEqual(1, refs.count("chummer-presentation/" + UI_FILES[4]))

    def test_absent_legacy_and_core_roots_do_not_grant_primary_arm_coverage(self):
        payload = json.loads((REPO / "docs/ANDROID_CHUMMER5_EDITABILITY_INVENTORY.generated.json").read_text())
        rows = [row for row in payload["rows"] if row["phone"]["surface"] == "PrimaryArmPage"]
        self.assertTrue(rows)
        arguments = {name: {} if name in {"condition_e2e_receipts", "contact_pet_e2e_receipts"} else None
            for name in list(inspect.signature(inventory._known_phone_mapping).parameters)[4:]}
        with tempfile.TemporaryDirectory() as directory, patch.object(inventory, "REPO_ROOT", ANDROID):
            for row in rows:
                with self.subTest(row=row["id"]):
                    mapped = inventory._known_phone_mapping(row, Path(directory) / "legacy", FORWARD,
                        Path(directory) / "core", **arguments)
                    self.assertIsNotNone(mapped)
                    self.assertEqual("missing", mapped["status"])
                    self.assertFalse(mapped.get("completionProven", False))

    def test_dashboard_and_career_mappings_require_verified_legacy_source(self):
        payload = json.loads((ANDROID / "docs/ANDROID_CHUMMER5_EDITABILITY_INVENTORY.generated.json").read_text())
        rows = [row for row in payload["rows"] if row["phone"]["surface"] == "ConditionMonitorEditPage"
                and ("ConditionMonitorUserControl.Designer.cs::" in row["id"]
                     or "CharacterCareer.cs::Chummer.CharacterCareer::runtime::cb@" in row["id"])]
        self.assertEqual(5, len(rows))
        arguments = {name: {} if name in {"condition_e2e_receipts", "contact_pet_e2e_receipts"} else None
                     for name in list(inspect.signature(inventory._known_phone_mapping).parameters)[4:]}
        with tempfile.TemporaryDirectory() as directory, patch.object(inventory, "REPO_ROOT", ANDROID):
            for row in rows:
                with self.subTest(row=row["id"]):
                    self.assertIsNone(inventory._known_phone_mapping(
                        row, Path(directory) / "missing", FORWARD, WORKSPACE / "chummer-core-engine", **arguments))

    def test_new_interface_inputs_are_hash_bound_and_existing_rows_keep_evidence_boundary(self):
        # Inspect the real list, not unrelated source markers; do not generate an inventory.
        tree = ast.parse(SCRIPT.read_text())
        build = next(node for node in tree.body if isinstance(node, ast.FunctionDef) and node.name == "build_inventory")
        assignment = next(node for node in ast.walk(build) if isinstance(node, ast.Assign)
                          and any(isinstance(target, ast.Name) and target.id == "android_inputs" for target in node.targets))
        for filename in ("IOwnerBoundWorkspaceMutationClient.cs", "IOwnerBoundWorkspacePersistenceClient.cs"):
            self.assertEqual(1, sum(isinstance(node, ast.Constant) and node.value == filename for node in ast.walk(assignment.value)))
        payload = json.loads((ANDROID / "docs/ANDROID_CHUMMER5_EDITABILITY_INVENTORY.generated.json").read_text())
        rows = [row for row in payload["rows"] if row["phone"]["surface"] in {"PrimaryArmPage", "ConditionMonitorEditPage"}]
        self.assertEqual(55, len(rows))
        arguments = {name: {} if name in {"condition_e2e_receipts", "contact_pet_e2e_receipts"} else None
                     for name in list(inspect.signature(inventory._known_phone_mapping).parameters)[4:]}
        # Test-only forward input: this never writes generated status or substitutes
        # for the declared c86 graph in the checked-in authority.
        with patch.object(inventory, "REPO_ROOT", ANDROID):
            for row in rows:
                with self.subTest(row=row["id"]):
                    mapped = inventory._known_phone_mapping(row, WORKSPACE / "chummer5a", FORWARD,
                        WORKSPACE / "chummer-core-engine", **arguments)
                    self.assertEqual("implemented_pending_emulator", mapped["status"])
                    self.assertEqual("scripted_not_executed", mapped["e2e"]["status"])
                    self.assertFalse(mapped.get("completionProven", False))
                    self.assertIn("chummer-presentation/" + UI_FILES[0], mapped["sourceRefs"])


if __name__ == "__main__":
    unittest.main()
