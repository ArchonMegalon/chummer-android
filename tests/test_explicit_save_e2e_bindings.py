"""Offline source bindings and refusal checks; never execute a phone journey."""

from __future__ import annotations

import ast
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch


TESTS = Path(__file__).resolve().parent
REPO = TESTS.parent
sys.path.insert(0, str(TESTS))
try:
    import run_api36_explicit_save_e2e as driver
finally:
    sys.path.pop(0)


class ExplicitSaveE2eBindingTests(unittest.TestCase):
    def test_source_paths_and_proof_keys_match_current_validator(self) -> None:
        tree = ast.parse((REPO / "scripts/materialize_chummer5_editability_inventory.py").read_text())
        validator = next(node for node in tree.body if isinstance(node, ast.FunctionDef)
                         and node.name == "_validated_explicit_save_phone_e2e_receipt")
        source_digests = next(node.value for node in validator.body if isinstance(node, ast.Assign)
                              and any(isinstance(target, ast.Name) and target.id == "source_digests"
                                      for target in node.targets))
        workspace = Path("/offline-source-bindings")
        expected = eval(compile(ast.Expression(source_digests), "<validator-paths>", "eval"),
                        {"__builtins__": {}},
                        {"REPO_ROOT": REPO, "presentation_root": workspace / "chummer-presentation"})
        expected["sharedDriverSha256"] = Path(driver.shared.__file__).resolve()
        self.assertEqual(expected, driver.source_input_paths(REPO, workspace))

        proof_keys = next(node.value for node in tree.body if isinstance(node, ast.Assign)
                          and any(isinstance(target, ast.Name)
                                  and target.id == "EXPLICIT_SAVE_CONTROL_E2E_PROOF_KEYS"
                                  for target in node.targets))
        self.assertEqual(ast.literal_eval(proof_keys), driver.CONTROL_PROOF_KEYS)

    def test_every_bound_input_change_or_loss_is_refused(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            keys = ("apkSha256", "driverSha256", "creationFixtureSha256", "careerFixtureSha256",
                    *driver.source_input_paths(REPO, root))
            paths = {key: root / key for key in keys}
            for path in paths.values():
                path.write_bytes(b"\x00\xff\r\n")
            captured = driver.snapshot_input_hashes(paths)
            for key, path in paths.items():
                with self.subTest(input=key, failure="changed bytes, same length"):
                    path.write_bytes(b"\xff\x00\r\n")
                    with self.assertRaisesRegex(RuntimeError, "inputs changed"):
                        driver.assert_input_hashes_unchanged(paths, captured)
                    path.write_bytes(b"\x00\xff\r\n")
                with self.subTest(input=key, failure="removed"):
                    path.unlink()
                    with self.assertRaisesRegex(RuntimeError, "input graph is incomplete"):
                        driver.assert_input_hashes_unchanged(paths, captured)
                    path.write_bytes(b"\x00\xff\r\n")
            with self.assertRaisesRegex(RuntimeError, "inputs changed"):
                driver.assert_input_hashes_unchanged(paths, {})

    def test_missing_or_nonfile_inputs_stop_before_device_or_receipt_work(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            sources = {key: root / key for key in driver.source_input_paths(REPO, root)}
            apk, creation, career = (root / name for name in ("apk", "creation", "career"))
            output = root / "output"
            prior_output = b"\x00prior output bytes\xff"
            output.write_bytes(prior_output)
            inputs = [*sources.values(), apk, creation, career]
            for path in inputs:
                path.write_bytes(b"offline input")
            argv = ["explicit-save", "--adb", str(root / "unused-adb"), "--apk", str(apk),
                    "--serial", "offline-unused", "--evidence", str(root / "unused-evidence"),
                    "--receipt", str(output), "--workspace-root", str(root),
                    "--creation-runner", str(creation), "--career-runner", str(career)]
            with patch.object(sys, "argv", argv), \
                    patch.object(driver, "source_input_paths", return_value=sources), \
                    patch.object(driver.shared, "Device", side_effect=AssertionError("device work forbidden")) as device, \
                    patch.object(driver.subprocess, "run", side_effect=AssertionError("subprocess forbidden")) as run:
                for path in inputs:
                    path.unlink()
                    for nonfile in (False, True):
                        with self.subTest(input=path.name, directory=nonfile):
                            if nonfile:
                                path.mkdir()
                            with self.assertRaisesRegex(RuntimeError, "input graph is incomplete"):
                                driver.main()
                            self.assertEqual(prior_output, output.read_bytes())
                            self.assertFalse((root / "unused-evidence").exists())
                            if nonfile:
                                path.rmdir()
                    path.write_bytes(b"offline input")
                device.assert_not_called()
                run.assert_not_called()

    def test_snapshot_and_drift_guard_bound_both_profiles_before_receipt(self) -> None:
        tree = ast.parse(Path(driver.__file__).read_text())
        main = next(node for node in tree.body if isinstance(node, ast.FunctionDef) and node.name == "main")
        calls = [node for node in ast.walk(main) if isinstance(node, ast.Call)]
        named = lambda name: [node for node in calls if isinstance(node.func, ast.Name) and node.func.id == name]
        snapshot, = named("snapshot_input_hashes")
        guard, = named("assert_input_hashes_unchanged")
        profiles = named("prove_profile")
        device, = [node for node in calls if isinstance(node.func, ast.Attribute)
                   and isinstance(node.func.value, ast.Name) and node.func.value.id == "shared"
                   and node.func.attr == "Device"]
        self.assertEqual(2, len(profiles))
        self.assertLess(snapshot.lineno, device.lineno)
        self.assertLess(device.lineno, min(node.lineno for node in profiles))
        self.assertLess(max(node.lineno for node in profiles), guard.lineno)
        receipt, = [node.value for node in main.body if isinstance(node, ast.Assign)
                    and any(isinstance(target, ast.Name) and target.id == "receipt" for target in node.targets)]
        self.assertLess(guard.lineno, receipt.lineno)
        self.assertTrue(any(key is None and isinstance(value, ast.Name) and value.id == "input_hashes"
                            for key, value in zip(receipt.keys, receipt.values)))
        self.assertFalse(any(isinstance(node.func, ast.Attribute) and node.func.attr == "sha256"
                             for node in calls))


if __name__ == "__main__":
    unittest.main()
