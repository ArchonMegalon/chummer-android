import copy
import contextlib
import hashlib
import io
import json
import os
import tempfile
import unittest
import warnings
import zipfile
from pathlib import Path
from unittest.mock import patch

from scripts.verify_android_content_bundle import (
    AAB_PACKAGED_ROOT,
    APPROVED_NATIVE_SR5_EXTENSIONS,
    CANONICAL_BUNDLE_DIGEST,
    CORE_REVISION,
    MANIFEST_ENTRY,
    PACKAGED_ROOT,
    SCHEMA,
    _bundle_digest,
    main,
    validate_manifest,
    verify_apk,
    verify_aab,
    verify_manifest_against_source,
    verify_project_contract,
)


REPO_ROOT = Path(__file__).resolve().parents[1]
MANIFEST_PATH = (
    REPO_ROOT / "src/Chummer.Android/Content/chummer-content-manifest.json"
)


class AndroidContentBundleTests(unittest.TestCase):
    def make_manifest(self, files: dict[str, bytes]) -> tuple[dict, bytes]:
        entries = [
            {
                "path": path,
                "size": len(value),
                "sha256": hashlib.sha256(value).hexdigest(),
            }
            for path, value in sorted(files.items())
        ]
        manifest = {
            "schema": SCHEMA,
            "coreRevision": CORE_REVISION,
            "bundleDigest": _bundle_digest(entries),
            "files": entries,
        }
        return manifest, (json.dumps(manifest, indent=2) + "\n").encode()

    def make_catalogs(self) -> dict[str, bytes]:
        return {
            "data/lifemodules.xml": b"<chummer />",
            "data/nested/catalog.xml": b"<chummer />",
            "lang/en-us.xml": b"<chummer />",
            "lang/nested/de-de.xml": b"<chummer />",
            "customdata/Chrome Flesh Stealth Errata/manifest.xml": b"<manifest />",
            "customdata/Chrome Flesh Stealth Errata/amend_cyberware.xml": b"<chummer />",
        }

    def write_apk(
        self,
        apk_path: Path,
        files: dict[str, bytes],
        manifest_bytes: bytes,
        *,
        omit: str | None = None,
        tamper: str | None = None,
        duplicate: str | None = None,
        packaged_root: str = PACKAGED_ROOT,
    ) -> None:
        with zipfile.ZipFile(apk_path, "w") as archive:
            archive.writestr(f"{packaged_root}/manifest.json", manifest_bytes)
            for relative, value in sorted(files.items()):
                if relative == omit:
                    continue
                entry = f"{packaged_root}/{relative}"
                archive.writestr(entry, b"tampered" if relative == tamper else value)
                if relative == duplicate:
                    archive.writestr(entry, value)

    def test_android_runtime_contract_is_atomic_reusable_and_before_di(self) -> None:
        self.assertEqual([], verify_project_contract(REPO_ROOT))
        materializer = (
            REPO_ROOT
            / "src/Chummer.Android/Platforms/Android/AndroidBundledContentMaterializer.cs"
        ).read_text(encoding="utf-8")
        self.assertIn("VerifyMaterializedContent(destinationRoot, manifest);", materializer)
        self.assertIn("QuarantineInvalidGeneration", materializer)
        self.assertIn("CleanupInterruptedStaging(contentContainer);", materializer)
        self.assertIn('".staging-*"', materializer)
        self.assertIn("DeleteOwnedTree(stagingRoot);", materializer)
        self.assertNotIn("Directory.Delete(destinationRoot", materializer)
        self.assertNotIn("SearchOption.AllDirectories", materializer)

    def test_committed_manifest_contains_pinned_core_catalog_and_approved_native_extensions(self) -> None:
        manifest = json.loads(MANIFEST_PATH.read_text(encoding="utf-8"))
        self.assertEqual([], validate_manifest(manifest))
        self.assertEqual(CORE_REVISION, manifest["coreRevision"])
        entries = manifest["files"]
        extensions = {
            entry["path"]: (entry["size"], entry["sha256"])
            for entry in entries if entry["path"] in APPROVED_NATIVE_SR5_EXTENSIONS
        }
        self.assertEqual(APPROVED_NATIVE_SR5_EXTENSIONS, extensions)
        base = [entry for entry in entries if entry["path"] not in extensions]
        self.assertEqual(CANONICAL_BUNDLE_DIGEST, _bundle_digest(base))
        self.assertEqual(331, len(base))
        self.assertEqual(18_893_334, sum(entry["size"] for entry in base))
        custom_paths = [entry["path"] for entry in base if entry["path"].startswith("customdata/")]
        self.assertEqual(220, len(custom_paths))
        self.assertIn("customdata/Chrome Flesh Stealth Errata/manifest.xml", custom_paths)

    def test_verifier_receipt_is_self_contained_and_digest_bound(self) -> None:
        verifier = (
            REPO_ROOT / "scripts/verify_android_content_bundle.py"
        ).read_text(encoding="utf-8")
        for field in (
            '"apkSha256"',
            '"manifestSha256"',
            '"bundleDigest"',
            '"canonicalFileCount"',
            '"canonicalByteCount"',
            '"coreRevision"',
            '"status"',
            '"issues"',
        ):
            with self.subTest(field=field):
                self.assertIn(field, verifier)
        self.assertIn('parser.add_argument("--receipt", type=Path)', verifier)

    def test_signed_apk_verifier_hashes_every_canonical_file(self) -> None:
        files = self.make_catalogs()
        manifest, manifest_bytes = self.make_manifest(files)
        with tempfile.TemporaryDirectory() as temporary_directory:
            apk_path = Path(temporary_directory) / "candidate.apk"
            self.write_apk(apk_path, files, manifest_bytes)

            packaged_count, issues = verify_apk(apk_path, manifest, manifest_bytes)
            self.assertEqual(len(files), packaged_count)
            self.assertEqual([], issues)

    def test_signed_apk_verifier_reports_actual_count_for_incomplete_bundle(self) -> None:
        files = self.make_catalogs()
        manifest, manifest_bytes = self.make_manifest(files)
        missing = "data/lifemodules.xml"
        with tempfile.TemporaryDirectory() as temporary_directory:
            apk_path = Path(temporary_directory) / "candidate.apk"
            self.write_apk(apk_path, files, manifest_bytes, omit=missing)

            packaged_count, issues = verify_apk(apk_path, manifest, manifest_bytes)
            self.assertEqual(len(files) - 1, packaged_count)
            self.assertTrue(any("canonical-content-missing" in issue for issue in issues))

    def test_profile_customdata_cannot_be_omitted_or_tampered(self) -> None:
        files = self.make_catalogs()
        manifest, manifest_bytes = self.make_manifest(files)
        target = "customdata/Chrome Flesh Stealth Errata/amend_cyberware.xml"
        self.assertEqual([], validate_manifest(manifest))
        with tempfile.TemporaryDirectory() as temporary_directory:
            apk_path = Path(temporary_directory) / "candidate.apk"
            self.write_apk(apk_path, files, manifest_bytes, omit=target)
            _, missing = verify_apk(apk_path, manifest, manifest_bytes)
            self.assertTrue(any("canonical-content-missing" in issue and target in issue for issue in missing))
            self.write_apk(apk_path, files, manifest_bytes, tamper=target)
            _, tampered = verify_apk(apk_path, manifest, manifest_bytes)
            self.assertTrue(any("sha256-mismatch" in issue and target in issue for issue in tampered))

    def test_customdata_paths_preserve_the_same_traversal_boundary(self) -> None:
        for unsafe in ("customdata/../outside.xml", "customdata/pack/../../outside.xml",
                       "customdata//pack/manifest.xml", "customdata/pack/./manifest.xml",
                       "customdata/pack\\manifest.xml", "customdata/C:/manifest.xml",
                       "/customdata/pack/manifest.xml", "private/manifest.xml"):
            with self.subTest(unsafe=unsafe):
                files = self.make_catalogs() | {unsafe: b"<manifest />"}
                manifest, _ = self.make_manifest(files)
                self.assertTrue(any("path-unsafe" in issue for issue in validate_manifest(manifest)))

    def test_signed_apk_verifier_rejects_tampering_and_duplicate_members(self) -> None:
        files = self.make_catalogs()
        manifest, manifest_bytes = self.make_manifest(files)
        target = "data/lifemodules.xml"
        with tempfile.TemporaryDirectory() as temporary_directory:
            apk_path = Path(temporary_directory) / "candidate.apk"
            with warnings.catch_warnings():
                warnings.simplefilter("ignore", UserWarning)
                self.write_apk(
                    apk_path,
                    files,
                    manifest_bytes,
                    tamper=target,
                    duplicate="lang/en-us.xml",
                )

            _, issues = verify_apk(apk_path, manifest, manifest_bytes)
            self.assertTrue(any("duplicate-members" in issue for issue in issues))
            self.assertTrue(any("sha256-mismatch" in issue for issue in issues))

    def test_manifest_validation_rejects_traversal_tamper_and_wrong_revision(self) -> None:
        manifest, _ = self.make_manifest(self.make_catalogs())
        traversal = copy.deepcopy(manifest)
        traversal["files"][0]["path"] = "data/../lang/en-us.xml"
        self.assertTrue(any("path-unsafe" in issue for issue in validate_manifest(traversal)))

        tampered = copy.deepcopy(manifest)
        tampered["files"][0]["size"] += 1
        self.assertIn("content-manifest-bundle-digest-mismatch", validate_manifest(tampered))

        wrong_revision = copy.deepcopy(manifest)
        wrong_revision["coreRevision"] = "0" * 40
        self.assertIn("content-manifest-core-revision-invalid", validate_manifest(wrong_revision))

    def write_export(self, core_root: Path, files: dict[str, bytes]) -> None:
        for relative, value in files.items():
            path = core_root / "Chummer" / relative
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(value)

    def test_export_without_git_checks_every_file_against_a_fixed_digest(self) -> None:
        files = self.make_catalogs()
        manifest, _ = self.make_manifest(files)
        mutations = {
            "unchanged": files,
            "same-size-change": files | {"lang/en-us.xml": b"<changed />"},
            "truncated": files | {"lang/en-us.xml": b""},
            "missing": {p: b for p, b in files.items() if p != "data/lifemodules.xml"},
            "extra-hidden-file": files | {"customdata/.extra": b"extra"},
        }
        for name, exported in mutations.items():
            with self.subTest(name=name), tempfile.TemporaryDirectory() as temporary:
                core_root = Path(temporary)
                self.write_export(core_root, exported)
                # Small fixtures stand in for the independently pinned production digest.
                with patch("scripts.verify_android_content_bundle.CANONICAL_BUNDLE_DIGEST", manifest["bundleDigest"]), \
                     patch("scripts.verify_android_content_bundle.subprocess.run", side_effect=AssertionError("export must not call Git")):
                    issues = verify_manifest_against_source(manifest, core_root, exported_source=True)
                if name == "unchanged":
                    self.assertEqual([], issues)
                else:
                    self.assertIn("canonical-content-export-digest-mismatch", issues)

    def test_export_rejects_self_consistent_untrusted_content_and_manifest(self) -> None:
        files = self.make_catalogs()
        manifest, _ = self.make_manifest(files)
        with tempfile.TemporaryDirectory() as temporary:
            core_root = Path(temporary)
            self.write_export(core_root, files)
            self.assertIn("canonical-content-export-digest-mismatch",
                          verify_manifest_against_source(manifest, core_root, exported_source=True))
            self.assertTrue(any("git-provenance-unavailable" in issue
                                for issue in verify_manifest_against_source(manifest, core_root)))

    def test_export_rejects_unsafe_paths_symlinks_and_special_files(self) -> None:
        files = self.make_catalogs()
        manifest, _ = self.make_manifest(files)
        cases = ("unsafe", "file-link", "directory-link", "broken-link", "segment-link",
                 "content-link", "core-link", "ancestor-link", "missing-segment", "fifo")
        for case in cases:
            with self.subTest(case=case), tempfile.TemporaryDirectory() as temporary:
                base = Path(temporary)
                core_root = base / "parent/core"
                self.write_export(core_root, files)
                content = core_root / "Chummer"
                if case == "unsafe":
                    (content / "data/bad\\name.xml").write_bytes(b"extra")
                elif case in {"file-link", "directory-link", "broken-link"}:
                    target = {"file-link": content / "lang/en-us.xml",
                              "directory-link": content / "lang", "broken-link": base / "absent"}[case]
                    (content / "data/extra").symlink_to(target)
                elif case == "fifo":
                    os.mkfifo(content / "data/extra")
                else:
                    target = {"segment-link": content / "lang", "content-link": content,
                              "core-link": core_root, "ancestor-link": core_root.parent,
                              "missing-segment": content / "lang"}[case]
                    moved = base / "moved"
                    target.rename(moved)
                    if case != "missing-segment":
                        target.symlink_to(moved, target_is_directory=True)
                with patch("scripts.verify_android_content_bundle.CANONICAL_BUNDLE_DIGEST", manifest["bundleDigest"]):
                    self.assertTrue(verify_manifest_against_source(manifest, core_root, exported_source=True))

    def test_export_rejects_wrong_pin_digest_and_altered_manifest(self) -> None:
        files = self.make_catalogs()
        manifest, _ = self.make_manifest(files)
        changed = copy.deepcopy(manifest)
        changed["files"][0]["size"] += 1
        changed["bundleDigest"] = _bundle_digest(changed["files"])
        variants = [manifest | {"coreRevision": "0" * 40},
                    manifest | {"bundleDigest": "0" * 64},
                    manifest | {"unexpected": "field"}, changed]
        with tempfile.TemporaryDirectory() as temporary:
            core_root = Path(temporary)
            self.write_export(core_root, files)
            with patch("scripts.verify_android_content_bundle.CANONICAL_BUNDLE_DIGEST", manifest["bundleDigest"]):
                for variant in variants:
                    with self.subTest(manifest=variant):
                        self.assertTrue(verify_manifest_against_source(variant, core_root, exported_source=True))

    def test_export_cli_still_verifies_apk_and_packaged_manifest_bytes(self) -> None:
        files = self.make_catalogs()
        manifest, manifest_bytes = self.make_manifest(files)
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            self.write_export(root, files)
            manifest_path = root / "manifest.json"
            manifest_path.write_bytes(manifest_bytes)
            apk_path = root / "candidate.apk"
            argv = ["verifier", "--check", "--exported-source", "--repo-root", str(REPO_ROOT),
                    "--core-root", str(root), "--manifest", str(manifest_path), "--apk", str(apk_path)]
            for case in ("valid", "content-tamper", "manifest-tamper", "invalid-manifest", "empty-manifest", "null-files"):
                with self.subTest(case=case):
                    manifest_path.write_bytes(manifest_bytes)
                    self.write_apk(apk_path, files, manifest_bytes + (b" " if case == "manifest-tamper" else b""),
                                   tamper="lang/en-us.xml" if case == "content-tamper" else None)
                    if case == "invalid-manifest":
                        manifest_path.write_text(json.dumps(manifest | {"files": [{}]}))
                    elif case == "empty-manifest":
                        manifest_path.write_text("{}")
                    elif case == "null-files":
                        manifest_path.write_text(json.dumps(manifest | {"files": None}))
                    output = io.StringIO()
                    with patch("sys.argv", argv), contextlib.redirect_stdout(output), \
                         patch("scripts.verify_android_content_bundle.CANONICAL_BUNDLE_DIGEST", manifest["bundleDigest"]), \
                         patch("scripts.verify_android_content_bundle.subprocess.run", side_effect=AssertionError("export must not call Git")):
                        result = main()
                    payload = json.loads(output.getvalue())
                    self.assertEqual(0 if case == "valid" else 2, result)
                    self.assertEqual("exported-source", payload["sourceVerificationMode"])
                    self.assertEqual(CORE_REVISION, payload["coreRevision"])
                    if case == "valid":
                        self.assertEqual(len(files), payload["apkCanonicalFileCount"])
                    if case == "manifest-tamper":
                        self.assertIn("signed-apk-content-manifest-bytes-mismatch", payload["issues"])

    def test_export_cli_requires_explicit_check_and_root(self) -> None:
        for arguments in (["--check"], ["--write-manifest", "--core-root", "/unused"]):
            with self.subTest(arguments=arguments), patch("sys.argv", ["verifier", "--exported-source", *arguments]), \
                 contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit) as raised:
                main()
            self.assertEqual(2, raised.exception.code)


    def test_unsigned_aab_hashes_current_catalogs_including_customdata(self) -> None:
        files = self.make_catalogs()
        manifest, manifest_bytes = self.make_manifest(files)
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "candidate.aab"
            self.write_apk(path, files, manifest_bytes, packaged_root=AAB_PACKAGED_ROOT)
            self.assertEqual(verify_aab(path, manifest, manifest_bytes), (len(files), []))

    def test_unsigned_aab_rejects_missing_and_changed_catalog_bytes(self) -> None:
        files = self.make_catalogs()
        manifest, manifest_bytes = self.make_manifest(files)
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "candidate.aab"
            for relative in files:
                with self.subTest(relative=relative, mutation="omit"):
                    self.write_apk(path, files, manifest_bytes, omit=relative,
                                   packaged_root=AAB_PACKAGED_ROOT)
                    count, issues = verify_aab(path, manifest, manifest_bytes)
                    self.assertEqual(count, len(files) - 1)
                    self.assertTrue(any(issue.startswith("unsigned-aab-canonical-content-missing:")
                                        for issue in issues))
                with self.subTest(relative=relative, mutation="tamper"):
                    self.write_apk(path, files, manifest_bytes, tamper=relative,
                                   packaged_root=AAB_PACKAGED_ROOT)
                    _, issues = verify_aab(path, manifest, manifest_bytes)
                    self.assertIn(f"unsigned-aab-content-sha256-mismatch:{AAB_PACKAGED_ROOT}/{relative}",
                                  issues)

    def test_unsigned_aab_rejects_wrong_root_duplicate_and_extra_members(self) -> None:
        files = self.make_catalogs()
        manifest, manifest_bytes = self.make_manifest(files)
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "candidate.aab"
            self.write_apk(path, files, manifest_bytes)
            count, issues = verify_aab(path, manifest, manifest_bytes)
            self.assertEqual(count, 0)
            self.assertTrue(any(issue.startswith("unsigned-aab-canonical-content-missing:")
                                for issue in issues))
            with warnings.catch_warnings():
                warnings.simplefilter("ignore", UserWarning)
                self.write_apk(path, files, manifest_bytes, duplicate=next(iter(files)),
                               packaged_root=AAB_PACKAGED_ROOT)
            _, issues = verify_aab(path, manifest, manifest_bytes)
            self.assertTrue(any(issue.startswith("unsigned-aab-duplicate-members:")
                                for issue in issues))
            self.write_apk(path, files, manifest_bytes, packaged_root=AAB_PACKAGED_ROOT)
            with zipfile.ZipFile(path, "a") as archive:
                archive.writestr(f"{AAB_PACKAGED_ROOT}/data/unexpected.xml", b"<chummer />")
            _, issues = verify_aab(path, manifest, manifest_bytes)
            self.assertTrue(any(issue.startswith("unsigned-aab-canonical-content-unexpected:")
                                for issue in issues))

    def test_unsigned_aab_rejects_changed_manifest_and_unreadable_archive(self) -> None:
        files = self.make_catalogs()
        manifest, manifest_bytes = self.make_manifest(files)
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "candidate.aab"
            self.write_apk(path, files, manifest_bytes + b"\n", packaged_root=AAB_PACKAGED_ROOT)
            self.assertIn("unsigned-aab-content-manifest-bytes-mismatch",
                          verify_aab(path, manifest, manifest_bytes)[1])
            self.write_apk(path, files, b'{"files": [], "files": []}',
                           packaged_root=AAB_PACKAGED_ROOT)
            self.assertTrue(any("unsigned-aab-content-manifest-json" in issue
                                for issue in verify_aab(path, manifest, manifest_bytes)[1]))
            path.write_bytes(b"not a zip archive")
            self.assertEqual(verify_aab(path, manifest, manifest_bytes)[0], 0)
            self.assertTrue(verify_aab(path, manifest, manifest_bytes)[1][0].startswith(
                "unsigned-aab-unreadable:"))


if __name__ == "__main__":
    unittest.main()
