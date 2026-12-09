#!/usr/bin/env python3
"""Verify one exact two-green receipt at an Android release boundary.

The receipt remains eligibility evidence only.  A passing verification permits
release preparation for Internal testing; it never grants signing, Play upload,
or publication authority by itself.  A short-lived detached Ed25519 approval
from the protected release boundary authenticates the exact receipt bytes and
their release/dependency claims.
"""

from __future__ import annotations

import argparse
import base64
import binascii
from datetime import UTC, datetime, timedelta
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import re
import stat
import subprocess
import tempfile
from typing import Any


SCRIPT_DIRECTORY = Path(__file__).resolve().parent
REPO_ROOT = SCRIPT_DIRECTORY.parent
TWO_GREEN_PATH = SCRIPT_DIRECTORY / "materialize-api36-two-green-eligibility.py"
MAX_RECEIPT_BYTES = 2 * 1024 * 1024
MAX_AUTHORITY_BYTES = 8 * 1024 * 1024
MAX_APPROVAL_BYTES = 64 * 1024
SHA40 = re.compile(r"^[0-9a-f]{40}$")
SHA256 = re.compile(r"^[0-9a-f]{64}$")
PACKAGE_ID = "com.myexternalbrain.chummer"
PACKAGE_AUTHORITY_CONTRACT = "chummer.android.release-package-authority/v2"
SOURCE_GRAPH_CONTRACT = "chummer.android.release-source-graph/v3"
RUNTIME_PACKAGES = (
    "Chummer.Application",
    "Chummer.Engine.Contracts",
    "Chummer.Infrastructure",
    "Chummer.Rulesets.Hosting",
    "Chummer.Rulesets.Sr4",
    "Chummer.Rulesets.Sr5",
    "Chummer.Rulesets.Sr6",
)
OWNER_PACKAGES = {
    "Chummer.Campaign.Contracts": "hub",
    "Chummer.Play.Contracts": "hub",
    "Chummer.Run.Contracts": "hub",
    "Chummer.Run.Completion": "hub",
    "Chummer.Hub.Registry.Contracts": "registry",
    "Chummer.Ui.Kit": "ui-kit",
}
SOURCE_GRAPH_REPOSITORIES = {
    "android": "chummer-android",
    "presentation": "chummer6-ui",
    "core-runtime": "chummer6-core",
    "hub": "chummer6-hub",
    "registry": "chummer6-hub-registry",
    "ui-kit": "chummer6-ui-kit",
    "media": "chummer6-media-factory",
}
SOURCE_GRAPH_REQUIRED_REPOSITORIES = {
    *SOURCE_GRAPH_REPOSITORIES.values(),
    "chummer6-design",
}
SOURCE_GRAPH_REPOSITORY_AUTHORITY = {
    "chummer-android": ("app", "https://github.com/ArchonMegalon/chummer-android.git"),
    "chummer6-ui": ("runtime", "https://github.com/ArchonMegalon/chummer6-ui.git"),
    "chummer6-core": ("runtime", "https://github.com/ArchonMegalon/chummer6-core.git"),
    "chummer6-ui-kit": (
        "runtime",
        "https://github.com/ArchonMegalon/chummer6-ui-kit.git",
    ),
    "chummer6-hub": (
        "contracts_and_validation",
        "https://github.com/ArchonMegalon/chummer6-hub.git",
    ),
    "chummer6-hub-registry": (
        "contracts",
        "https://github.com/ArchonMegalon/chummer6-hub-registry.git",
    ),
    "chummer6-media-factory": (
        "contracts",
        "https://github.com/ArchonMegalon/chummer6-media-factory.git",
    ),
    "chummer6-design": (
        "validation",
        "https://github.com/ArchonMegalon/chummer6-design.git",
    ),
}
OWNER_SOURCE_RELATIONSHIP = "ancestor_or_equal"
OWNER_SOURCE_VERIFICATION = "git-merge-base-is-ancestor-without-replace-objects"
RELEASE_APPROVAL_CONTRACT = "chummer.android.two-green-release-approval/v1"
RELEASE_APPROVAL_SCOPE = "android_internal_release_preparation"
RELEASE_APPROVER_KEY_ID = "local-release-builder-2026"
RELEASE_APPROVER_ROLE = "android_internal_release_approver"
RELEASE_APPROVER_PUBLIC_KEY = (
    REPO_ROOT / "eng/trusted-release-approvers/local-release-builder-2026.public.pem"
)
RELEASE_APPROVER_PUBLIC_KEY_SHA256 = (
    "ed1fbe95fc7713bfc6d9d0fea21726c1ba3193533fc2d5523e054ad8fb86184c"
)
# The legacy singleton above also binds build attestations. Additional keys
# are admitted only for the existing preparation-only approval contract.
RELEASE_APPROVAL_ONLY_KEYS = {
    "fleet-release-approver-2026-09": (
        REPO_ROOT / "eng/trusted-release-approvers/fleet-release-approver-2026-09.public.pem",
        "0ccffb5997e10dea7531894e00a2376f8da309a8e50da00199ffc3073de85dcb",
    ),
}
RELEASE_BUILDER_KEY_ID = "fleet-release-builder-2026-09"
RELEASE_BUILDER_ONLY_KEYS = {
    RELEASE_BUILDER_KEY_ID: (
        REPO_ROOT / "eng/trusted-release-builders/fleet-release-builder-2026-09.public.pem",
        "ef44c5b7fcadaf0f115b5f0e0e7b1a65edb322bb002faf980acb654a5db8caaf",
    ),
}
_NO_BUILDER_KEY = object()
MAX_APPROVAL_LIFETIME = timedelta(hours=12)
APPROVAL_CLOCK_SKEW = timedelta(minutes=2)
OPENSSL = Path("/usr/bin/openssl")


def _load_two_green_module() -> Any:
    specification = importlib.util.spec_from_file_location(
        "android_release_two_green_contract", TWO_GREEN_PATH
    )
    if specification is None or specification.loader is None:
        raise ValueError("cannot load the two-green eligibility contract")
    module = importlib.util.module_from_spec(specification)
    specification.loader.exec_module(module)
    return module


TWO_GREEN = _load_two_green_module()


def _load_design_policy_module() -> Any:
    specification = importlib.util.spec_from_file_location(
        "android_release_design_policy_authority",
        SCRIPT_DIRECTORY / "android_design_policy_authority.py",
    )
    if specification is None or specification.loader is None:
        raise ValueError("cannot load the Android Design policy verifier")
    module = importlib.util.module_from_spec(specification)
    specification.loader.exec_module(module)
    return module


DESIGN_POLICY = _load_design_policy_module()


