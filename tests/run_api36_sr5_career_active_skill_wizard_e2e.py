#!/usr/bin/env python3
"""Prove the staged SR5 Career Active-Skill wizard on a physical API 36 phone."""

from __future__ import annotations

import argparse
from dataclasses import dataclass
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import stat
import subprocess
import sys
import tempfile
import time
import uuid
import xml.etree.ElementTree as ET
import zipfile

import run_api36_career_active_skill_advance_e2e as leaf
import run_api36_editing_e2e as shared
from api36_physical_build_provenance import load_and_verify_manifest


CHECKPOINT_KEY = "sr5.career.active-skill.draft.v1"
CHOOSE_ROUTE = "sr5-career/advancement/active-skill/choose"
REVIEW_ROUTE = "sr5-career/advancement/active-skill/review"
RECEIPT_ROUTE = "sr5-career/advancement/active-skill/receipt"
REVIEW_METRIC_LABELS_BY_LANGUAGE = {
    "en": ("Skill", "Rating", "Karma", "Expense", "Date", "Undo type", "Skill identity", "Source identity", "Expense identity"),
    "de": ("Fertigkeit", "Stufe", "Karma", "Ausgabe", "Datum", "Rücknahmetyp", "Fertigkeitsidentität", "Quellenidentität", "Ausgabenidentität"),
    "es": ("Habilidad", "Nivel", "Karma", "Gasto", "Fecha", "Tipo de deshacer", "Identidad de habilidad", "Identidad de fuente", "Identidad del gasto"),
}
RECEIPT_METRIC_LABELS_BY_LANGUAGE = {
    "en": ("Skill", "Rating", "Karma spent", "Saved Karma", "Saved revision", "Expense identity", "Expense date", "Expense reason", "Expense type", "Refund", "Career visible", "Karma undo type", "Nuyen undo type", "Undo object", "Undo quantity", "Undo extra"),
    "de": ("Fertigkeit", "Stufe", "Ausgegebenes Karma", "Gespeichertes Karma", "Gespeicherte Revision", "Ausgabenidentität", "Ausgabedatum", "Ausgabengrund", "Ausgabentyp", "Rückerstattung", "In Karriere sichtbar", "Karma-Rücknahmetyp", "Nuyen-Rücknahmetyp", "Rücknahmeobjekt", "Rücknahmemenge", "Rücknahmezusatz"),
    "es": ("Habilidad", "Nivel", "Karma gastado", "Karma guardado", "Revisión guardada", "Identidad del gasto", "Fecha del gasto", "Motivo del gasto", "Tipo de gasto", "Reembolso", "Visible en carrera", "Tipo de deshacer Karma", "Tipo de deshacer Nuyen", "Objeto de deshacer", "Cantidad de deshacer", "Extra de deshacer"),
}
TECHNICAL_DETAILS_LABELS_BY_LANGUAGE = {
    "en": ("Show technical details", "Hide technical details"),
    "de": ("Technische Details anzeigen", "Technische Details ausblenden"),
    "es": ("Mostrar detalles técnicos", "Ocultar detalles técnicos"),
}
LOWER_SHA256 = re.compile(r"^[0-9a-f]{64}$")
LOWER_GIT_REVISION = re.compile(r"^[0-9a-f]{40}$")
DOTNET_UNSPECIFIED_DATE = re.compile(
    r"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}"
    r"(?:\.[0-9]{1,7})?$"
)
RECEIPT_BINDING = re.compile(
    r"^skill (?P<skill>[0-9a-f-]{36}) · source (?P<source>[0-9a-f-]{36}) · "
    r"source digest (?P<source_digest>[0-9a-f]{64}) · "
    r"reviewed rule (?P<reviewed_rule>[0-9a-f]{64}) · "
    r"loaded rule (?P<loaded_rule>[0-9a-f]{64}) · "
    r"loaded quote (?P<loaded_quote>[0-9a-f]{64}) · "
    r"owner (?P<owner>[0-9a-f-]{36}) · action (?P<action>[0-9a-f-]{36})$"
)
RECEIPT_SCHEMA = "chummer.android.sr5-career-active-skill-physical-e2e/v1"
DISPOSABLE_DEVICE_FLAG = "--allow-destructive-disposable-device"
SAFE_FIXTURE_BASENAME = re.compile(
    r"^[A-Za-z0-9][A-Za-z0-9._-]{0,126}\.chum5$"
)
SAFE_REMOTE_PATH = re.compile(
    r"^(?:/sdcard/Download/[A-Za-z0-9][A-Za-z0-9._-]{0,126}\.chum5"
    r"|/data/local/tmp/[A-Za-z0-9][A-Za-z0-9._-]{0,126})$"
)
SAFE_ADB_SERIAL = re.compile(r"^[A-Za-z0-9][A-Za-z0-9._:-]{0,127}$")
CHECKPOINT_FIELDS = {
    "SchemaVersion",
    "Version",
    "RouteId",
    "Kind",
    "WorkspaceId",
    "OwnerId",
    "ExpectedContentRevision",
    "SkillId",
    "SourceSkillId",
    "LogicalRevision",
    "SourceRevision",
    "RuleDigest",
    "SkillName",
    "SkillCategory",
    "BasePoints",
    "PreviousKarmaPoints",
    "RatingMaximum",
    "ActionId",
    "ExpenseDateLocal",
    "ExpenseAmount",
    "ExpenseReason",
    "ExpenseType",
    "ExpenseRefund",
    "ExpenseForceCareerVisible",
    "KarmaUndoType",
    "NuyenUndoType",
    "UndoObjectId",
    "UndoQuantity",
    "UndoExtra",
    "PreviousRating",
    "TargetRating",
    "SavedKarma",
    "IdempotencyKey",
    "Phase",
}
CHECKPOINT_EXACT_VALUES = {
    "SchemaVersion": 3,
    "RouteId": REVIEW_ROUTE,
    "Kind": 0,
    "SkillId": leaf.SKILL_ID,
    "SourceSkillId": leaf.SOURCE_SKILL_ID,
    "SkillName": "Pilot Ground Craft",
    "SkillCategory": "Vehicle Active",
    "BasePoints": 2,
    "PreviousKarmaPoints": 1,
    "RatingMaximum": 12,
    "ExpenseAmount": -8,
    "ExpenseReason": "Active Skill Pilot Ground Craft 3 -> 4",
    "ExpenseType": "Karma",
    "ExpenseRefund": False,
    "ExpenseForceCareerVisible": False,
    "KarmaUndoType": "ImproveSkill",
    "NuyenUndoType": "AddCyberware",
    "UndoObjectId": leaf.SKILL_ID,
    "UndoQuantity": 0,
    "UndoExtra": "",
    "PreviousRating": 3,
    "TargetRating": 4,
    "SavedKarma": 12,
}


@dataclass(frozen=True)
class CheckpointSnapshot:
    payload: dict[str, object]
    serialized_sha256: str
    saved_quote: str | None = None


def object_without_duplicates(pairs: list[tuple[str, object]]) -> dict[str, object]:
    result: dict[str, object] = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f"duplicate JSON key: {key}")
        result[key] = value
    return result


def canonical_json_sha256(value: object) -> str:
    encoded = json.dumps(
        value,
        allow_nan=False,
        ensure_ascii=False,
        separators=(",", ":"),
        sort_keys=True,
    ).encode("utf-8")
    return hashlib.sha256(encoded).hexdigest()


def locate_explicit_receipt(argv: list[str]) -> Path:
    values: list[str] = []
    index = 0
    while index < len(argv):
        argument = argv[index]
        if argument == "--receipt":
            if index + 1 >= len(argv) or argv[index + 1].startswith("-"):
                raise RuntimeError("--receipt requires one explicit absolute path")
            values.append(argv[index + 1])
            index += 2
            continue
        if argument.startswith("--receipt="):
            values.append(argument.partition("=")[2])
        index += 1
    if len(values) != 1 or not values[0]:
        raise RuntimeError("Exactly one explicit --receipt path is required")
    raw_path = values[0]
    if "\x00" in raw_path:
        raise RuntimeError("--receipt contains a NUL byte")
    path = Path(raw_path)
    if (
        not path.is_absolute()
        or str(path) != raw_path
        or any(part in {".", ".."} for part in raw_path.split("/"))
    ):
        raise RuntimeError("--receipt must be an absolute normalized path")
    return path


