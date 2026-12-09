#!/usr/bin/env python3
"""Fail-closed source and generated-asset guard for the native compile check."""

from __future__ import annotations

import argparse
import glob
import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path
from typing import Any, Iterable


SCHEMA = "chummer.android.native-compile-graph/v1"
DEFAULT_PROJECT = Path("tests/Chummer.Android.Native.CompileCheck/Chummer.Android.Native.CompileCheck.csproj")
INPUTS_FILE = "NativeCompileInputs.props"
PROOF_CAPTURE_CONDITION = "'$(ChummerNativeProofCaptureTests)' == 'true'"
PROOF_CAPTURE_INPUTS = (
    "../../src/Chummer.Android/Proof/Api36ProofState.cs",
    "../../src/Chummer.Android/Proof/Api36ProofStatePublisher.cs",
)


def _is_within(path: Path, root: Path) -> bool:
    try:
        path.relative_to(root)
        return True
    except ValueError:
        return False


def _first_symlink(path: Path) -> Path | None:
    # Inspect lexical components before resolve() erases link identity. Walk from
    # the root so a looping/linking parent is rejected before touching its child.
    absolute = path.absolute()
    for component in (*reversed(absolute.parents), absolute):
        if component.is_symlink():
            return component
    return None


def _default_workspace_root(repo_root: Path) -> Path:
    """Resolve the owning workspace, including its validated integration shelves."""
    for candidate in (repo_root, *repo_root.parents):
        if (candidate / ".integration-worktrees").is_dir():
            return candidate.resolve()
    return repo_root.parent.resolve()


def _load_json(path: Path) -> dict[str, Any]:
    value = json.loads(path.read_text(encoding="utf-8"))
    if not isinstance(value, dict):
        raise ValueError(f"Expected a JSON object: {path}")
    return value


def _compile_includes(inputs_path: Path, proof_capture_tests: bool = False) -> list[str]:
    root = ET.parse(inputs_path).getroot()
    # This is a closed input manifest, not a general MSBuild evaluator. Do not
    # count conditionally excluded files as though the compiler consumed them.
    if root.tag != "Project" or root.attrib:
        raise ValueError("unsupported-input-manifest-root")
    includes: list[str] = []
    proof_groups = 0
    for group in root:
        if group.tag != "ItemGroup" or set(group.attrib) - {"Condition"}:
            raise ValueError("unsupported-input-manifest-group")
        condition = group.attrib.get("Condition")
        if condition not in (None, PROOF_CAPTURE_CONDITION):
            raise ValueError("unsupported-input-manifest-condition")
        group_inputs: list[str] = []
        for element in group:
            if (element.tag != "Compile" or "Include" not in element.attrib
                    or set(element.attrib) - {"Include", "Link"} or len(element)):
                raise ValueError("unsupported-compile-input-declaration")
            group_inputs.append(element.attrib["Include"])
        if condition == PROOF_CAPTURE_CONDITION:
            proof_groups += 1
            if len(group_inputs) != 2 or set(group_inputs) != set(PROOF_CAPTURE_INPUTS):
                raise ValueError("proof-capture-input-set-mismatch")
            if proof_capture_tests:
                includes.extend(group_inputs)
        else:
            if any(value.startswith("../../src/Chummer.Android/Proof/") for value in group_inputs):
                raise ValueError("proof-capture-input-requires-explicit-opt-in")
            includes.extend(group_inputs)
    if proof_groups > 1 or proof_capture_tests and proof_groups != 1:
        raise ValueError("proof-capture-input-group-count")
    return includes