def _stable_bytes(
    path: Path,
    *,
    label: str,
    limit: int,
    owner_only: bool,
) -> bytes:
    if not path.is_absolute() or path.is_symlink():
        raise ValueError(f"{label} must be an absolute canonical non-symlink path")
    try:
        if path.resolve(strict=True) != path:
            raise ValueError(f"{label} must be an absolute canonical non-symlink path")
        descriptor = os.open(
            path,
            os.O_RDONLY | getattr(os, "O_CLOEXEC", 0) | getattr(os, "O_NOFOLLOW", 0),
        )
    except OSError as error:
        raise ValueError(f"{label} is unavailable") from error
    try:
        before = os.fstat(descriptor)
        if (
            not stat.S_ISREG(before.st_mode)
            or before.st_size <= 0
            or before.st_size > limit
            or before.st_uid != os.getuid()
            or (owner_only and stat.S_IMODE(before.st_mode) & 0o077)
        ):
            raise ValueError(f"{label} must be one bounded owner file")
        chunks: list[bytes] = []
        total = 0
        while total <= limit:
            chunk = os.read(descriptor, min(1024 * 1024, limit + 1 - total))
            if not chunk:
                break
            chunks.append(chunk)
            total += len(chunk)
        after = os.fstat(descriptor)
    finally:
        os.close(descriptor)
    def identity(value: os.stat_result) -> tuple[int, ...]:
        return (
            value.st_dev,
            value.st_ino,
            value.st_mode,
            value.st_uid,
            value.st_size,
            value.st_mtime_ns,
            value.st_ctime_ns,
        )

    raw = b"".join(chunks)
    if identity(before) != identity(after) or len(raw) != before.st_size or len(raw) > limit:
        raise ValueError(f"{label} changed during bounded capture")
    return raw


def _strict_json(raw: bytes, *, label: str) -> dict[str, Any]:
    def reject_duplicates(pairs: list[tuple[str, Any]]) -> dict[str, Any]:
        result: dict[str, Any] = {}
        for key, value in pairs:
            if key in result:
                raise ValueError(f"{label} contains duplicate key {key!r}")
            result[key] = value
        return result

    try:
        value = json.loads(
            raw.decode("utf-8"),
            object_pairs_hook=reject_duplicates,
            parse_constant=lambda token: (_ for _ in ()).throw(
                ValueError(f"{label} contains non-finite value {token}")
            ),
        )
    except (UnicodeDecodeError, json.JSONDecodeError, RecursionError) as error:
        raise ValueError(f"{label} is not strict UTF-8 JSON") from error
    if not isinstance(value, dict):
        raise ValueError(f"{label} must contain one JSON object")
    return value


def _sha40(value: object, label: str) -> str:
    if not isinstance(value, str) or SHA40.fullmatch(value) is None:
        raise ValueError(f"{label} must be a lowercase SHA-40")
    return value


def _sha256(value: object, label: str) -> str:
    if not isinstance(value, str) or SHA256.fullmatch(value) is None:
        raise ValueError(f"{label} must be a lowercase SHA-256")
    return value


def _canonical_json_bytes(value: object) -> bytes:
    return json.dumps(
        value,
        ensure_ascii=False,
        separators=(",", ":"),
        sort_keys=True,
    ).encode("utf-8")


def _utc_timestamp(value: object, label: str) -> datetime:
    if not isinstance(value, str) or not value.endswith("Z"):
        raise ValueError(f"{label} must be a canonical UTC timestamp")
    try:
        parsed = datetime.fromisoformat(value.removesuffix("Z") + "+00:00")
    except ValueError as error:
        raise ValueError(f"{label} must be a canonical UTC timestamp") from error
    if parsed.tzinfo is None or parsed.utcoffset() != timedelta(0):
        raise ValueError(f"{label} must be a canonical UTC timestamp")
    canonical = parsed.astimezone(UTC).isoformat().replace("+00:00", "Z")
    if canonical != value:
        raise ValueError(f"{label} must be a canonical UTC timestamp")
    return parsed.astimezone(UTC)


def _release_approval_key(key_id: object) -> tuple[Path, str]:
    keys = {
        **RELEASE_APPROVAL_ONLY_KEYS,
        RELEASE_APPROVER_KEY_ID: (
            RELEASE_APPROVER_PUBLIC_KEY, RELEASE_APPROVER_PUBLIC_KEY_SHA256,
        ),
    }
    if not isinstance(key_id, str) or key_id not in keys:
        raise ValueError("two-green protected release approval key is not admitted")
    return keys[key_id]


def _verify_ed25519_signature(
    unsigned: dict[str, Any],
    signature_text: object,
    *,
    label: str,
    approval_key_id: str | None = None,
    builder_key_id: object = _NO_BUILDER_KEY,
) -> None:
    public_key, public_key_sha256 = (
        RELEASE_APPROVER_PUBLIC_KEY, RELEASE_APPROVER_PUBLIC_KEY_SHA256,
    )
    key_label = "trusted release approver public key"
    if builder_key_id is not _NO_BUILDER_KEY:
        if approval_key_id is not None:
            raise ValueError("release signature key roles are mutually exclusive")
        public_key, public_key_sha256 = _release_builder_key(builder_key_id)
        key_label = "trusted release builder public key"
        contract = unsigned.get("contractName")
        flags = ("publicationAuthorized", "googlePlayUploadAuthorized")
        if contract == "chummer.android.release-build-attestation/v2":
            flags += ("signingAuthorized",)
        elif contract != "chummer.android.external-release-signer-attestation/v1" or "signingAuthorized" in unsigned:
            raise ValueError("builder-only key cannot verify another authority")
        if (
            unsigned.get("algorithm") != "ed25519"
            or unsigned.get("keyId") != builder_key_id
            or unsigned.get("role") != "android_internal_release_builder"
            or unsigned.get("attestationScope") != "android_internal_release_artifact_binding"
            or any(unsigned.get(field) is not False for field in flags)
        ):
            raise ValueError("builder-only key cannot verify another authority")
    elif approval_key_id is not None:
        if (
            unsigned.get("contractName") != RELEASE_APPROVAL_CONTRACT
            or unsigned.get("algorithm") != "ed25519"
            or unsigned.get("keyId") != approval_key_id
            or unsigned.get("role") != RELEASE_APPROVER_ROLE
            or unsigned.get("approvalScope") != RELEASE_APPROVAL_SCOPE
            or any(unsigned.get(field) is not False for field in (
                "signingAuthorized", "publicationAuthorized", "googlePlayUploadAuthorized",
            ))
        ):
            raise ValueError("approval-only key cannot verify another authority")
        public_key, public_key_sha256 = _release_approval_key(approval_key_id)
    public_key_raw = _stable_bytes(
        public_key,
        label=key_label,
        limit=16 * 1024,
        owner_only=False,
    )
    if hashlib.sha256(public_key_raw).hexdigest() != public_key_sha256:
        raise ValueError(f"{key_label} digest differs")
    if not isinstance(signature_text, str) or len(signature_text) > 256:
        raise ValueError(f"{label} signature is invalid")
    try:
        signature = base64.b64decode(signature_text, validate=True)
    except (binascii.Error, ValueError) as error:
        raise ValueError(f"{label} signature is invalid") from error
    if len(signature) != 64:
        raise ValueError(f"{label} signature is invalid")
    if not OPENSSL.is_file():
        raise ValueError("trusted OpenSSL verifier is unavailable")
    with tempfile.TemporaryDirectory(prefix="chummer-android-release-signature-") as directory:
        root = Path(directory)
        payload_path = root / "payload.json"
        signature_path = root / "signature.bin"
        public_key_path = root / "public.pem"
        payload_path.write_bytes(_canonical_json_bytes(unsigned))
        signature_path.write_bytes(signature)
        # Verify the captured, digest-checked bytes, not a reopened source path.
        public_key_path.write_bytes(public_key_raw)
        completed = subprocess.run(
            [
                os.fspath(OPENSSL), "pkeyutl", "-verify", "-pubin",
                "-inkey", os.fspath(public_key_path), "-rawin",
                "-in", os.fspath(payload_path), "-sigfile", os.fspath(signature_path),
            ],
            check=False,
            capture_output=True,
            timeout=20,
            env={"PATH": "/usr/bin:/bin", "LANG": "C", "LC_ALL": "C"},
        )
    if completed.returncode != 0:
        raise ValueError(f"{label} signature is invalid")