def reject_symlink_components(path: Path, *, label: str) -> None:
    if not path.is_absolute():
        raise RuntimeError(f"{label} must be an absolute path")
    current = Path(path.anchor)
    for part in path.parts[1:]:
        current /= part
        try:
            mode = os.lstat(current).st_mode
        except FileNotFoundError:
            continue
        if stat.S_ISLNK(mode):
            raise RuntimeError(f"{label} contains a symlink component: {current}")


def prepare_receipt_target(path: Path) -> None:
    reject_symlink_components(path, label="Receipt path")
    path.parent.mkdir(parents=True, exist_ok=True)
    reject_symlink_components(path, label="Receipt path")
    try:
        mode = os.lstat(path).st_mode
    except FileNotFoundError:
        return
    if not stat.S_ISREG(mode):
        raise RuntimeError("Receipt target must be a regular non-symlink file")
    path.unlink()


def write_receipt_atomically(path: Path, receipt: dict[str, object]) -> None:
    reject_symlink_components(path, label="Receipt path")
    encoded = (json.dumps(receipt, indent=2, sort_keys=True) + "\n").encode("utf-8")
    temporary_name: str | None = None
    try:
        with tempfile.NamedTemporaryFile(
            mode="wb",
            dir=path.parent,
            prefix=f".{path.name}.",
            delete=False,
        ) as stream:
            temporary_name = stream.name
            os.fchmod(stream.fileno(), 0o600)
            stream.write(encoded)
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(temporary_name, path)
        reject_symlink_components(path, label="Receipt path")
    finally:
        if temporary_name is not None:
            Path(temporary_name).unlink(missing_ok=True)


def safe_fixture_basename(path: Path) -> str:
    name = path.name
    if SAFE_FIXTURE_BASENAME.fullmatch(name) is None:
        raise RuntimeError(
            "Career fixture basename must match the safe ASCII *.chum5 grammar"
        )
    return name


def path_is_within(path: Path, root: Path) -> bool:
    try:
        return os.path.commonpath((os.fspath(path), os.fspath(root))) == os.fspath(root)
    except ValueError:
        return False


def git_toplevel(repository: Path) -> Path:
    output = subprocess.run(
        ["git", "rev-parse", "--show-toplevel"],
        cwd=repository,
        check=True,
        capture_output=True,
        text=True,
        timeout=30,
    ).stdout.strip()
    root = Path(output)
    if not root.is_absolute():
        raise RuntimeError(f"Git toplevel is not absolute: {repository}")
    return root


def validate_external_output_path(
    path: Path,
    *,
    label: str,
    repository_roots: tuple[Path, ...],
    expect_directory: bool,
) -> None:
    if not path.is_absolute() or any(
        part in {".", ".."} for part in os.fspath(path).split("/")
    ):
        raise RuntimeError(f"{label} must be an absolute normalized path")
    reject_symlink_components(path, label=label)
    for root in repository_roots:
        if path_is_within(path, root):
            raise RuntimeError(f"{label} must be outside every source worktree")
    try:
        mode = os.lstat(path).st_mode
    except FileNotFoundError:
        return
    expected = stat.S_ISDIR(mode) if expect_directory else stat.S_ISREG(mode)
    if not expected:
        kind = "directory" if expect_directory else "regular file"
        raise RuntimeError(f"{label} must be a non-symlink {kind}")


def validate_output_layout(*, receipt: Path, evidence: Path) -> None:
    """Require separate output trees so evidence activity cannot collide with receipt."""
    if (
        receipt == evidence
        or path_is_within(receipt, evidence)
        or path_is_within(evidence, receipt)
    ):
        raise RuntimeError(
            "Receipt file and evidence directory must be separate non-overlapping "
            "paths; sibling outputs are allowed"
        )


def source_repository_roots(
    *,
    android_root: Path,
    workspace_root: Path,
) -> tuple[Path, ...]:
    return (
        git_toplevel(android_root),
        git_toplevel(workspace_root / "chummer-core-engine"),
        git_toplevel(workspace_root / "chummer-presentation"),
    )


def canonical_guid(value: object, label: str) -> str:
    if not isinstance(value, str):
        raise RuntimeError(f"{label} is not a typed GUID string")
    try:
        parsed = uuid.UUID(value)
    except (AttributeError, ValueError) as error:
        raise RuntimeError(f"{label} is not a GUID") from error
    canonical = str(parsed)
    if parsed.int == 0 or value != canonical:
        raise RuntimeError(f"{label} is not one canonical nonempty GUID")
    return canonical


def dotnet_roundtrip_unspecified(value: str) -> str:
    if DOTNET_UNSPECIFIED_DATE.fullmatch(value) is None:
        raise RuntimeError("Checkpoint expense date is not an unspecified local timestamp")
    parsed = datetime.fromisoformat(value)
    if parsed.tzinfo is not None:
        raise RuntimeError("Checkpoint expense date unexpectedly contains an offset")
    return parsed.strftime("%Y-%m-%dT%H:%M:%S.%f") + "0"


def expected_idempotency_key(checkpoint: dict[str, object]) -> str:
    expense_date = dotnet_roundtrip_unspecified(str(checkpoint["ExpenseDateLocal"]))
    values = (
        checkpoint["RouteId"],
        checkpoint["OwnerId"],
        checkpoint["WorkspaceId"],
        checkpoint["ExpectedContentRevision"],
        checkpoint["ActionId"],
        f'{checkpoint["SkillId"]}:{checkpoint["SourceSkillId"]}',
        checkpoint["LogicalRevision"],
        checkpoint["SourceRevision"],
        checkpoint["RuleDigest"],
        checkpoint["SkillName"],
        checkpoint["SkillCategory"],
        checkpoint["BasePoints"],
        checkpoint["PreviousKarmaPoints"],
        checkpoint["RatingMaximum"],
        expense_date,
        checkpoint["ExpenseAmount"],
        checkpoint["ExpenseReason"],
        checkpoint["ExpenseType"],
        str(checkpoint["ExpenseRefund"]),
        str(checkpoint["ExpenseForceCareerVisible"]),
        checkpoint["KarmaUndoType"],
        checkpoint["NuyenUndoType"],
        checkpoint["UndoObjectId"],
        checkpoint["UndoQuantity"],
        checkpoint["UndoExtra"],
        checkpoint["PreviousRating"],
        checkpoint["TargetRating"],
        checkpoint["SavedKarma"],
    )
    return hashlib.sha256(
        "\n".join(str(value) for value in values).encode("utf-8")
    ).hexdigest()


def validate_checkpoint(
    checkpoint: dict[str, object],
    *,
    workspace_id: str,
    expected_content_revision: int,
    phase: int,
    version: int,
) -> None:
    if set(checkpoint) != CHECKPOINT_FIELDS:
        raise RuntimeError(
            "Career checkpoint fields are not exact: "
            f"expected={sorted(CHECKPOINT_FIELDS)!r}, actual={sorted(checkpoint)!r}"
        )
    expected = {
        **CHECKPOINT_EXACT_VALUES,
        "Version": version,
        "WorkspaceId": workspace_id,
        "ExpectedContentRevision": expected_content_revision,
        "Phase": phase,
    }
    for field, value in expected.items():
        if checkpoint[field] != value or type(checkpoint[field]) is not type(value):
            raise RuntimeError(
                f"Career checkpoint {field} is not exact: "
                f"expected {value!r}, got {checkpoint[field]!r}"
            )

    canonical_guid(checkpoint["OwnerId"], "Checkpoint owner identity")
    canonical_guid(checkpoint["ActionId"], "Checkpoint action/expense identity")
    for field in ("LogicalRevision", "SourceRevision", "RuleDigest"):
        value = checkpoint[field]
        if not isinstance(value, str) or LOWER_SHA256.fullmatch(value) is None:
            raise RuntimeError(f"Career checkpoint {field} is not canonical SHA-256")
    if checkpoint["IdempotencyKey"] != expected_idempotency_key(checkpoint):
        raise RuntimeError("Career checkpoint idempotency digest is not exact")