def verify_source_graph(
    repo_root: Path, project_path: Path, *, proof_capture_tests: bool = False,
) -> tuple[list[Path], list[str]]:
    if type(proof_capture_tests) is not bool:
        return [], ["proof-capture-option-must-be-boolean"]
    for label, path in (("source-root", repo_root), ("compile-project", project_path)):
        symlink = _first_symlink(path)
        if symlink is not None:
            return [], [f"{label}-symlink:{symlink}"]
    repo_root = repo_root.resolve()
    project_path = project_path.resolve()
    issues: list[str] = []
    if not _is_within(project_path, repo_root) or not project_path.is_file():
        return [], [f"compile-project-unavailable:{project_path}"]

    project_text = project_path.read_text(encoding="utf-8")
    if "<EnableDefaultCompileItems>false</EnableDefaultCompileItems>" not in project_text:
        issues.append("default-compile-items-must-be-disabled")
    expected_import = f'<Import Project="{INPUTS_FILE}" />'
    if project_text.count(expected_import) != 1:
        issues.append("owned-input-manifest-import-required")
    if "<Compile Include=" in project_text:
        issues.append("compile-items-must-live-in-owned-input-manifest")

    inputs_path = project_path.parent / INPUTS_FILE
    if not inputs_path.is_file() or inputs_path.is_symlink():
        return [], issues + [f"owned-input-manifest-unavailable:{inputs_path}"]

    try:
        includes = _compile_includes(inputs_path, proof_capture_tests)
    except (ET.ParseError, OSError, ValueError) as error:
        return [], issues + [f"owned-input-manifest-invalid:{error}"]
    if len(includes) != len(set(includes)):
        issues.append("duplicate-compile-input")
    compiled: list[Path] = []
    for include in includes:
        # These files belong to the imported manifest, including when the
        # Career harness imports it. Do not evaluate arbitrary MSBuild syntax.
        anchored_stubs = {
            "$(MSBuildThisFileDirectory)CompileStubs.cs": "CompileStubs.cs",
            "$(MSBuildThisFileDirectory)MauiGlobalUsings.cs": "MauiGlobalUsings.cs",
        }
        resolved_include = anchored_stubs.get(include, include)
        if "$" in resolved_include:
            issues.append(f"unsupported-compile-input-property:{include}")
            continue
        if Path(include).is_absolute() or "**" in include:
            issues.append(f"unsafe-compile-input:{include}")
            continue
        matches = sorted(Path(value) for value in glob.glob(str(project_path.parent / resolved_include)))
        if not matches:
            issues.append(f"compile-input-unavailable:{include}")
            continue
        for match in matches:
            symlink = _first_symlink(match)
            if symlink is not None:
                issues.append(f"compile-input-symlink:{include}:{symlink}")
                continue
            match = match.resolve()
            if not match.is_file() or not _is_within(match, repo_root):
                issues.append(f"compile-input-outside-owned-source:{include}:{match}")
                continue
            compiled.append(match)

    if issues:
        return sorted(set(compiled)), sorted(set(issues))

    if len(compiled) != len(set(compiled)):
        issues.append("compile-input-resolves-more-than-once")
    compiled_set = set(compiled)
    proof_root = repo_root / "src/Chummer.Android/Proof"
    actual_proof = {path for path in compiled_set if _is_within(path, proof_root)}
    expected_proof = ({(project_path.parent / value).resolve() for value in PROOF_CAPTURE_INPUTS}
                      if proof_capture_tests else set())
    if actual_proof != expected_proof:
        issues.append("proof-capture-resolved-input-set-mismatch")
    native_root = repo_root / "src/Chummer.Android/Native"
    expected_native = set(native_root.glob("*.cs"))
    actual_native = {path for path in compiled_set if path.parent == native_root}
    if actual_native != expected_native:
        missing = sorted(str(path.relative_to(repo_root)) for path in expected_native - actual_native)
        unexpected = sorted(str(path.relative_to(repo_root)) for path in actual_native - expected_native)
        issues.append(f"native-input-set-mismatch:missing={missing}:unexpected={unexpected}")

    required_owned = {
        repo_root / "src/Chummer.Android/MainShell.cs",
        repo_root / "src/Chummer.Android/MauiProgram.cs",
        repo_root / "src/Chummer.Android/Platform/IAndroidImageDocumentService.cs",
        project_path.parent / "CompileStubs.cs",
    }
    for required in sorted(required_owned):
        if required not in compiled_set:
            issues.append(f"required-owned-input-missing:{required.relative_to(repo_root)}")
    platform_android = repo_root / "src/Chummer.Android/Platforms/Android"
    for path in compiled_set:
        if _is_within(path, platform_android):
            issues.append(f"android-framework-source-in-neutral-gate:{path.relative_to(repo_root)}")

    if issues:
        return sorted(compiled_set), sorted(set(issues))

    combined = "\n".join(path.read_text(encoding="utf-8") for path in compiled)
    maui_program = (repo_root / "src/Chummer.Android/MauiProgram.cs").read_text(encoding="utf-8")
    registrations = re.findall(
        r"AddSingleton<(?P<contract>IAndroid[A-Za-z0-9_]+),\s*(?P<implementation>Android[A-Za-z0-9_]+)>",
        maui_program,
    )
    for contract, implementation in registrations:
        if re.search(rf"\binterface\s+{re.escape(contract)}\b", combined) is None:
            issues.append(f"registered-contract-not-compiled:{contract}")
        if re.search(rf"\bclass\s+{re.escape(implementation)}\b", combined) is None:
            issues.append(f"registered-implementation-not-compiled-or-stubbed:{implementation}")
    return sorted(compiled_set), sorted(set(issues))