def _release_builder_key(key_id: object) -> tuple[Path, str]:
    # The legacy key remains valid for historical builder receipts only; the
    # active builder identity is independent of approval-only identities.
    keys = {
        **RELEASE_BUILDER_ONLY_KEYS,
        RELEASE_APPROVER_KEY_ID: (
            RELEASE_APPROVER_PUBLIC_KEY, RELEASE_APPROVER_PUBLIC_KEY_SHA256,
        ),
    }
    if not isinstance(key_id, str) or key_id not in keys:
        raise ValueError("release build attestation key is not admitted")
    return keys[key_id]


def release_approval_unsigned(
    receipt_raw: bytes,
    receipt: dict[str, Any],
    *,
    generated_at_utc: str,
    expires_at_utc: str,
    challenge_nonce: str,
    provenance_validator_sha256: str,
    provenance_replay_sha256: str,
    key_id: str = RELEASE_APPROVER_KEY_ID,
) -> dict[str, Any]:
    _release_approval_key(key_id)
    common = receipt.get("commonAuthority")
    release = receipt.get("releaseIdentity")
    if not isinstance(common, dict) or not isinstance(release, dict):
        raise ValueError("two-green receipt cannot be approved without exact authority")
    dependency = common.get("dependencyGraph")
    environment = common.get("environmentPolicy")
    if not isinstance(dependency, dict) or not isinstance(environment, dict):
        raise ValueError("two-green receipt cannot be approved without exact dependency authority")
    return {
        "contractName": RELEASE_APPROVAL_CONTRACT,
        "algorithm": "ed25519",
        "keyId": key_id,
        "role": RELEASE_APPROVER_ROLE,
        "approvalScope": RELEASE_APPROVAL_SCOPE,
        "generatedAtUtc": generated_at_utc,
        "expiresAtUtc": expires_at_utc,
        "challengeNonce": _sha256(challenge_nonce, "release approval challenge nonce"),
        "provenanceValidatorSha256": _sha256(
            provenance_validator_sha256,
            "two-green provenance validator digest",
        ),
        "provenanceReplaySha256": _sha256(
            provenance_replay_sha256,
            "two-green provenance replay digest",
        ),
        "receiptSha256": hashlib.sha256(receipt_raw).hexdigest(),
        "eligibilitySha256": _sha256(
            receipt.get("eligibilitySha256"), "two-green eligibility digest"
        ),
        "sourceCommit": _sha40(receipt.get("sourceCommit"), "two-green source commit"),
        "sourceTree": _sha40(receipt.get("sourceTree"), "two-green source tree"),
        "versionName": release.get("versionName"),
        "versionCode": release.get("versionCode"),
        "dependencyGraphSha256": _sha256(
            dependency.get("sha256"), "two-green dependency graph digest"
        ),
        "environmentPolicySha256": _sha256(
            environment.get("sha256"), "two-green environment policy digest"
        ),
        "signingAuthorized": False,
        "publicationAuthorized": False,
        "googlePlayUploadAuthorized": False,
    }