def applied_checkpoint(document: dict[str, object]) -> tuple[dict[str, object], str]:
    """Check the stored purchase against this fixture before reading the UI."""
    if (set(document) != {"AppliedReceiptSchemaVersion", "Checkpoint", "Receipt"}
            or type(document["AppliedReceiptSchemaVersion"]) is not int
            or document["AppliedReceiptSchemaVersion"] != 1):
        raise RuntimeError("The Applied receipt envelope is missing or unsupported")
    checkpoint, receipt = document["Checkpoint"], document["Receipt"]
    if (not isinstance(checkpoint, dict) or set(checkpoint) != CHECKPOINT_FIELDS
            or not isinstance(receipt, dict)
            or not isinstance(checkpoint["WorkspaceId"], str)
            or type(checkpoint["ExpectedContentRevision"]) is not int):
        raise RuntimeError("The Applied checkpoint or receipt is malformed")
    revision = checkpoint["ExpectedContentRevision"]
    validate_checkpoint(
        checkpoint, workspace_id=checkpoint["WorkspaceId"],
        expected_content_revision=revision, phase=2, version=3,
    )
    quote = receipt.get("LogicalRevision")
    if (not isinstance(quote, str) or LOWER_SHA256.fullmatch(quote) is None
            or quote == checkpoint["LogicalRevision"]):
        raise RuntimeError("The Applied receipt has no fresh saved quote")
    shared_fields = (
        "OwnerId", "ActionId", "IdempotencyKey", "SkillId", "SourceSkillId",
        "SkillName", "SkillCategory", "BasePoints", "RatingMaximum", "PreviousRating",
        "SavedKarma", "ExpenseDateLocal", "ExpenseReason", "ExpenseType", "ExpenseRefund",
        "ExpenseForceCareerVisible", "KarmaUndoType", "NuyenUndoType", "UndoObjectId",
        "UndoQuantity", "UndoExtra", "RuleDigest", "SourceRevision",
    )
    expected = {
        **{key: checkpoint[key] for key in shared_fields},
        "RouteId": RECEIPT_ROUTE,
        "WorkspaceId": {"Value": checkpoint["WorkspaceId"]},
        "PreviousContentRevision": revision,
        "SavedContentRevision": revision + 1,
        "SavedSkillKarmaPoints": checkpoint["PreviousKarmaPoints"] + 1,
        "SavedRating": checkpoint["TargetRating"],
        "KarmaCost": -checkpoint["ExpenseAmount"],
        "ExpenseId": checkpoint["ActionId"],
        "ReviewedRuleDigest": checkpoint["RuleDigest"],
        "LogicalRevision": quote,
        # The unmodified Pilot Ground Craft fixture advances from 3 to 4
        # and has 12 Karma remaining for the next 10-Karma rating.
        "NextKarmaCost": 10,
        "CanAdvanceAgain": True,
        "NextAdvanceBlocker": 0,
    }
    if set(receipt) != set(expected) or any(
        type(receipt[key]) is not type(value) or receipt[key] != value
        for key, value in expected.items()
    ):
        raise RuntimeError("The retained receipt does not match the reviewed purchase")
    return checkpoint, quote


def read_checkpoint(device: shared.Device, *, required: bool = True) -> CheckpointSnapshot | None:
    listing = device.shell(
        "run-as",
        shared.PACKAGE,
        "find",
        "shared_prefs",
        "-type",
        "f",
        "-name",
        "*.xml",
    )
    matches: list[str] = []
    for path in (line.strip() for line in listing.splitlines() if line.strip()):
        raw = device.run(
            "exec-out",
            "run-as",
            shared.PACKAGE,
            "cat",
            path,
        ).stdout
        try:
            root = ET.fromstring(raw)
        except ET.ParseError as error:
            raise RuntimeError(f"Shared-preference file is malformed: {path}") from error
        matches.extend(
            element.text or ""
            for element in root.findall("string")
            if element.get("name") == CHECKPOINT_KEY
        )
    if not matches:
        if required:
            raise RuntimeError("The durable SR5 Career checkpoint is missing")
        return None
    if len(matches) != 1 or not matches[0]:
        raise RuntimeError(
            f"Expected one durable SR5 Career checkpoint, got {len(matches)}"
        )
    serialized = matches[0]
    try:
        parsed = json.loads(serialized, object_pairs_hook=object_without_duplicates)
    except (json.JSONDecodeError, ValueError) as error:
        raise RuntimeError("The durable SR5 Career checkpoint is not strict JSON") from error
    if not isinstance(parsed, dict):
        raise RuntimeError("The durable SR5 Career checkpoint is not an object")
    saved_quote = None
    if "AppliedReceiptSchemaVersion" in parsed or parsed.get("Phase") == 2:
        # This fresh purchase must retain the new receipt. Do not silently
        # accept an old flat Applied record as proof of the new writer.
        parsed, saved_quote = applied_checkpoint(parsed)
    return CheckpointSnapshot(
        parsed,
        hashlib.sha256(serialized.encode("utf-8")).hexdigest(),
        saved_quote,
    )


def require_same_action(
    reviewed: dict[str, object],
    applied: dict[str, object],
) -> None:
    changing = {"Version", "Phase"}
    reviewed_action = {
        key: value for key, value in reviewed.items() if key not in changing
    }
    applied_action = {
        key: value for key, value in applied.items() if key not in changing
    }
    if applied_action != reviewed_action:
        raise RuntimeError("Applied checkpoint does not bind the exact reviewed action")


def wait_exact_route(
    device: shared.Device,
    route: str,
    *,
    timeout: int = 90,
) -> shared.UiNode:
    return device.wait_for_single_exact_accessibility_value(
        route,
        timeout=timeout,
        evidence_prefix="sr5-career-route",
        surface_name="SR5 Career route",
    )


def tap_exact_route(device: shared.Device, route: str, *, timeout: int = 90) -> None:
    node = wait_exact_route(device, route, timeout=timeout)
    if not device.node_has_tappable_bounds(node):
        device.capture("sr5-career-route-not-tappable")
        raise RuntimeError(f"Exact SR5 Career route is not tappable: {route}")
    x, y = node.center
    device.shell("input", "tap", str(x), str(y))


def open_choose(device: shared.Device) -> None:
    shared.open_build(device, "phone")
    shared.reset_scroll_to_top(device, swipes=16)
    device.tap_bidirectional(
        "build-sr5-career-wizard",
        timeout=120,
        backward_scrolls=16,
        forward_scrolls=48,
        scroll_distance_ratio=0.18,
        exact_resource_id=True,
    )
    wait_exact_route(device, "sr5-career", timeout=60)
    advancement_route = "sr5-career/advancement"
    tap_exact_route(device, advancement_route, timeout=60)
    wait_exact_route(device, advancement_route, timeout=60)
    device.tap_single_exact_resource_id(
        "sr5-career-action-active-skill",
        timeout=90,
        evidence_prefix="sr5-career-active-skill-action",
        surface_name="SR5 Career Active-Skill action",
    )
    wait_exact_route(device, CHOOSE_ROUTE, timeout=120)


def assert_initial_quote(device: shared.Device) -> None:
    picker = device.wait_for_single_exact_resource_id(
        "sr5-career-active-skill-picker",
        timeout=60,
        evidence_prefix="sr5-career-active-skill-picker",
        surface_name="SR5 Career Active-Skill picker",
    )
    if "Pilot Ground Craft" not in (picker.attributes.get("text") or ""):
        raise RuntimeError("The staged wizard did not choose the exact saved active skill")
    rating = device.wait_for_single_exact_resource_id(
        "sr5-career-active-skill-rating",
        timeout=30,
        evidence_prefix="sr5-career-active-skill-rating",
        surface_name="SR5 Career Active-Skill rating quote",
    )
    cost = device.wait_for_single_exact_resource_id(
        "sr5-career-active-skill-cost",
        timeout=30,
        evidence_prefix="sr5-career-active-skill-cost",
        surface_name="SR5 Career Active-Skill Karma quote",
    )
    if (rating.attributes.get("text") or "") != "Current 3 · after 4 · maximum 12":
        raise RuntimeError("The staged wizard rendered a non-exact initial rating quote")
    if (cost.attributes.get("text") or "") != "Cost 8 Karma · available 20 · after 12":
        raise RuntimeError("The staged wizard rendered a non-exact initial Karma quote")