def _project_references_from_assets(assets: dict[str, Any], project_dir: Path) -> Iterable[tuple[str, Path]]:
    restore = assets.get("project", {}).get("restore", {})
    project_path = restore.get("projectPath")
    if isinstance(project_path, str):
        yield "assets:restore-project", Path(project_path)
    for identity, metadata in assets.get("libraries", {}).items():
        if not isinstance(metadata, dict) or metadata.get("type") != "project":
            continue
        for key in ("path", "msbuildProject"):
            raw = metadata.get(key)
            if isinstance(raw, str):
                candidate = Path(raw)
                yield f"assets:{identity}:{key}", candidate if candidate.is_absolute() else project_dir / candidate


def _project_references_from_dgspec(dgspec: dict[str, Any]) -> Iterable[tuple[str, Path]]:
    projects = dgspec.get("projects", {})
    if not isinstance(projects, dict):
        return
    for identity, metadata in projects.items():
        if isinstance(identity, str) and identity.endswith(".csproj"):
            yield "dgspec:project", Path(identity)
        if not isinstance(metadata, dict):
            continue
        restore = metadata.get("restore", {})
        for key in ("projectPath", "projectUniqueName"):
            raw = restore.get(key) if isinstance(restore, dict) else None
            if isinstance(raw, str) and raw.endswith(".csproj"):
                yield f"dgspec:restore:{key}", Path(raw)
        frameworks = metadata.get("frameworks", {})
        if not isinstance(frameworks, dict):
            continue
        for framework in frameworks.values():
            references = framework.get("projectReferences", {}) if isinstance(framework, dict) else {}
            if isinstance(references, dict):
                for raw in references:
                    if isinstance(raw, str) and raw.endswith(".csproj"):
                        yield "dgspec:project-reference", Path(raw)