def _verify_release_approval(
    approval_path: Path,
    *,
    receipt_raw: bytes,
    receipt: dict[str, Any],
    now: datetime | None = None,
) -> dict[str, Any]:
    approval_raw = _stable_bytes(
        approval_path,
        label="two-green protected release approval",
        limit=MAX_APPROVAL_BYTES,
        owner_only=True,
    )
    approval = _strict_json(approval_raw, label="two-green protected release approval")
    fields = {
        "contractName", "algorithm", "keyId", "role", "approvalScope",
        "generatedAtUtc", "expiresAtUtc", "challengeNonce", "receiptSha256",
        "provenanceValidatorSha256", "provenanceReplaySha256",
        "eligibilitySha256", "sourceCommit", "sourceTree", "versionName",
        "versionCode", "dependencyGraphSha256", "environmentPolicySha256",
        "signingAuthorized", "publicationAuthorized", "googlePlayUploadAuthorized",
        "signatureBase64",
    }
    if set(approval) != fields:
        raise ValueError("two-green protected release approval fields are not exact")
    if (
        approval.get("contractName") != RELEASE_APPROVAL_CONTRACT
        or approval.get("algorithm") != "ed25519"
        or approval.get("role") != RELEASE_APPROVER_ROLE
        or approval.get("approvalScope") != RELEASE_APPROVAL_SCOPE
        or approval.get("signingAuthorized") is not False
        or approval.get("publicationAuthorized") is not False
        or approval.get("googlePlayUploadAuthorized") is not False
    ):
        raise ValueError("two-green protected release approval posture is invalid")
    _release_approval_key(approval.get("keyId"))
    generated = _utc_timestamp(approval.get("generatedAtUtc"), "release approval generatedAtUtc")
    expires = _utc_timestamp(approval.get("expiresAtUtc"), "release approval expiresAtUtc")
    if now is not None and (now.tzinfo is None or now.utcoffset() is None):
        raise ValueError("release approval effective time must be timezone-aware")
    current = (now or datetime.now(UTC)).astimezone(UTC)
    if (
        generated > current + APPROVAL_CLOCK_SKEW
        or expires <= generated
        or expires - generated > MAX_APPROVAL_LIFETIME
        or current >= expires
    ):
        raise ValueError("two-green protected release approval is stale or outside its lifetime")
    validator_raw = _stable_bytes(
        TWO_GREEN_PATH,
        label="two-green deep provenance validator",
        limit=MAX_AUTHORITY_BYTES,
        owner_only=False,
    )
    expected_validator_sha256 = hashlib.sha256(validator_raw).hexdigest()
    if approval.get("provenanceValidatorSha256") != expected_validator_sha256:
        raise ValueError("two-green protected approval used a different provenance validator")
    unsigned = release_approval_unsigned(
        receipt_raw,
        receipt,
        generated_at_utc=approval["generatedAtUtc"],
        expires_at_utc=approval["expiresAtUtc"],
        challenge_nonce=approval["challengeNonce"],
        provenance_validator_sha256=approval["provenanceValidatorSha256"],
        provenance_replay_sha256=approval["provenanceReplaySha256"],
        key_id=approval["keyId"],
    )
    if any(approval.get(key) != value for key, value in unsigned.items()):
        raise ValueError("two-green protected release approval claims differ from the receipt")
    signature_text = approval.get("signatureBase64")
    _verify_ed25519_signature(
        unsigned,
        signature_text,
        label="two-green protected release approval",
        approval_key_id=approval["keyId"],
    )
    return {
        "contractName": RELEASE_APPROVAL_CONTRACT,
        "keyId": approval["keyId"],
        "role": RELEASE_APPROVER_ROLE,
        "approvalScope": RELEASE_APPROVAL_SCOPE,
        "approvalSha256": hashlib.sha256(approval_raw).hexdigest(),
        "receiptSha256": unsigned["receiptSha256"],
        "provenanceValidatorSha256": unsigned["provenanceValidatorSha256"],
        "provenanceReplaySha256": unsigned["provenanceReplaySha256"],
        "generatedAtUtc": unsigned["generatedAtUtc"],
        "expiresAtUtc": unsigned["expiresAtUtc"],
    }


def _positive_integer(value: object, label: str) -> int:
    if type(value) is not int or value <= 0:
        raise ValueError(f"{label} must be a positive integer")
    return value


def _git_identity(android_root: Path) -> tuple[str, str]:
    if (
        not android_root.is_absolute()
        or android_root.is_symlink()
        or not android_root.is_dir()
        or android_root.resolve(strict=True) != android_root
    ):
        raise ValueError("Android release root must be one canonical checkout")
    environment = {
        "PATH": "/usr/bin:/bin",
        "LANG": "C",
        "LC_ALL": "C",
        "GIT_NO_REPLACE_OBJECTS": "1",
    }

    def git(*arguments: str) -> str:
        try:
            completed = subprocess.run(
                ["/usr/bin/git", "-C", os.fspath(android_root), *arguments],
                check=False,
                capture_output=True,
                text=True,
                timeout=20,
                env=environment,
            )
        except (OSError, subprocess.TimeoutExpired) as error:
            raise ValueError("cannot authenticate Android release source") from error
        if completed.returncode != 0:
            raise ValueError("cannot authenticate Android release source")
        return completed.stdout.strip()

    if git("rev-parse", "--show-toplevel") != os.fspath(android_root):
        raise ValueError("Android release root is not the checkout top level")
    if git("status", "--porcelain=v1", "--untracked-files=all"):
        raise ValueError("Android release checkout is not clean")
    tracked = git("ls-files", "-v", "-z")
    if any(
        not entry.startswith("H ")
        for entry in tracked.split("\0")
        if entry
    ):
        raise ValueError("Android release checkout contains hidden index flags")
    commit = _sha40(git("rev-parse", "HEAD"), "Android release commit")
    tree = _sha40(git("rev-parse", "HEAD^{tree}"), "Android release tree")
    return commit, tree