def assert_successor_quote(device: shared.Device) -> None:
    rating = device.wait_for_single_exact_resource_id(
        "sr5-career-active-skill-rating",
        timeout=30,
        evidence_prefix="sr5-career-active-skill-successor-rating",
        surface_name="SR5 Career successor rating quote",
    )
    cost = device.wait_for_single_exact_resource_id(
        "sr5-career-active-skill-cost",
        timeout=30,
        evidence_prefix="sr5-career-active-skill-successor-cost",
        surface_name="SR5 Career successor Karma quote",
    )
    if (rating.attributes.get("text") or "") != "Current 4 · after 5 · maximum 12":
        raise RuntimeError("The staged wizard did not reload the exact saved rating")
    if (cost.attributes.get("text") or "") != "Cost 10 Karma · available 12 · after 2":
        raise RuntimeError("The staged wizard did not reload the next exact Karma quote")


def label_bound_value(
    device: shared.Device,
    label: str,
    *,
    swipes: int = 30,
) -> str:
    """Read one metric value horizontally bound to one exact visible label."""
    shared.reset_scroll_to_top(device, swipes=swipes)
    for _ in range(swipes + 1):
        nodes = device.hierarchy()
        labels = [node for node in nodes if node.attributes.get("text") == label]
        if len(labels) > 1:
            device.capture("sr5-career-metric-label-cardinality")
            raise RuntimeError(f"Receipt metric label {label!r} is ambiguous")
        if len(labels) == 1:
            label_node = labels[0]
            _, label_top, label_right, label_bottom = label_node.bounds
            values: list[shared.UiNode] = []
            for candidate in nodes:
                text = candidate.attributes.get("text", "")
                if not text or candidate is label_node:
                    continue
                left, top, right, bottom = candidate.bounds
                vertically_overlaps = top < label_bottom and bottom > label_top
                if vertically_overlaps and left >= label_right and right > left:
                    values.append(candidate)
            if len(values) != 1:
                device.capture("sr5-career-metric-value-cardinality")
                raise RuntimeError(
                    f"Receipt metric {label!r} has {len(values)} bound values; expected one"
                )
            return values[0].attributes["text"]
        device.swipe_up(distance_ratio=0.18)
        time.sleep(0.35)
    device.capture("sr5-career-metric-label-missing")
    raise RuntimeError(f"Receipt metric label {label!r} was not rendered")


def localized_metric_labels(
    device: shared.Device,
    contract_id: str,
    labels_by_language: dict[str, tuple[str, ...]],
) -> tuple[str, ...]:
    binding = getattr(device, "_phone_ui_locale_binding", None)
    locale_tag = (
        binding.locale_tag
        if isinstance(binding, shared.PhoneUiLocaleBinding)
        else "en-US"
    )
    language = shared.supported_phone_ui_language(locale_tag)
    resolved = shared.resolve_localized_ui_labels(
        contract_id=contract_id,
        locale_tag=locale_tag,
        observed_labels=labels_by_language[language],
        labels_by_language=labels_by_language,
    )
    return tuple(str(label) for label in resolved["expectedLabels"])


def require_technical_details_expanded(
    device: shared.Device,
    toggle_id: str,
    *,
    swipes: int,
) -> None:
    """Expand once only when NativeTheme reports hidden technical content."""
    collapsed, expanded = localized_metric_labels(
        device,
        "sr5-career-active-skill-technical-details",
        TECHNICAL_DETAILS_LABELS_BY_LANGUAGE,
    )
    toggle = device.wait_exact_resource_id_bidirectional(
        toggle_id,
        timeout=90,
        backward_scrolls=swipes,
        forward_scrolls=swipes,
        scroll_distance_ratio=0.18,
        evidence_prefix=toggle_id,
        surface_name="SR5 Career technical details toggle",
        require_tappable=True,
    )
    # Proof-instrumented builds already expose these panels. Never collapse them.
    if toggle.attributes.get("text") == expanded:
        return
    if toggle.attributes.get("text") != collapsed:
        device.capture(f"{toggle_id}-state-invalid")
        raise RuntimeError(f"Technical details toggle {toggle_id!r} has an unknown state")
    x, y = toggle.center
    device.shell("input", "tap", str(x), str(y))
    deadline = time.monotonic() + 30
    while time.monotonic() < deadline:
        toggle = device.wait_for_single_exact_resource_id(
            toggle_id,
            timeout=30,
            deadline=deadline,
            evidence_prefix=toggle_id,
            surface_name="SR5 Career expanded technical details toggle",
        )
        if not device.node_has_tappable_bounds(toggle, deadline=deadline):
            break
        if toggle.attributes.get("text") == expanded:
            return
        if toggle.attributes.get("text") != collapsed:
            break
        time.sleep(0.35)
    device.capture(f"{toggle_id}-not-expanded")
    raise RuntimeError(f"Technical details panel {toggle_id!r} did not visibly expand")


def read_exact_receipt_binding(
    device: shared.Device,
    *,
    swipes: int = 30,
) -> dict[str, str]:
    shared.reset_scroll_to_top(device, swipes=swipes)
    for _ in range(swipes + 1):
        matches = [
            match
            for node in device.hierarchy()
            if (match := RECEIPT_BINDING.fullmatch(
                node.attributes.get("text", "")
            )) is not None
        ]
        if len(matches) > 1:
            device.capture("sr5-career-receipt-binding-cardinality")
            raise RuntimeError("Receipt digest/identity binding is ambiguous")
        if len(matches) == 1:
            return matches[0].groupdict()
        device.swipe_up(distance_ratio=0.18)
        time.sleep(0.35)
    device.capture("sr5-career-receipt-binding-missing")
    raise RuntimeError("Receipt digest/identity binding was not rendered")


def require_review_text(
    device: shared.Device,
    checkpoint: dict[str, object],
) -> None:
    wait_exact_route(device, REVIEW_ROUTE)
    require_technical_details_expanded(
        device, "sr5-career-active-skill-review-details-toggle", swipes=18,
    )
    expected_values = (
        "Pilot Ground Craft",
        "3 → 4",
        "20 → 12",
        "Active Skill Pilot Ground Craft 3 -> 4",
        dotnet_roundtrip_unspecified(str(checkpoint["ExpenseDateLocal"])),
        "ImproveSkill",
        str(checkpoint["SkillId"]),
        str(checkpoint["SourceSkillId"]),
        str(checkpoint["ActionId"]),
    )
    labels = localized_metric_labels(
        device,
        "sr5-career-active-skill-review-metrics",
        REVIEW_METRIC_LABELS_BY_LANGUAGE,
    )
    for label, expected in zip(labels, expected_values, strict=True):
        actual = label_bound_value(device, label, swipes=18)
        if actual != expected:
            raise RuntimeError(
                f"Review metric {label!r} differs: expected {expected!r}, got {actual!r}"
            )
    device.wait_exact_resource_id_bidirectional(
        "sr5-career-active-skill-apply",
        timeout=90,
        backward_scrolls=18,
        forward_scrolls=18,
        scroll_distance_ratio=0.18,
        evidence_prefix="sr5-career-active-skill-apply",
        surface_name="SR5 Career Active-Skill apply control",
    )