def verify_asset_graph(
    project_path: Path,
    workspace_root: Path,
    assets_root: Path | None = None,
) -> tuple[list[Path], list[str]]:
    for label, path in (("compile-project", project_path), ("workspace-root", workspace_root)):
        symlink = _first_symlink(path)
        if symlink is not None:
            return [], [f"{label}-symlink:{symlink}"]
    project_path = project_path.resolve()
    workspace_root = workspace_root.resolve()
    project_dir = project_path.parent
    obj_input = assets_root or project_dir / "obj"
    symlink = _first_symlink(obj_input)
    if symlink is not None:
        return [], [f"generated-assets-root-symlink:{symlink}"]
    obj_dir = obj_input.resolve()
    assets_path = obj_dir / "project.assets.json"
    issues: list[str] = []
    referenced: list[Path] = []
    own_restore: list[Path] = []
    if not assets_path.is_file() or assets_path.is_symlink():
        return [], [f"generated-assets-missing:{assets_path}"]
    try:
        references = list(_project_references_from_assets(_load_json(assets_path), project_dir))
    except (OSError, ValueError, json.JSONDecodeError) as error:
        return [], [f"generated-assets-invalid:{assets_path}:{error}"]

    dgspecs = sorted(obj_dir.glob("*.nuget.dgspec.json"))
    if len(dgspecs) != 1:
        issues.append(f"generated-dgspec-count:{len(dgspecs)}")
    for dgspec_path in dgspecs:
        if dgspec_path.is_symlink():
            issues.append(f"generated-dgspec-symlink:{dgspec_path}")
            continue
        try:
            references.extend(_project_references_from_dgspec(_load_json(dgspec_path)))
        except (OSError, ValueError, json.JSONDecodeError) as error:
            issues.append(f"generated-dgspec-invalid:{dgspec_path}:{error}")

    for origin, raw_path in references:
        candidate = raw_path if raw_path.is_absolute() else project_dir / raw_path
        symlink = _first_symlink(candidate)
        if symlink is not None:
            issues.append(f"project-reference-symlink:{origin}:{symlink}")
            continue
        resolved = candidate.resolve()
        referenced.append(resolved)
        if origin in {"assets:restore-project", "dgspec:project"}:
            own_restore.append(resolved)
        if not _is_within(resolved, workspace_root):
            issues.append(f"project-reference-outside-workspace:{origin}:{resolved}")
        elif not resolved.is_file():
            issues.append(f"project-reference-missing:{origin}:{resolved}")
        if origin == "assets:restore-project" and resolved != project_path:
            issues.append(f"generated-assets-bound-to-different-project:{resolved}")
    if project_path not in own_restore:
        issues.append(f"generated-assets-not-bound-to-current-project:{project_path}")
    return sorted(set(referenced)), sorted(set(issues))


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repo-root", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--project", type=Path)
    parser.add_argument("--workspace-root", type=Path)
    parser.add_argument("--require-assets", action="store_true")
    parser.add_argument("--assets-only", action="store_true")
    parser.add_argument("--assets-root", type=Path)
    parser.add_argument("--proof-capture-tests", choices=("false", "true"), default="false")
    args = parser.parse_args()
    proof_capture_tests = args.proof_capture_tests == "true"
    if proof_capture_tests and args.assets_only:
        parser.error("proof capture requires source verification; --assets-only is insufficient")

    # Reject lexical links before resolving MSBuild's legitimate /../.. root.
    # Workspace ancestry must be inferred from the canonical repository, not
    # the lexical parent of that unresolved path. Other inputs retain their
    # lexical spelling until their respective validators inspect them.
    repo_root = args.repo_root.absolute()
    project_path = (args.project or repo_root / DEFAULT_PROJECT).absolute()
    workspace_root = (args.workspace_root or repo_root.parent).absolute()
    compiled: list[Path] = []
    issues: list[str] = []
    referenced: list[Path] = []
    root_symlink = _first_symlink(repo_root)
    if root_symlink is not None:
        issues.append(f"source-root-symlink:{root_symlink}")
    else:
        repo_root = repo_root.resolve()
        if args.workspace_root is None:
            workspace_root = _default_workspace_root(repo_root)
        if not args.assets_only:
            compiled, issues = verify_source_graph(repo_root, project_path, proof_capture_tests=proof_capture_tests)
        if args.require_assets or args.assets_only:
            referenced, asset_issues = verify_asset_graph(
                project_path, workspace_root, args.assets_root,
            )
            issues.extend(asset_issues)
    payload = {
        "schema": SCHEMA,
        "status": "pass" if not issues else "blocked",
        "repoRoot": str(repo_root),
        "workspaceRoot": str(workspace_root),
        "compileProject": str(project_path),
        "compiledOwnedSourceCount": len(compiled),
        "proofCaptureTests": proof_capture_tests,
        "generatedProjectReferenceCount": len(referenced),
        "issues": sorted(set(issues)),
    }
    print(json.dumps(payload, indent=2, sort_keys=True))
    return 0 if not issues else 2


if __name__ == "__main__":
    raise SystemExit(main())