def _validate_run_evidence(
    evidence: object,
    *,
    role: str,
    source_commit: str,
) -> dict[str, Any]:
    fields = {
        "run",
        "jobs",
        "actionsMetadata",
        "artifacts",
        "apkProducer",
        "p0AuthoritySha256",
        "p0BaseSha",
        "p0EventSha",
        "aggregateStatus",
    }
    if role == "review":
        fields.add("aggregateCheckRun")
    if not isinstance(evidence, dict) or set(evidence) != fields:
        raise ValueError(f"two-green {role} run evidence fields are not exact")
    run = evidence.get("run")
    run_fields = {
        "id", "attempt", "event", "ref", "headBranch", "headSha", "workflowId",
        "checkSuiteId", "reportedPullRequests", "createdAtUtc", "startedAtUtc",
        "completedAtUtc", "status", "conclusion",
    }
    if not isinstance(run, dict) or set(run) != run_fields:
        raise ValueError(f"two-green {role} run identity is not exact")
    _positive_integer(run.get("id"), f"two-green {role} run ID")
    _positive_integer(run.get("attempt"), f"two-green {role} run attempt")
    head = _sha40(run.get("headSha"), f"two-green {role} run head")
    expected_event = "push" if role == "main" else "pull_request"
    if (
        run.get("status") != "completed"
        or run.get("conclusion") != "success"
        or run.get("event") != expected_event
        or (role == "main" and run.get("ref") != TWO_GREEN.MAIN_REF)
        or (role == "main" and run.get("headBranch") != "main")
        or evidence.get("aggregateStatus") != "pass"
    ):
        raise ValueError(f"two-green {role} run or aggregate is not successful")
    if role == "main" and (
        head != source_commit
        or evidence.get("p0EventSha") != source_commit
        or evidence.get("p0BaseSha") != source_commit
    ):
        raise ValueError("two-green main run does not bind the exact release commit")
    jobs = evidence.get("jobs")
    if not isinstance(jobs, dict) or set(jobs) != set(TWO_GREEN.REQUIRED_JOB_NAMES):
        raise ValueError(f"two-green {role} governed job inventory is not exact")
    for name, row in jobs.items():
        if (
            not isinstance(row, dict)
            or set(row)
            != {
                "id", "status", "conclusion", "startedAtUtc", "completedAtUtc",
                "detailsUrl", "checkRunUrl",
            }
            or row.get("status") != "completed"
            or row.get("conclusion") != "success"
        ):
            raise ValueError(f"two-green {role} governed job is not successful: {name}")
    aggregate = jobs[TWO_GREEN.REQUIRED_JOB_NAMES[-1]]
    if aggregate["status"] != "completed" or aggregate["conclusion"] != "success":
        raise ValueError(f"two-green {role} aggregate job is not successful")
    _sha256(evidence.get("p0AuthoritySha256"), f"two-green {role} P0 authority")
    producer = evidence.get("apkProducer")
    if (
        not isinstance(producer, dict)
        or set(producer)
        != {
            "runAttempt",
            "jobsApiSnapshotSha256",
            "jobsApiSnapshotSizeBytes",
            "buildJob",
            "apkArtifact",
            "apk",
        }
    ):
        raise ValueError(f"two-green {role} APK producer authority is not exact")
    producer_attempt = _positive_integer(
        producer.get("runAttempt"), f"two-green {role} APK producer attempt"
    )
    if producer_attempt > run["attempt"]:
        raise ValueError(f"two-green {role} APK producer attempt is invalid")
    _sha256(
        producer.get("jobsApiSnapshotSha256"),
        f"two-green {role} APK producer jobs snapshot",
    )
    _positive_integer(
        producer.get("jobsApiSnapshotSizeBytes"),
        f"two-green {role} APK producer jobs snapshot size",
    )
    build = producer.get("buildJob")
    if (
        not isinstance(build, dict)
        or set(build)
        != {
            "id",
            "status",
            "conclusion",
            "startedAtUtc",
            "completedAtUtc",
            "detailsUrl",
            "checkRunUrl",
            "uploadStep",
        }
        or build.get("status") != "completed"
        or build.get("conclusion") != "success"
    ):
        raise ValueError(f"two-green {role} APK producer build is not successful")
    _positive_integer(build.get("id"), f"two-green {role} APK producer build ID")
    upload = build.get("uploadStep")
    if (
        not isinstance(upload, dict)
        or set(upload)
        != {
            "name",
            "number",
            "status",
            "conclusion",
            "startedAtUtc",
            "completedAtUtc",
        }
        or upload.get("name") != TWO_GREEN.APK_UPLOAD_STEP_NAME
        or upload.get("status") != "completed"
        or upload.get("conclusion") != "success"
    ):
        raise ValueError(f"two-green {role} APK upload step is not successful")
    _positive_integer(upload.get("number"), f"two-green {role} APK upload step number")
    artifact = producer.get("apkArtifact")
    expected_artifact_name = (
        f"chummer-android-api36-x64-debug-{run['id']}-{producer_attempt}"
    )
    if (
        not isinstance(artifact, dict)
        or set(artifact)
        != {
            "id",
            "name",
            "archiveDigest",
            "archiveSizeBytes",
            "createdAtUtc",
            "updatedAtUtc",
            "expiresAtUtc",
            "headSha",
        }
        or artifact.get("name") != expected_artifact_name
        or artifact.get("headSha") != head
        or not isinstance(artifact.get("archiveDigest"), str)
        or TWO_GREEN.ARTIFACT_DIGEST.fullmatch(artifact["archiveDigest"]) is None
    ):
        raise ValueError(f"two-green {role} APK artifact authority is not exact")
    _positive_integer(artifact.get("id"), f"two-green {role} APK artifact ID")
    _positive_integer(
        artifact.get("archiveSizeBytes"),
        f"two-green {role} APK artifact archive size",
    )
    apk = producer.get("apk")
    if (
        not isinstance(apk, dict)
        or set(apk) != {"fileName", "sha256", "sizeBytes", "archiveSha256"}
        or apk.get("fileName") != TWO_GREEN.P0.X64_APK_NAME
    ):
        raise ValueError(f"two-green {role} APK identity is not exact")
    _sha256(apk.get("sha256"), f"two-green {role} APK SHA-256")
    _sha256(apk.get("archiveSha256"), f"two-green {role} APK archive SHA-256")
    _positive_integer(apk.get("sizeBytes"), f"two-green {role} APK size")
    return run


def _validate_dependency_authority(
    authority: object,
    *,
    source_tree: str,
) -> dict[str, dict[str, Any]]:
    if not isinstance(authority, dict) or set(authority) != {"mode", "sources", "sha256"}:
        raise ValueError("two-green dependency graph fields are not exact")
    if authority.get("mode") != {"localCompatibilityTree": True, "packageOnly": False}:
        raise ValueError("two-green dependency graph mode is not exact")
    sources = authority.get("sources")
    expected_repositories = TWO_GREEN.P0.HOSTED.EXPECTED_SOURCES
    if not isinstance(sources, dict) or set(sources) != set(expected_repositories):
        raise ValueError("two-green dependency source inventory is not exact")
    for name, repository in expected_repositories.items():
        row = sources.get(name)
        expected_fields = {"repository", "tree"} if name == "android" else {
            "commit", "repository", "tree"
        }
        if (
            not isinstance(row, dict)
            or set(row) != expected_fields
            or row.get("repository") != repository
        ):
            raise ValueError(f"two-green dependency source is not exact: {name}")
        _sha40(row.get("tree"), f"two-green {name} dependency tree")
        if name == "android":
            if row["tree"] != source_tree:
                raise ValueError("two-green Android dependency tree differs")
        elif row.get("commit") != TWO_GREEN.P0.EXPECTED_DEPENDENCY_COMMITS[name]:
            raise ValueError(f"two-green dependency commit differs: {name}")
    unsigned = {"mode": authority["mode"], "sources": sources}
    if authority.get("sha256") != TWO_GREEN.canonical_sha256(unsigned):
        raise ValueError("two-green dependency graph digest is invalid")
    return sources