def require_receipt_text(
    device: shared.Device,
    checkpoint: dict[str, object],
) -> dict[str, str]:
    wait_exact_route(device, RECEIPT_ROUTE)
    require_technical_details_expanded(
        device, "sr5-career-active-skill-receipt-details-toggle", swipes=30,
    )
    expected_values = (
        "Pilot Ground Craft",
        "3 → 4",
        "8",
        "12",
        str(int(checkpoint["ExpectedContentRevision"]) + 1),
        str(checkpoint["ActionId"]),
        dotnet_roundtrip_unspecified(
            str(checkpoint["ExpenseDateLocal"])
        ),
        "Active Skill Pilot Ground Craft 3 -> 4",
        "Karma",
        "False",
        "False",
        "ImproveSkill",
        "AddCyberware",
        leaf.SKILL_ID,
        "0",
        "—",
    )
    labels = localized_metric_labels(
        device,
        "sr5-career-active-skill-receipt-metrics",
        RECEIPT_METRIC_LABELS_BY_LANGUAGE,
    )
    for label, expected in zip(labels, expected_values, strict=True):
        actual = label_bound_value(device, label)
        if actual != expected:
            raise RuntimeError(
                f"Receipt metric {label!r} differs: expected {expected!r}, got {actual!r}"
            )
    device.wait_exact_resource_id_bidirectional(
        "sr5-career-active-skill-receipt-acknowledge",
        timeout=90,
        backward_scrolls=30,
        forward_scrolls=30,
        scroll_distance_ratio=0.18,
        evidence_prefix="sr5-career-receipt-acknowledge",
        surface_name="SR5 Career receipt acknowledgement control",
    )
    binding = read_exact_receipt_binding(device)
    expected_binding = {
        "skill": str(checkpoint["SkillId"]),
        "source": str(checkpoint["SourceSkillId"]),
        "source_digest": str(checkpoint["SourceRevision"]),
        "reviewed_rule": str(checkpoint["RuleDigest"]),
        "loaded_rule": str(checkpoint["RuleDigest"]),
        "owner": str(checkpoint["OwnerId"]),
        "action": str(checkpoint["ActionId"]),
    }
    for field, expected in expected_binding.items():
        if binding[field] != expected:
            raise RuntimeError(
                f"Receipt typed binding {field} differs: "
                f"expected {expected!r}, got {binding[field]!r}"
            )
    if binding["loaded_quote"] == checkpoint["LogicalRevision"]:
        raise RuntimeError("Fresh saved receipt reused the reviewed logical revision")
    return binding


def git_revision(repository: Path, *, expected: str | None = None) -> str:
    completed = subprocess.run(
        ["git", "rev-parse", "HEAD"],
        cwd=repository,
        check=True,
        capture_output=True,
        text=True,
        timeout=30,
    )
    revision = completed.stdout.strip()
    if LOWER_GIT_REVISION.fullmatch(revision) is None:
        raise RuntimeError(f"Source revision is not one exact Git commit: {repository}")
    if expected is not None and revision != expected:
        raise RuntimeError(
            f"Source revision differs for {repository}: expected {expected}, got {revision}"
        )
    status = subprocess.run(
        ["git", "status", "--porcelain=v1", "--untracked-files=all"],
        cwd=repository,
        check=True,
        capture_output=True,
        text=True,
        timeout=30,
    ).stdout
    if status:
        raise RuntimeError(f"Source worktree is dirty: {repository}")
    return revision


def source_graph_snapshot(
    *,
    android_root: Path,
    core_root: Path,
    presentation_root: Path,
    apk: Path,
    expected_apk_sha256: str,
    expected_android_revision: str,
    expected_core_revision: str,
    expected_presentation_revision: str,
    source_paths: dict[str, Path],
) -> dict[str, object]:
    if LOWER_SHA256.fullmatch(expected_apk_sha256) is None:
        raise RuntimeError("Expected APK SHA-256 is not canonical")
    if LOWER_GIT_REVISION.fullmatch(expected_android_revision) is None:
        raise RuntimeError("Expected Android HEAD is not one exact commit")
    actual_apk_sha256 = shared.sha256(apk)
    if actual_apk_sha256 != expected_apk_sha256:
        raise RuntimeError(
            "APK SHA-256 differs from the caller-supplied expected artifact"
        )
    file_sha256 = {key: shared.sha256(path) for key, path in source_paths.items()}
    authority: dict[str, object] = {
        "expectedAndroidSourceRevision": expected_android_revision,
        "androidSourceRevision": git_revision(
            android_root,
            expected=expected_android_revision,
        ),
        "expectedPresentationSourceRevision": expected_presentation_revision,
        "presentationSourceRevision": git_revision(
            presentation_root,
            expected=expected_presentation_revision,
        ),
        "expectedCoreSourceRevision": expected_core_revision,
        "coreSourceRevision": git_revision(core_root, expected=expected_core_revision),
        "expectedApkSha256": expected_apk_sha256,
        "apkSha256": actual_apk_sha256,
        "apkAbis": apk_abis(apk),
        "sourceFileSha256": file_sha256,
    }
    return {
        **authority,
        "authoritySha256": canonical_json_sha256(authority),
    }


def apk_abis(apk: Path) -> list[str]:
    if apk.is_symlink() or not apk.is_file():
        raise RuntimeError("Physical proof APK is not one regular file")
    try:
        with zipfile.ZipFile(apk) as archive:
            abis = {
                parts[1]
                for name in archive.namelist()
                if len(parts := name.split("/")) >= 3
                and parts[0] == "lib"
                and parts[1]
            }
    except (OSError, zipfile.BadZipFile) as error:
        raise RuntimeError("Physical proof APK is not a readable Android package") from error
    if "arm64-v8a" not in abis:
        raise RuntimeError(
            f"Physical proof APK has no ARM64 native payload: {sorted(abis)!r}"
        )
    return sorted(abis)


def android_device_observation(device: shared.Device) -> dict[str, object]:
    if device.run("get-state").stdout.strip() != "device":
        raise RuntimeError("The requested physical Android transport is not ready")
    api = device.shell("getprop", "ro.build.version.sdk")
    if api != "36":
        raise RuntimeError(f"Physical SR5 Career proof requires API 36, got {api!r}")
    abi = device.shell("getprop", "ro.product.cpu.abi")
    if abi != "arm64-v8a":
        raise RuntimeError(
            f"Physical SR5 Career proof requires arm64-v8a, got {abi!r}"
        )
    abi_list = device.shell("getprop", "ro.product.cpu.abilist")
    if "arm64-v8a" not in abi_list.split(","):
        raise RuntimeError("Physical device ABI list does not contain arm64-v8a")
    qemu = device.shell("getprop", "ro.kernel.qemu")
    hardware = device.shell("getprop", "ro.hardware")
    if (
        device.serial.startswith("emulator-")
        or qemu == "1"
        or any(token in hardware.lower() for token in ("goldfish", "ranchu", "cuttlefish"))
    ):
        raise RuntimeError("The requested transport is an emulator, not a physical phone")
    return {
        "classification": "non-emulator-arm64-api36",
        "evidenceNature": "non-cryptographic getprop and adb serial observations",
        "serial": device.serial,
        "apiLevel": int(api),
        "abi": abi,
        "abiList": abi_list,
        "qemu": qemu,
        "manufacturer": device.shell("getprop", "ro.product.manufacturer"),
        "model": device.shell("getprop", "ro.product.model"),
        "hardware": hardware,
        "buildFingerprint": device.shell("getprop", "ro.build.fingerprint"),
        "buildId": device.shell("getprop", "ro.build.id"),
        "securityPatch": device.shell("getprop", "ro.build.version.security_patch"),
        "verifiedBootState": device.shell("getprop", "ro.boot.verifiedbootstate"),
    }


def remove_remote_temporary_file(device: shared.Device, remote_path: str) -> None:
    if SAFE_REMOTE_PATH.fullmatch(remote_path) is None:
        raise RuntimeError(
            "Remote temporary path does not match the explicit safe ASCII grammar"
        )
    device.shell("rm", "-f", remote_path)
    device.run("shell", "test", "!", "-e", remote_path)


def prove_staged_wizard(
    device: shared.Device,
    fixture: Path,
    fixture_sha256: str,
) -> dict[str, object]:
    device.shell("pm", "clear", shared.PACKAGE)
    initial_launch, imported = leaf.prepare_runner(
        device,
        fixture.name,
        fixture_sha256,
    )
    shared.record_phone_ui_locale_evidence(
        device,
        evidence_prefix="sr5-career-active-skill",
    )
    leaf.assert_before(leaf.root_for_authority(device, imported))

    open_choose(device)
    assert_initial_quote(device)
    device.capture("sr5-career-active-skill-choose")
    device.tap_single_exact_resource_id(
        "sr5-career-active-skill-review",
        timeout=60,
        evidence_prefix="sr5-career-active-skill-review",
        surface_name="SR5 Career Active-Skill review control",
    )
    wait_exact_route(device, REVIEW_ROUTE, timeout=90)
    reviewed = read_checkpoint(device)
    if reviewed is None:
        raise RuntimeError("Reviewed checkpoint unexpectedly disappeared")
    validate_checkpoint(
        reviewed.payload,
        workspace_id=imported.workspace_id,
        expected_content_revision=imported.content_revision,
        phase=0,
        version=1,
    )
    require_review_text(device, reviewed.payload)
    device.capture("sr5-career-active-skill-reviewed-checkpoint")

    reviewed_restart = shared.force_stop_and_launch_new_process(device, initial_launch)
    shared.wait_for_phone_runner_route(device, created=True, timeout=120)
    shared.tap_phone_destination(device, "phone-destination-runners")
    shared.wait_for_phone_runners(device, timeout=120)
    restored_before_apply = shared.read_phone_workspace_authority(device)
    shared.require_restored_authority(imported, restored_before_apply)
    leaf.assert_before(leaf.root_for_authority(device, restored_before_apply))
    resumed_checkpoint = read_checkpoint(device)
    if resumed_checkpoint is None:
        raise RuntimeError("Reviewed checkpoint unexpectedly disappeared after restart")
    if resumed_checkpoint != reviewed:
        raise RuntimeError("Reviewed checkpoint bytes changed across process restart")

    open_choose(device)
    device.wait_exact_resource_id_bidirectional(
        "sr5-career-active-skill-resume",
        timeout=90,
        backward_scrolls=20,
        forward_scrolls=20,
        scroll_distance_ratio=0.18,
        evidence_prefix="sr5-career-active-skill-resume",
        surface_name="SR5 Career reviewed-checkpoint resume control",
    )
    recovery = device.wait_for_single_exact_resource_id(
        "sr5-career-active-skill-recovery",
        timeout=30,
        scroll=True,
        max_scrolls=20,
        scroll_distance_ratio=0.18,
        evidence_prefix="sr5-career-active-skill-recovery",
        surface_name="SR5 Career checkpoint recovery status",
    )
    if (recovery.attributes.get("text") or "") != (
        "A durable reviewed advancement can be resumed with the same owner and action identity."
    ):
        raise RuntimeError("The reviewed checkpoint did not authenticate after restart")
    device.tap_bidirectional(
        "sr5-career-active-skill-resume",
        timeout=90,
        backward_scrolls=20,
        forward_scrolls=20,
        scroll_distance_ratio=0.18,
        exact_resource_id=True,
    )
    wait_exact_route(device, REVIEW_ROUTE, timeout=90)
    require_review_text(device, reviewed.payload)
    device.capture("sr5-career-active-skill-resumed-review")
    device.tap_bidirectional(
        "sr5-career-active-skill-apply",
        timeout=120,
        backward_scrolls=18,
        forward_scrolls=18,
        scroll_distance_ratio=0.22,
        exact_resource_id=True,
    )
    wait_exact_route(device, RECEIPT_ROUTE, timeout=180)
    applied = read_checkpoint(device)
    if applied is None:
        raise RuntimeError("Applied checkpoint unexpectedly disappeared")
    validate_checkpoint(
        applied.payload,
        workspace_id=imported.workspace_id,
        expected_content_revision=imported.content_revision,
        phase=2,
        version=3,
    )
    require_same_action(reviewed.payload, applied.payload)
    receipt_projection = require_receipt_text(device, applied.payload)
    if applied.saved_quote != receipt_projection["loaded_quote"]:
        raise RuntimeError("The displayed skill quote differs from the retained receipt")
    device.capture("sr5-career-active-skill-typed-receipt")

    applied_restart = shared.force_stop_and_launch_new_process(
        device,
        reviewed_restart.restarted,
    )
    shared.wait_for_phone_runner_route(device, created=True, timeout=120)
    open_choose(device)
    wait_exact_route(device, RECEIPT_ROUTE, timeout=180)
    recovered_applied = read_checkpoint(device)
    if recovered_applied is None:
        raise RuntimeError("Applied checkpoint unexpectedly disappeared after restart")
    if recovered_applied != applied:
        raise RuntimeError("Applied checkpoint bytes changed during receipt recovery")
    recovered_receipt_projection = require_receipt_text(
        device,
        recovered_applied.payload,
    )
    if recovered_receipt_projection != receipt_projection:
        raise RuntimeError("Recovered typed receipt projection differs after restart")
    device.capture("sr5-career-active-skill-recovered-receipt")
    device.tap_bidirectional(
        "sr5-career-active-skill-receipt-acknowledge",
        timeout=120,
        backward_scrolls=30,
        forward_scrolls=30,
        scroll_distance_ratio=0.22,
        exact_resource_id=True,
    )
    time.sleep(1)
    if read_checkpoint(device, required=False) is not None:
        raise RuntimeError("Acknowledged applied checkpoint was not removed")

    shared.tap_phone_destination(device, "phone-destination-runners")
    shared.wait_for_phone_runners(device, timeout=120)
    restored_after_apply = shared.read_phone_workspace_authority(device)
    shared.require_saved_authority(restored_after_apply)
    if restored_after_apply.workspace_id != imported.workspace_id:
        raise RuntimeError("Staged Active-Skill apply changed workspace identity")
    if restored_after_apply.content_revision != imported.content_revision + 1:
        raise RuntimeError("Staged Active-Skill apply did not save one exact successor revision")
    if restored_after_apply.payload_sha256 == imported.payload_sha256:
        raise RuntimeError("Staged Active-Skill apply did not change the payload digest")
    expense_id = leaf.assert_after(
        leaf.root_for_authority(device, restored_after_apply)
    )
    if expense_id != applied.payload["ActionId"]:
        raise RuntimeError("Saved expense identity differs from the typed receipt action")

    acknowledged_restart = shared.force_stop_and_launch_new_process(
        device,
        applied_restart.restarted,
    )
    shared.wait_for_phone_runner_route(device, created=True, timeout=120)
    shared.tap_phone_destination(device, "phone-destination-runners")
    shared.wait_for_phone_runners(device, timeout=120)
    final_restored = shared.read_phone_workspace_authority(device)
    shared.require_restored_authority(restored_after_apply, final_restored)
    if read_checkpoint(device, required=False) is not None:
        raise RuntimeError(
            "Acknowledged checkpoint deletion did not survive process restart"
        )
    final_expense_id = leaf.assert_after(
        leaf.root_for_authority(device, final_restored)
    )
    if final_expense_id != expense_id:
        raise RuntimeError("Saved expense identity changed after final process restart")
    open_choose(device)
    assert_successor_quote(device)
    device.capture("sr5-career-active-skill-final-restart-successor-quote")
    return {
        "import": shared.workspace_authority_json(imported),
        "restoredBeforeApply": shared.workspace_authority_json(restored_before_apply),
        "restoredAfterApply": shared.workspace_authority_json(restored_after_apply),
        "finalRestoredAfterAcknowledgement": shared.workspace_authority_json(
            final_restored
        ),
        "reviewedCheckpoint": reviewed.payload,
        "reviewedCheckpointSha256": reviewed.serialized_sha256,
        "appliedCheckpoint": applied.payload,
        "appliedCheckpointSha256": applied.serialized_sha256,
        "receiptProjection": receipt_projection,
        "generatedExpenseGuid": expense_id,
        "restartProcessIds": [
            list(reviewed_restart.restarted.process_ids),
            list(applied_restart.restarted.process_ids),
            list(acknowledged_restart.restarted.process_ids),
        ],
    }


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--adb", type=Path, required=True)
    parser.add_argument("--apk", type=Path, required=True)
    parser.add_argument("--build-provenance-manifest", type=Path, required=True)
    parser.add_argument("--serial", required=True)
    parser.add_argument("--evidence", type=Path, required=True)
    parser.add_argument("--receipt", type=Path, required=True)
    parser.add_argument("--workspace-root", type=Path, required=True)
    parser.add_argument(DISPOSABLE_DEVICE_FLAG, action="store_true")
    parser.add_argument(
        "--career-runner",
        type=Path,
        default=Path(__file__).resolve().parent
        / "fixtures/career-active-skill-advance-e2e.chum5",
    )
    return parser.parse_args(argv)