def _sealed_hub_package_sources(
    android_root: Path,
    *,
    sources: dict[str, dict[str, Any]],
    hub_producer_commit: str,
) -> dict[str, str]:
    """Read individual package sources from the exact sealed Presentation lock."""
    manifest = _strict_json(
        _stable_bytes(
            REPO_ROOT / "eng/internal-phone-beta-package-authority.json",
            label="internal package authority", limit=MAX_AUTHORITY_BYTES, owner_only=False,
        ),
        label="internal package authority",
    )
    presentation = manifest.get("presentationSource")
    binding = manifest.get("packagePlaneLock")
    if (
        not isinstance(presentation, dict)
        or presentation != sources["presentation"]
        or not isinstance(binding, dict)
        or binding.get("path") != "config/package-plane.lock.json"
        or binding.get("contractName") != "chummer6-ui.fresh-package-plane-lock"
        or type(binding.get("contractVersion")) is not int
        or type(binding.get("sizeBytes")) is not int
        or binding["sizeBytes"] <= 0
    ):
        raise ValueError("sealed Presentation package source binding differs")
    expected_digest = _sha256(binding.get("sha256"), "sealed Presentation lock digest")
    presentation_root = android_root.parent / "chummer-presentation"
    expected_identity = (presentation["commit"], presentation["tree"])
    if _git_identity(presentation_root) != expected_identity:
        raise ValueError("sealed Presentation checkout commit/tree differs")
    raw = _stable_bytes(
        presentation_root / binding["path"], label="sealed Presentation package lock",
        limit=MAX_AUTHORITY_BYTES, owner_only=False,
    )
    if len(raw) != binding["sizeBytes"] or hashlib.sha256(raw).hexdigest() != expected_digest:
        raise ValueError("sealed Presentation package lock bytes differ")
    lock = _strict_json(raw, label="sealed Presentation package lock")
    if (
        lock.get("contractName") != binding["contractName"]
        or type(lock.get("contractVersion")) is not int
        or lock["contractVersion"] != binding["contractVersion"]
    ):
        raise ValueError("sealed Presentation package lock contract differs")
    canonical = lock.get("canonicalOwnerFeed")
    ui_owner = lock.get("uiOwnerFeed")
    if (
        not isinstance(canonical, dict)
        or canonical.get("producerCommit") != hub_producer_commit
        or not isinstance(ui_owner, dict)
    ):
        raise ValueError("sealed Hub package producer authority differs")
    result: dict[str, str] = {}
    for feed, expected_ids in (
        (canonical, {"Chummer.Play.Contracts", "Chummer.Run.Contracts", "Chummer.Run.Completion"}),
        (ui_owner, {"Chummer.Campaign.Contracts"}),
    ):
        rows = feed.get("packages")
        if not isinstance(rows, list):
            raise ValueError("sealed Hub package source inventory is missing")
        seen: set[str] = set()
        for row in rows:
            if not isinstance(row, dict) or not isinstance(row.get("packageId"), str):
                raise ValueError("sealed Hub package source row is malformed")
            package_id = row["packageId"]
            if package_id in seen:
                raise ValueError("sealed Hub package source inventory is ambiguous")
            seen.add(package_id)
            if package_id not in expected_ids:
                continue
            if row.get("repository") != sources["hub"]["repository"]:
                raise ValueError("sealed Hub package source repository differs")
            result[package_id] = _sha40(row.get("commit"), f"sealed {package_id} source commit")
        if not expected_ids.issubset(seen):
            raise ValueError("sealed Hub package source inventory is incomplete")
    if _git_identity(presentation_root) != expected_identity:
        raise ValueError("sealed Presentation checkout commit/tree changed during capture")
    return result


def _validate_package_authority(
    path: Path,
    *,
    sources: dict[str, dict[str, Any]],
    hub_package_sources: dict[str, str],
) -> dict[str, dict[str, Any]]:
    value = _strict_json(
        _stable_bytes(
            path,
            label="release package authority",
            limit=MAX_AUTHORITY_BYTES,
            owner_only=True,
        ),
        label="release package authority",
    )
    if set(value) != {"contractName", "packagePins", "ownerPackagePins", "dependencyClosure"}:
        raise ValueError("release package authority fields are not exact")
    if value.get("contractName") != PACKAGE_AUTHORITY_CONTRACT:
        raise ValueError("release package authority contract differs")
    runtime = value.get("packagePins")
    if (
        not isinstance(runtime, list)
        or [row.get("package_id") if isinstance(row, dict) else None for row in runtime]
        != list(RUNTIME_PACKAGES)
        or any(row.get("commit") != sources["core-runtime"]["commit"] for row in runtime)
    ):
        raise ValueError("release package authority differs from two-green Core dependency")
    owner = value.get("ownerPackagePins")
    if (
        not isinstance(owner, list)
        or len(owner) != len(OWNER_PACKAGES)
        or {
            row.get("package_id") if isinstance(row, dict) else None for row in owner
        }
        != set(OWNER_PACKAGES)
    ):
        raise ValueError("release owner package authority inventory differs")
    owner_by_id: dict[str, dict[str, Any]] = {}
    for row in owner:
        assert isinstance(row, dict)
        package_id = row["package_id"]
        source_name = OWNER_PACKAGES[package_id]
        expected_commit = (
            hub_package_sources[package_id]
            if source_name == "hub"
            else sources[source_name]["commit"]
        )
        if (
            row.get("source_commit") != expected_commit
            or (
                source_name != "hub"
                and row.get("source_tree") != sources[source_name]["tree"]
            )
        ):
            raise ValueError(
                f"release owner package authority differs from two-green dependency: {source_name}"
            )
        _sha40(row.get("source_tree"), f"release {package_id} package source tree")
        owner_by_id[package_id] = row
    return owner_by_id


def _validate_current_dependency_pins(
    sources: dict[str, dict[str, Any]],
) -> str:
    manifest_path = REPO_ROOT / "eng/internal-phone-beta-package-authority.json"
    manifest = _strict_json(manifest_path.read_bytes(), label="internal package authority")
    source_graph = manifest.get("sourceGraph")
    presentation = manifest.get("presentationSource")
    if not isinstance(source_graph, dict) or not isinstance(presentation, dict):
        raise ValueError("internal package authority dependency pins are missing")
    expected = {
        # Android's frozen data/lang checkout is independent of both the Core
        # package-recipe commit and its compiled runtime source commit.
        "core-content": TWO_GREEN.P0.EXPECTED_DEPENDENCY_COMMITS["core-content"],
        "core-runtime": source_graph.get("coreRuntimeSourceCommit"),
        "registry": source_graph.get("registryCommit"),
        "ui-kit": source_graph.get("uiKitCommit"),
        "presentation": presentation.get("commit"),
        "media": TWO_GREEN.P0.EXPECTED_DEPENDENCY_COMMITS["media"],
    }
    for name, commit in expected.items():
        if commit != sources[name].get("commit"):
            raise ValueError(f"current release dependency pin differs from two-green graph: {name}")
    # Producer, individual package source, and runtime checkout are independent
    # roles. Authenticate package sources from the sealed lock when consumed;
    # the source graph also binds their ancestry to the runtime checkout.
    return _sha40(source_graph.get("hubProducerCommit"), "sealed Hub package producer commit")