def execute(
    args: argparse.Namespace,
    context: dict[str, object],
) -> dict[str, object]:
    if not args.allow_destructive_disposable_device:
        raise RuntimeError(
            f"{DISPOSABLE_DEVICE_FLAG} is required because this journey installs the APK, "
            "clears Chummer app data, imports a runner, and mutates that disposable runner"
        )
    if SAFE_ADB_SERIAL.fullmatch(args.serial) is None:
        raise RuntimeError("ADB serial does not match the explicit safe ASCII grammar")

    driver = Path(__file__).resolve()
    android_root = driver.parents[1]
    workspace_root = args.workspace_root.resolve()
    core_root = workspace_root / "chummer-core-engine"
    presentation_root = workspace_root / "chummer-presentation"
    apk = args.apk.resolve()
    build_provenance = load_and_verify_manifest(
        args.build_provenance_manifest,
        android_root=android_root,
        core_root=core_root,
        presentation_root=presentation_root,
        apk=apk,
    )
    repositories = build_provenance["repositories"]
    artifact = build_provenance["artifact"]
    if not isinstance(repositories, dict) or not isinstance(artifact, dict):
        raise RuntimeError("Verified build-provenance manifest is malformed")
    expected_android_head = str(repositories["android"]["commit"])
    expected_core_head = str(repositories["core"]["commit"])
    expected_presentation_head = str(repositories["presentation"]["commit"])
    expected_apk_sha256 = str(artifact["sha256"])
    repository_roots = source_repository_roots(
        android_root=android_root,
        workspace_root=workspace_root,
    )
    validate_external_output_path(
        args.receipt,
        label="Receipt path",
        repository_roots=repository_roots,
        expect_directory=False,
    )
    validate_external_output_path(
        args.evidence,
        label="Evidence path",
        repository_roots=repository_roots,
        expect_directory=True,
    )
    validate_output_layout(receipt=args.receipt, evidence=args.evidence)
    context["releaseEvidenceStatus"] = "source-and-apk-bound-local-build-not-release-attested"
    context["buildProvenance"] = build_provenance

    fixture = args.career_runner.resolve()
    fixture_basename = safe_fixture_basename(fixture)
    source_paths = {
        "sharedDriverSha256": Path(shared.__file__).resolve(),
        "x86LeafDriverSha256": Path(leaf.__file__).resolve(),
        "buildPageSha256": android_root / "src/Chummer.Android/Native/BuildPage.cs",
        "runnerCoordinatorSha256": android_root
        / "src/Chummer.Android/Native/RunnerSessionCoordinator.cs",
        "careerWizardModelSha256": android_root
        / "src/Chummer.Android/Native/Sr5CareerWizardModel.cs",
        "careerWizardPageSha256": android_root
        / "src/Chummer.Android/Native/Sr5CareerWizardPage.cs",
        "activeSkillWizardPageSha256": android_root
        / "src/Chummer.Android/Native/Sr5CareerActiveSkillWizardPage.cs",
        "activeSkillCoordinatorSha256": android_root
        / "src/Chummer.Android/Native/Sr5CareerActiveSkillCoordinator.cs",
        "checkpointStoreSha256": android_root
        / "src/Chummer.Android/Native/Sr5CareerDraftCheckpointStore.cs",
        "careerActiveSkillRequestSha256": presentation_root
        / "Chummer.Presentation/Overview/CareerActiveSkillAdvanceEditRequest.cs",
        "careerActiveSkillMutationSha256": presentation_root
        / "Chummer.Presentation/Overview/CareerActiveSkillAdvanceMutation.cs",
        "presenterPersistenceSha256": presentation_root
        / "Chummer.Presentation/Overview/CharacterOverviewPresenter.Persistence.cs",
        "careerActiveSkillRulesSha256": core_root
        / "Chummer.Contracts/Characters/CharacterCareerActiveSkillAdvanceRules.cs",
        "activeSkillSourceResolverSha256": core_root
        / "Chummer.Infrastructure/Xml/FileSystemCharacterSourceDataResolver.cs",
        "workspaceStoreSha256": core_root
        / "Chummer.Infrastructure/Workspaces/FileWorkspaceStore.cs",
        "careerFixtureSha256": fixture,
        "driverSha256": driver,
    }
    missing = [str(path) for path in source_paths.values() if not path.is_file()]
    if missing:
        raise RuntimeError(f"Staged SR5 Career source graph is incomplete: {missing!r}")

    source_before = source_graph_snapshot(
        android_root=android_root,
        core_root=core_root,
        presentation_root=presentation_root,
        apk=apk,
        expected_apk_sha256=expected_apk_sha256,
        expected_android_revision=expected_android_head,
        expected_core_revision=expected_core_head,
        expected_presentation_revision=expected_presentation_head,
        source_paths=source_paths,
    )
    context["sourceGraphAuthority"] = source_before
    leaf.require_canonical_import_fixture(ET.parse(fixture).getroot())
    source_file_sha256 = source_before["sourceFileSha256"]
    if not isinstance(source_file_sha256, dict):
        raise RuntimeError("Source graph file digest authority is malformed")
    fixture_sha256 = str(source_file_sha256["careerFixtureSha256"])
    device = shared.Device(args.adb.resolve(), args.serial, args.evidence)
    remote_fixture = f"/sdcard/Download/{fixture_basename}"
    remote_temporary_files: list[dict[str, object]] = [
        {
            "path": remote_fixture,
            "purpose": "temporary canonical Career runner import",
            "precleanAttempted": False,
            "precleaned": False,
            "cleanupAttempted": False,
            "cleanupReplaySuppressed": False,
            "deletedAndVerified": False,
        },
        {
            "path": shared.ADB_FILE_HIERARCHY_REMOTE_PATH,
            "purpose": "temporary UIAutomator hierarchy dump",
            "precleanAttempted": False,
            "precleaned": False,
            "cleanupAttempted": False,
            "cleanupReplaySuppressed": False,
            "deletedAndVerified": False,
        },
    ]
    context["remoteTemporaryFiles"] = remote_temporary_files
    errors: list[str] = []
    journey: dict[str, object] | None = None
    device_observation: dict[str, object] | None = None
    device_validated = False
    verified_remote_fixture_sha256 = ""
    try:
        device.require_transport_stability(expected_api_level="36")
        device_observation = android_device_observation(device)
        context["deviceObservation"] = device_observation
        device_validated = True
        for remote in remote_temporary_files:
            remote["precleanAttempted"] = True
            remove_remote_temporary_file(device, str(remote["path"]))
            remote["precleaned"] = True
        device.install_verified(
            apk,
            expected_apk_sha256,
            "--no-streaming",
            "-r",
        )
        verified_remote_fixture_sha256 = device.push_verified(
            fixture,
            remote_fixture,
            fixture_sha256,
        )
        journey = prove_staged_wizard(device, fixture, fixture_sha256)
    except Exception as error:  # noqa: BLE001 - receipt must record every runtime failure
        errors.append(f"journey failed: {type(error).__name__}: {error}")
    finally:
        if device_validated:
            for remote in remote_temporary_files:
                if not shared.authorize_remote_cleanup_once(remote):
                    errors.append(
                        "remote temporary-file cleanup replay suppressed after "
                        f"an earlier/unknown mutation outcome for {remote['path']}"
                    )
                    continue
                try:
                    remove_remote_temporary_file(device, str(remote["path"]))
                    remote["deletedAndVerified"] = True
                except Exception as error:  # noqa: BLE001 - cleanup is proof
                    errors.append(
                        "remote temporary-file cleanup failed for "
                        f"{remote['path']}: {type(error).__name__}: {error}"
                    )
        context["adbTransport"] = device.transport_summary()
        try:
            source_after = source_graph_snapshot(
                android_root=android_root,
                core_root=core_root,
                presentation_root=presentation_root,
                apk=apk,
                expected_apk_sha256=expected_apk_sha256,
                expected_android_revision=expected_android_head,
                expected_core_revision=expected_core_head,
                expected_presentation_revision=expected_presentation_head,
                source_paths=source_paths,
            )
            context["postRunSourceGraphAuthority"] = source_after
            if source_after != source_before:
                errors.append("source/APK authority changed during device execution")
        except Exception as error:  # noqa: BLE001 - TOCTOU recheck must fail closed
            context["postRunSourceGraphAuthorityError"] = (
                f"{type(error).__name__}: {error}"
            )
            errors.append(f"source/APK authority recheck failed: {type(error).__name__}: {error}")
    if errors:
        raise RuntimeError("; ".join(errors))
    if (
        journey is None
        or device_observation is None
        or not all(
            remote["deletedAndVerified"] for remote in remote_temporary_files
        )
    ):
        raise RuntimeError("Device journey, observation, or remote cleanup proof is incomplete")

    return {
        "schema": RECEIPT_SCHEMA,
        "status": "device-pass-source-bound",
        "executionStatus": "pass",
        "releaseEvidenceStatus": "source-and-apk-bound-local-build-not-release-attested",
        "buildProvenance": context["buildProvenance"],
        "adbTransport": context["adbTransport"],
        "generatedAtUtc": datetime.now(timezone.utc).isoformat(),
        "serial": args.serial,
        "profile": "phone",
        "journey": "sr5-career-active-skill-wizard-physical",
        "apiLevel": device_observation["apiLevel"],
        "abi": device_observation["abi"],
        "deviceObservation": device_observation,
        "package": shared.PACKAGE,
        "apk": str(apk),
        "apkSha256": source_before["apkSha256"],
        "expectedApkSha256": source_before["expectedApkSha256"],
        "apkAbis": source_before["apkAbis"],
        "androidSourceRevision": source_before["androidSourceRevision"],
        "expectedAndroidSourceRevision": source_before[
            "expectedAndroidSourceRevision"
        ],
        "presentationSourceRevision": source_before[
            "presentationSourceRevision"
        ],
        "coreSourceRevision": source_before["coreSourceRevision"],
        "sourceGraphAuthority": source_before,
        "postRunSourceGraphAuthoritySha256": source_before["authoritySha256"],
        "sourceGraphRecheckedAfterRun": True,
        **source_file_sha256,
        "careerFixtureSha256": fixture_sha256,
        "verifiedRemoteCareerFixtureSha256": verified_remote_fixture_sha256,
        "remoteTemporaryFiles": remote_temporary_files,
        "authorityProofStages": journey,
        "journeys": {
            "chooseExactTypedSkill": "pass",
            "reviewDurableCheckpoint": "pass",
            "reviewedCheckpointProcessRestartResume": "pass",
            "applyOnceAndFreshTypedReceipt": "pass",
            "appliedCheckpointProcessRestartRecovery": "pass",
            "acknowledgeAndDeleteAppliedCheckpoint": "pass",
            "acknowledgedDeletionFinalProcessRestart": "pass",
            "savedSuccessorRevisionAndPayloadDigest": "pass",
        },
    }


def failure_receipt(
    args: argparse.Namespace,
    error: Exception,
    context: dict[str, object],
) -> dict[str, object]:
    return {
        "schema": RECEIPT_SCHEMA,
        "status": "fail",
        "executionStatus": "fail",
        "releaseEvidenceStatus": context.get(
            "releaseEvidenceStatus", "manifest-not-verified"
        ),
        "buildProvenance": context.get("buildProvenance"),
        "generatedAtUtc": datetime.now(timezone.utc).isoformat(),
        "profile": "phone",
        "journey": "sr5-career-active-skill-wizard-physical",
        "serial": args.serial,
        "buildProvenanceManifest": str(args.build_provenance_manifest),
        "failure": {
            "type": type(error).__name__,
            "message": str(error)[:4000],
        },
        **context,
    }


def argument_failure_receipt(exit_code: int) -> dict[str, object]:
    return {
        "schema": RECEIPT_SCHEMA,
        "status": "fail",
        "executionStatus": "fail",
        "releaseEvidenceStatus": "manifest-not-verified",
        "buildProvenance": None,
        "generatedAtUtc": datetime.now(timezone.utc).isoformat(),
        "profile": "phone",
        "journey": "sr5-career-active-skill-wizard-physical",
        "failure": {
            "type": "ArgumentParseError",
            "message": f"Full command-line validation exited with status {exit_code}",
        },
    }


def preparse_repository_roots(argv: list[str]) -> tuple[Path, ...]:
    """Find only roots safely knowable before full argparse validation."""
    driver = Path(__file__).resolve()
    roots = [git_toplevel(driver.parents[1])]
    values: list[str] = []
    index = 0
    while index < len(argv):
        argument = argv[index]
        if argument == "--workspace-root":
            if index + 1 < len(argv) and not argv[index + 1].startswith("-"):
                values.append(argv[index + 1])
                index += 2
                continue
        elif argument.startswith("--workspace-root="):
            values.append(argument.partition("=")[2])
        index += 1
    if len(values) != 1 or not values[0] or "\x00" in values[0]:
        return tuple(roots)
    workspace_root = Path(values[0])
    if not workspace_root.is_absolute() or str(workspace_root) != values[0]:
        return tuple(roots)
    for repository in (
        workspace_root / "chummer-core-engine",
        workspace_root / "chummer-presentation",
    ):
        try:
            roots.append(git_toplevel(repository))
        except (OSError, RuntimeError, subprocess.SubprocessError):
            # Full validation will report a malformed/missing workspace. The receipt
            # still must be invalidated if it is external to every knowable root.
            continue
    return tuple(roots)


def main(argv: list[str] | None = None) -> int:
    raw_args = list(sys.argv[1:] if argv is None else argv)
    if any(argument in {"-h", "--help"} for argument in raw_args):
        try:
            parse_args(["--help"])
        except SystemExit as error:
            return int(error.code or 0)
        return 0

    try:
        receipt_path = locate_explicit_receipt(raw_args)
        validate_external_output_path(
            receipt_path,
            label="Receipt path",
            repository_roots=preparse_repository_roots(raw_args),
            expect_directory=False,
        )
        prepare_receipt_target(receipt_path)
    except Exception as error:  # noqa: BLE001 - never follow or unlink unsafe target
        print(f"Cannot prepare explicit receipt target: {error}", file=sys.stderr)
        return 2

    try:
        args = parse_args(raw_args)
    except SystemExit as error:
        exit_code = int(error.code or 0)
        if exit_code != 0:
            write_receipt_atomically(
                receipt_path,
                argument_failure_receipt(exit_code),
            )
        return exit_code

    if args.receipt != receipt_path:
        write_receipt_atomically(receipt_path, argument_failure_receipt(2))
        print("Parsed receipt path differs from the pre-parsed target", file=sys.stderr)
        return 2

    context: dict[str, object] = {}
    driver = Path(__file__).resolve()
    try:
        repository_roots = source_repository_roots(
            android_root=driver.parents[1],
            workspace_root=args.workspace_root.resolve(),
        )
        validate_external_output_path(
            receipt_path,
            label="Receipt path",
            repository_roots=repository_roots,
            expect_directory=False,
        )
    except Exception as error:  # noqa: BLE001 - forbidden receipt gets no output
        print(f"Receipt path validation failed: {error}", file=sys.stderr)
        return 2

    try:
        validate_external_output_path(
            args.evidence,
            label="Evidence path",
            repository_roots=repository_roots,
            expect_directory=True,
        )
        validate_output_layout(receipt=receipt_path, evidence=args.evidence)
        receipt = execute(args, context)
    except Exception as error:  # noqa: BLE001 - stale pass must never survive
        receipt = failure_receipt(args, error, context)
        write_receipt_atomically(receipt_path, receipt)
        print(
            f"Physical SR5 Career Active-Skill E2E failed: {error}",
            file=sys.stderr,
        )
        return 1
    write_receipt_atomically(receipt_path, receipt)
    print(json.dumps(receipt, indent=2, sort_keys=True))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