def _validate_source_graph(
    path: Path,
    *,
    source_commit: str,
    source_tree: str,
    version_name: str,
    version_code: int,
    sources: dict[str, dict[str, Any]],
    policy_authorities: dict[str, Any],
    hub_package_sources: dict[str, str],
    package_owner_pins: dict[str, dict[str, Any]] | None,
) -> None:
    value = _strict_json(
        _stable_bytes(
            path,
            label="release source graph",
            limit=MAX_AUTHORITY_BYTES,
            owner_only=True,
        ),
        label="release source graph",
    )
    if value.get("contractName") != SOURCE_GRAPH_CONTRACT:
        raise ValueError("release source graph contract differs")
    if value.get("publicationAuthorized") is not False:
        raise ValueError("release source graph improperly authorizes publication")
    identity = value.get("releaseIdentity")
    if identity != {
        "packageId": PACKAGE_ID,
        "versionName": version_name,
        "versionCode": version_code,
        "intentAuthority": "explicit_build_input",
        "minimumExclusiveVersionCode": 11,
    }:
        raise ValueError("release source graph version differs from two-green eligibility")
    repositories = value.get("repositories")
    if not isinstance(repositories, list):
        raise ValueError("release source graph repository inventory is missing")
    by_name: dict[str, dict[str, Any]] = {}
    repository_fields = {
        "name", "role", "commit", "tree", "tree_sha256", "repository"
    }
    for row in repositories:
        if not isinstance(row, dict) or set(row) != repository_fields:
            raise ValueError("release source graph repository fields are not exact")
        name = row.get("name")
        if not isinstance(name, str) or name in by_name:
            raise ValueError("release source graph repository inventory is ambiguous")
        expected = SOURCE_GRAPH_REPOSITORY_AUTHORITY.get(name)
        if expected is None or (row.get("role"), row.get("repository")) != expected:
            raise ValueError("release source graph repository role or origin differs")
        _sha40(row.get("commit"), f"release source graph {name} commit")
        _sha40(row.get("tree"), f"release source graph {name} tree")
        _sha256(row.get("tree_sha256"), f"release source graph {name} tree digest")
        by_name[name] = row
    if len(by_name) != len(repositories):
        raise ValueError("release source graph repository inventory is ambiguous")
    if set(by_name) != SOURCE_GRAPH_REQUIRED_REPOSITORIES:
        raise ValueError("release source graph repository inventory is not exact")
    design = by_name["chummer6-design"]
    qualified_design = policy_authorities["design"]
    if (
        design["commit"] != qualified_design["commit"]
        or design["tree"] != qualified_design["tree"]
    ):
        raise ValueError("release source graph Design checkout differs from qualified policy")
    android = by_name.get("chummer-android")
    if (
        not isinstance(android, dict)
        or android.get("commit") != source_commit
        or android.get("tree") != source_tree
    ):
        raise ValueError("release source graph Android commit/tree differs from two-green eligibility")
    for source_name in (
        "presentation", "core-runtime", "hub", "registry", "ui-kit", "media"
    ):
        row = by_name.get(SOURCE_GRAPH_REPOSITORIES[source_name])
        if (
            not isinstance(row, dict)
            or row.get("commit") != sources[source_name]["commit"]
            or row.get("tree") != sources[source_name]["tree"]
        ):
            raise ValueError(f"release source graph differs from two-green dependency: {source_name}")
    owner = value.get("ownerPackagePins")
    if not isinstance(owner, list):
        raise ValueError("release source graph owner package pins are missing")
    owner_by_id = {
        row.get("package_id"): row
        for row in owner
        if isinstance(row, dict) and isinstance(row.get("package_id"), str)
    }
    if len(owner_by_id) != len(owner) or set(owner_by_id) != set(OWNER_PACKAGES):
        raise ValueError("release source graph owner package inventory differs")
    for package_id, source_name in OWNER_PACKAGES.items():
        row = owner_by_id[package_id]
        owner_repository = by_name[SOURCE_GRAPH_REPOSITORIES[source_name]]
        expected_commit = (
            hub_package_sources[package_id]
            if source_name == "hub"
            else sources[source_name]["commit"]
        )
        if (
            row.get("source_commit") != expected_commit
            or (
                source_name != "hub"
                and row.get("source_tree") != sources[source_name]["tree"]
            )
        ):
            raise ValueError(f"release source graph differs from two-green package source: {source_name}")
        _sha40(row.get("source_tree"), f"release source graph {package_id} source tree")
        if package_owner_pins is not None:
            package_pin = package_owner_pins[package_id]
            if (
                row.get("source_commit") != package_pin.get("source_commit")
                or row.get("source_tree") != package_pin.get("source_tree")
            ):
                raise ValueError(
                    f"release source graph differs from release package authority: {source_name}"
                )
        if row.get("source_authority") != {
            "owner_head_commit": owner_repository["commit"],
            "owner_head_tree": owner_repository["tree"],
            "relationship": OWNER_SOURCE_RELATIONSHIP,
            "verification": OWNER_SOURCE_VERIFICATION,
        }:
            raise ValueError(
                f"release source graph {source_name} package producer is not bound "
                "as an ancestor of its runtime/source repository head"
            )


def verify_release_eligibility(
    receipt_path: Path,
    approval_path: Path,
    *,
    android_root: Path,
    expected_version_name: str,
    expected_version_code: int | str,
    package_authority_path: Path | None = None,
    source_graph_path: Path | None = None,
    approval_effective_time: datetime | None = None,
) -> dict[str, Any]:
    raw = _stable_bytes(
        receipt_path,
        label="two-green eligibility receipt",
        limit=MAX_RECEIPT_BYTES,
        owner_only=True,
    )
    receipt = _strict_json(raw, label="two-green eligibility receipt")
    TWO_GREEN.validate_authority(receipt)
    approval = _verify_release_approval(
        approval_path,
        receipt_raw=raw,
        receipt=receipt,
        now=approval_effective_time,
    )
    expected_digest = approval["receiptSha256"]
    expected_policy = TWO_GREEN.policy_binding(
        TWO_GREEN.StableFile(TWO_GREEN.POLICY_PATH, "current two-green policy")
    )
    if receipt.get("policyAuthority") != expected_policy:
        raise ValueError("two-green eligibility policy differs from the current release gate")
    common = receipt.get("commonAuthority")
    assert isinstance(common, dict)
    common_fields = {
        "androidTree", "authorityClass", "proofScope", "dependencyGraph", "workflow",
        "wizardGate", "aggregateSchema", "requiredJourneys", "environmentPolicy",
        "buildEnvironmentCompatibilitySha256", "journeyEnvironmentCompatibilitySha256",
        "environmentCompatibilityStatus", "policyAuthorities",
    }
    if set(common) != common_fields:
        raise ValueError("two-green common authority fields are not exact")
    policy_authorities = DESIGN_POLICY.validate_policy_authorities(
        common.get("policyAuthorities"), android_root=android_root,
    )
    expected_environment = TWO_GREEN.ENVIRONMENT.policy_binding(
        TWO_GREEN.StableFile(
            TWO_GREEN.ENVIRONMENT_POLICY_PATH,
            "current API-36 environment policy",
        )
    )
    if (
        common.get("environmentPolicy") != expected_environment
        or common.get("environmentCompatibilityStatus") != "pass"
    ):
        raise ValueError("two-green environment compatibility did not pass the current policy")
    _sha256(
        common.get("buildEnvironmentCompatibilitySha256"),
        "two-green build environment compatibility",
    )
    _sha256(
        common.get("journeyEnvironmentCompatibilitySha256"),
        "two-green journey environment compatibility",
    )
    if (
        common.get("authorityClass") != TWO_GREEN.AUTHORITY_CLASS
        or common.get("proofScope") != TWO_GREEN.PROOF_SCOPE
        or common.get("aggregateSchema") != TWO_GREEN.AGGREGATE_SCHEMA
        or common.get("requiredJourneys") != list(TWO_GREEN.journey_map())
    ):
        raise ValueError("two-green aggregate authority differs from the governed gate")
    workflow_path = android_root / TWO_GREEN.WORKFLOW_PATH
    workflow_raw = workflow_path.read_bytes()
    if common.get("workflow") != {
        "path": TWO_GREEN.WORKFLOW_PATH,
        "sha256": hashlib.sha256(workflow_raw).hexdigest(),
        "sizeBytes": len(workflow_raw),
    }:
        raise ValueError("two-green workflow authority differs from the release source")
    if common.get("wizardGate") != TWO_GREEN.contract_binding(TWO_GREEN.DEFAULT_WIZARD_GATE):
        raise ValueError("two-green wizard gate differs from the release source")

    source_commit = _sha40(receipt.get("sourceCommit"), "two-green source commit")
    source_tree = _sha40(receipt.get("sourceTree"), "two-green source tree")
    local_commit, local_tree = _git_identity(android_root)
    if (source_commit, source_tree) != (local_commit, local_tree):
        raise ValueError("two-green Android commit/tree differs from the release checkout")
    try:
        version_code = int(str(expected_version_code))
    except ValueError as error:
        raise ValueError("expected release version code is not canonical") from error
    if str(version_code) != str(expected_version_code):
        raise ValueError("expected release version code is not canonical")
    if version_code <= TWO_GREEN.HISTORICAL_VERSION_CODE_FLOOR:
        raise ValueError("expected release version code is not newer than Preview.11")
    release_identity = receipt.get("releaseIdentity")
    if release_identity != {
        "packageId": PACKAGE_ID,
        "versionName": expected_version_name,
        "versionCode": version_code,
        "intentAuthority": "android_project_at_exact_main_tree",
    }:
        raise ValueError("two-green release version differs from the requested release")
    project = TWO_GREEN.StableFile(
        android_root / TWO_GREEN.PROJECT_PATH,
        "Android release project",
    )
    if TWO_GREEN.release_identity(project) != release_identity:
        raise ValueError("two-green release version differs from the Android project")
    project.recheck()

    review_run = _validate_run_evidence(
        receipt.get("reviewRun"), role="review", source_commit=source_commit
    )
    main_run = _validate_run_evidence(
        receipt.get("mainRun"), role="main", source_commit=source_commit
    )
    if receipt.get("decisionTimeUtc") != main_run["completedAtUtc"]:
        raise ValueError("two-green decision time differs from the main run completion")
    if review_run["id"] >= main_run["id"]:
        raise ValueError("two-green main run is not later than the reviewed run")

    sources = _validate_dependency_authority(
        common.get("dependencyGraph"), source_tree=source_tree
    )
    hub_producer_commit = _validate_current_dependency_pins(sources)
    hub_package_sources = (
        _sealed_hub_package_sources(
            android_root, sources=sources, hub_producer_commit=hub_producer_commit,
        )
        if package_authority_path is not None or source_graph_path is not None
        else {}
    )
    package_owner_pins = None
    if package_authority_path is not None:
        package_owner_pins = _validate_package_authority(
            package_authority_path,
            sources=sources,
            hub_package_sources=hub_package_sources,
        )
    if source_graph_path is not None:
        _validate_source_graph(
            source_graph_path,
            source_commit=source_commit,
            source_tree=source_tree,
            version_name=expected_version_name,
            version_code=version_code,
            sources=sources,
            policy_authorities=policy_authorities,
            hub_package_sources=hub_package_sources,
            package_owner_pins=package_owner_pins,
        )
    return {
        "contractName": TWO_GREEN.CONTRACT,
        "receiptSha256": expected_digest,
        "protectedApproval": approval,
        "eligibilitySha256": receipt["eligibilitySha256"],
        "sourceCommit": source_commit,
        "sourceTree": source_tree,
        "versionName": expected_version_name,
        "versionCode": version_code,
        "dependencyGraphSha256": common["dependencyGraph"]["sha256"],
        "environmentPolicySha256": common["environmentPolicy"]["sha256"],
        "buildEnvironmentCompatibilitySha256": common[
            "buildEnvironmentCompatibilitySha256"
        ],
        "journeyEnvironmentCompatibilitySha256": common[
            "journeyEnvironmentCompatibilitySha256"
        ],
        "mainRunId": main_run["id"],
        "mainRunAttempt": main_run["attempt"],
        "mainRunConclusion": "success",
        "mainAggregateConclusion": "success",
        "environmentCompatibilityStatus": "pass",
        "eligible": True,
        "internalTestingEligible": True,
        "publicationAuthorized": False,
        "googlePlayUploadAuthorized": False,
    }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--receipt", required=True, type=Path)
    parser.add_argument("--approval", required=True, type=Path)
    parser.add_argument("--android-root", required=True, type=Path)
    parser.add_argument("--expected-version-name", required=True)
    parser.add_argument("--expected-version-code", required=True)
    parser.add_argument("--package-authority", type=Path)
    parser.add_argument("--source-graph", type=Path)
    arguments = parser.parse_args(argv)
    try:
        binding = verify_release_eligibility(
            arguments.receipt,
            arguments.approval,
            android_root=arguments.android_root,
            expected_version_name=arguments.expected_version_name,
            expected_version_code=arguments.expected_version_code,
            package_authority_path=arguments.package_authority,
            source_graph_path=arguments.source_graph,
        )
        result = {
            "status": "pass",
            "releasePreparationEligible": True,
            "signingAuthorizedByReceipt": False,
            "publicationAuthorized": False,
            "googlePlayUploadAuthorized": False,
            "eligibility": binding,
            "failures": [],
        }
    except (OSError, ValueError) as error:
        result = {
            "status": "fail",
            "releasePreparationEligible": False,
            "signingAuthorizedByReceipt": False,
            "publicationAuthorized": False,
            "googlePlayUploadAuthorized": False,
            "failures": [str(error)],
        }
    print(json.dumps(result, sort_keys=True))
    return 0 if result["status"] == "pass" else 2


if __name__ == "__main__":
    raise SystemExit(main())
