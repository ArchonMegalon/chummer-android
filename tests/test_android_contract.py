import json
import hashlib
import importlib.util
import os
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path


REPO = Path(__file__).resolve().parents[1]
_WORKSPACE_INPUT = Path(os.environ.get("CHUMMER_COMPLETE_ROOT", REPO.parent))
_RUN_SERVICES_INPUT = Path(
    os.environ.get(
        "CHUMMER_RUN_SERVICES_ROOT",
        _WORKSPACE_INPUT / "chummer.run-services",
    )
)
PROJECT = REPO / "src" / "Chummer.Android"
_REQUIRED_REVIEWED_HUB_SOURCE_PATHS = (
    Path("Chummer.Run.Contracts/AccountErasureContracts.cs"),
    Path("Chummer.Run.Api/Controllers/PublicLandingController.cs"),
    Path("Chummer.Run.Api/Controllers/AndroidLinkedCampaignController.cs"),
)


def _symlink_in_path_chain(path: Path) -> Path | None:
    current = Path(path.anchor)
    for part in path.parts[1:]:
        current /= part
        if current.is_symlink():
            return current
    return None


def _validate_reviewed_hub_sources(
    workspace_input: Path,
    run_services_input: Path,
) -> tuple[Path, Path, tuple[Path, ...]]:
    if not workspace_input.is_absolute() or not run_services_input.is_absolute():
        raise RuntimeError("reviewed Hub workspace roots must be explicit absolute paths")
    workspace_symlink = _symlink_in_path_chain(workspace_input)
    if workspace_symlink is not None:
        raise RuntimeError(f"reviewed workspace path contains symlink: {workspace_symlink}")
    if not workspace_input.is_dir():
        raise RuntimeError(f"reviewed workspace root is missing: {workspace_input}")
    workspace = workspace_input.resolve(strict=True)
    expected_run_services = workspace / "chummer.run-services"
    if run_services_input != expected_run_services:
        raise RuntimeError(
            "reviewed Hub root must be the contained chummer.run-services workspace sibling"
        )
    run_services_symlink = _symlink_in_path_chain(run_services_input)
    if run_services_symlink is not None:
        raise RuntimeError(f"reviewed Hub path contains symlink: {run_services_symlink}")
    if not run_services_input.is_dir():
        raise RuntimeError(f"reviewed Hub root is missing: {run_services_input}")
    run_services = run_services_input.resolve(strict=True)
    if run_services.parent != workspace:
        raise RuntimeError("reviewed Hub root escapes the reviewed workspace")

    required_sources = tuple(
        run_services / relative for relative in _REQUIRED_REVIEWED_HUB_SOURCE_PATHS
    )
    for source in required_sources:
        source_symlink = _symlink_in_path_chain(source)
        if source_symlink is not None:
            raise RuntimeError(f"reviewed Hub source path contains symlink: {source_symlink}")
        if not source.is_file():
            raise RuntimeError(f"reviewed Hub source is missing: {source}")
        resolved_source = source.resolve(strict=True)
        if not resolved_source.is_relative_to(run_services):
            raise RuntimeError(f"reviewed Hub source escapes the reviewed Hub root: {source}")
    return workspace, run_services, required_sources


WORKSPACE, RUN_SERVICES, _REQUIRED_REVIEWED_HUB_SOURCES = (
    _validate_reviewed_hub_sources(_WORKSPACE_INPUT, _RUN_SERVICES_INPUT)
)
_REVIEWED_HUB_MARKER = _REQUIRED_REVIEWED_HUB_SOURCES[0]
DESIGN = Path(
    os.environ.get("CHUMMER_DESIGN_ROOT", WORKSPACE / "chummer-design")
).resolve()
REGISTRY = DESIGN / "products" / "chummer" / "ANDROID_WINDOWS_FEATURE_PARITY.yaml"
EDITABILITY_INVENTORY = REPO / "docs" / "ANDROID_CHUMMER5_EDITABILITY_INVENTORY.generated.json"
WINDOWS_COMMANDS = WORKSPACE / "chummer-presentation" / "Chummer.Presentation" / "Shell" / "DesktopMenuProjectionCatalog.cs"
WINDOWS_STARTUP_SURFACES = (
    WORKSPACE / "chummer-presentation" / "Chummer.Desktop.Runtime" / "DesktopStartupSurfaceCatalog.cs"
)


class AndroidContractTests(unittest.TestCase):
    def setUp(self) -> None:
        self.registry = json.loads(REGISTRY.read_text(encoding="utf-8"))

    @staticmethod
    def _seed_reviewed_hub(workspace: Path) -> Path:
        run_services = workspace / "chummer.run-services"
        for relative in _REQUIRED_REVIEWED_HUB_SOURCE_PATHS:
            source = run_services / relative
            source.parent.mkdir(parents=True, exist_ok=True)
            source.write_text("// reviewed test authority\n", encoding="utf-8")
        return run_services

    def test_reviewed_hub_checkout_contains_exact_regular_file_authorities(self) -> None:
        self.assertEqual(3, len(_REQUIRED_REVIEWED_HUB_SOURCES))
        for source in _REQUIRED_REVIEWED_HUB_SOURCES:
            with self.subTest(source=source.name):
                self.assertTrue(source.is_file())
                self.assertFalse(source.is_symlink())
                self.assertTrue(source.resolve().is_relative_to(RUN_SERVICES))

    def test_reviewed_hub_guard_rejects_missing_exact_controller_source(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            workspace = Path(temporary) / "workspace"
            run_services = self._seed_reviewed_hub(workspace)
            missing = run_services / _REQUIRED_REVIEWED_HUB_SOURCE_PATHS[1]
            missing.unlink()

            with self.assertRaisesRegex(RuntimeError, "reviewed Hub source is missing"):
                _validate_reviewed_hub_sources(workspace, run_services)

    def test_reviewed_hub_guard_rejects_parent_controllers_symlink(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            workspace = root / "workspace"
            run_services = self._seed_reviewed_hub(workspace)
            controllers = run_services / "Chummer.Run.Api" / "Controllers"
            outside_controllers = root / "outside-controllers"
            shutil.copytree(controllers, outside_controllers)
            shutil.rmtree(controllers)
            controllers.symlink_to(outside_controllers, target_is_directory=True)

            with self.assertRaisesRegex(
                RuntimeError,
                "reviewed Hub source path contains symlink",
            ):
                _validate_reviewed_hub_sources(workspace, run_services)

    def test_reviewed_hub_guard_rejects_absolute_root_outside_workspace(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            workspace = root / "workspace"
            self._seed_reviewed_hub(workspace)
            ambient_workspace = root / "ambient"
            ambient_run_services = self._seed_reviewed_hub(ambient_workspace)

            with self.assertRaisesRegex(
                RuntimeError,
                "must be the contained chummer.run-services workspace sibling",
            ):
                _validate_reviewed_hub_sources(workspace, ambient_run_services)

    def test_reviewed_hub_guard_rejects_relative_ambient_root(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            workspace = Path(temporary) / "workspace"
            self._seed_reviewed_hub(workspace)

            with self.assertRaisesRegex(RuntimeError, "explicit absolute paths"):
                _validate_reviewed_hub_sources(
                    workspace,
                    Path("ambient/chummer.run-services"),
                )

    def test_every_windows_menu_command_has_android_behavior(self) -> None:
        source = WINDOWS_COMMANDS.read_text(encoding="utf-8")
        catalog = source[source.index("VisibleMenuCommandsByMenuId"):source.index("public static IReadOnlyList<string> GetVisibleMenuIds")]
        command_ids = set(re.findall(r'"([a-z][a-z0-9_]*)"', catalog))
        command_ids.difference_update({"file", "edit", "special", "tools", "windows", "help"})
        command_ids.add("runtime_inspector")
        self.assertEqual(command_ids, set(self.registry["commands"]))

    def test_startup_parity_contract_is_complete(self) -> None:
        source = WINDOWS_STARTUP_SURFACES.read_text(encoding="utf-8")
        expected = set(re.findall(r'public const string [A-Za-z]+ = "([a-z][a-z0-9_]*)";', source))
        self.assertEqual(expected, set(self.registry["startup_surfaces"]))
        declared_source = WORKSPACE / self.registry["source"]["startup_surfaces"]
        self.assertEqual(WINDOWS_STARTUP_SURFACES, declared_source)
        self.assertTrue(declared_source.is_file())

    def test_manifest_is_privacy_minimal(self) -> None:
        manifest = (PROJECT / "Platforms" / "Android" / "AndroidManifest.xml").read_text(encoding="utf-8")
        self.assertIn("android.permission.INTERNET", manifest)
        self.assertNotIn("MANAGE_EXTERNAL_STORAGE", manifest)
        self.assertNotIn("READ_EXTERNAL_STORAGE", manifest)
        self.assertNotIn("WRITE_EXTERNAL_STORAGE", manifest)
        app = (PROJECT / "Platforms" / "Android" / "MainApplication.cs").read_text(encoding="utf-8")
        self.assertIn("AllowBackup = false", app)
        self.assertIn("UsesCleartextTraffic = false", app)

    def test_content_manifest_json_fails_closed_on_duplicate_and_nonfinite_values(self) -> None:
        verifier_path = REPO / "scripts" / "verify_android_content_bundle.py"
        specification = importlib.util.spec_from_file_location(
            "android_content_bundle_verifier",
            verifier_path,
        )
        self.assertIsNotNone(specification)
        self.assertIsNotNone(specification.loader)
        verifier = importlib.util.module_from_spec(specification)
        specification.loader.exec_module(verifier)

        for payload, marker in (
            (b'{"schema":"first","schema":"second"}', "duplicate-key:schema"),
            (b'{"bundleDigest":NaN}', "nonfinite:NaN"),
        ):
            with self.subTest(marker=marker):
                with self.assertRaisesRegex(ValueError, marker):
                    verifier._strict_json_bytes(payload, "content-manifest-json")

    def test_packaged_content_manifest_json_fails_closed_on_duplicate_and_nonfinite_values(self) -> None:
        verifier_path = REPO / "scripts" / "verify_android_content_bundle.py"
        specification = importlib.util.spec_from_file_location(
            "android_packaged_content_bundle_verifier",
            verifier_path,
        )
        self.assertIsNotNone(specification)
        self.assertIsNotNone(specification.loader)
        verifier = importlib.util.module_from_spec(specification)
        specification.loader.exec_module(verifier)
        checked_manifest = {
            "schema": verifier.SCHEMA,
            "coreRevision": verifier.CORE_REVISION,
            "bundleDigest": "0" * 64,
            "files": [],
        }
        checked_manifest_bytes = json.dumps(checked_manifest).encode("utf-8")

        for payload, marker in (
            (b'{"schema":"first","schema":"second"}', "duplicate-key:schema"),
            (b'{"bundleDigest":Infinity}', "nonfinite:Infinity"),
        ):
            with self.subTest(marker=marker), tempfile.TemporaryDirectory() as directory:
                apk_path = Path(directory) / "candidate.apk"
                with zipfile.ZipFile(apk_path, "w") as archive:
                    archive.writestr(verifier.MANIFEST_ENTRY, payload)
                _, issues = verifier.verify_apk(
                    apk_path,
                    checked_manifest,
                    checked_manifest_bytes,
                )
                self.assertTrue(
                    any(marker in issue for issue in issues),
                    issues,
                )

    def test_play_identity_and_release_target_are_stable(self) -> None:
        project = (PROJECT / "Chummer.Android.csproj").read_text(encoding="utf-8")
        self.assertIn("<ApplicationId>com.myexternalbrain.chummer</ApplicationId>", project)
        self.assertIn("<TargetSdkVersion>36</TargetSdkVersion>", project)
        self.assertIn("<AndroidMinSdkVersion>24</AndroidMinSdkVersion>", project)
        project_xml = ET.fromstring(project)
        version_names = project_xml.findall("PropertyGroup/ApplicationDisplayVersion")
        version_codes = project_xml.findall("PropertyGroup/ApplicationVersion")
        self.assertEqual(1, len(version_names))
        self.assertEqual(1, len(version_codes))
        self.assertRegex(version_names[0].text or "", r"\A[0-9]+(?:\.[0-9]+){2}(?:-[0-9A-Za-z][0-9A-Za-z.-]*)?\Z")
        self.assertRegex(version_codes[0].text or "", r"\A[1-9][0-9]*\Z")
        self.assertIn("<AndroidPackageFormats Condition=\"'$(Configuration)' == 'Release'\">aab</AndroidPackageFormats>", project)
        self.assertIn('<ChummerAndroidRuntimeIdentifier Condition="\'$(ChummerAndroidRuntimeIdentifier)\' == \'\'">android-arm64</ChummerAndroidRuntimeIdentifier>', project)
        self.assertIn('<RuntimeIdentifier Condition="\'$(RuntimeIdentifier)\' == \'\'">$(ChummerAndroidRuntimeIdentifier)</RuntimeIdentifier>', project)
        self.assertEqual(2, project.count('GlobalPropertiesToRemove="RuntimeIdentifier;RuntimeIdentifiers;SelfContained"'))
        self.assertEqual(2, project.count('AdditionalProperties="RuntimeIdentifier=;RuntimeIdentifiers=;SelfContained=false"'))
        self.assertIn("<EmbedAssembliesIntoApk Condition=\"'$(Configuration)' == 'Debug'\">true</EmbedAssembliesIntoApk>", project)

    def test_api36_e2e_workflow_pins_the_coherent_dependency_graph(self) -> None:
        workflow = (REPO / ".github" / "workflows" / "api36-editing-e2e.yml").read_text(
            encoding="utf-8"
        )

        for dependency, commits in (
            ("ArchonMegalon/chummer6-ui", ("2258f103226d51ecb7f4d8f2bb71e4bbda70c5e3",) * 2),
            (
                "ArchonMegalon/chummer6-core",
                (
                    "d007b96b62244eb3a96dfbe6b9c16cbb0bbb12c7",
                    "976619868661166a151cefc986951f169e139044",
                    "d007b96b62244eb3a96dfbe6b9c16cbb0bbb12c7",
                ),
            ),
            ("ArchonMegalon/chummer6-hub", ("c77395de9f733427ef952c851f4a95b063cb5573",)),
            ("ArchonMegalon/chummer6-ui-kit", ("d51ecd99cf72098d4adc8db0192bff7bf9fd8e61",)),
            ("ArchonMegalon/chummer6-hub-registry", ("af9a7e19c3bf331e96411dfb8f9e7820a98cab29",)),
            ("ArchonMegalon/chummer6-media-factory", ("f3c955488210c69abdf96689dd3b3d67afba80d2",)),
        ):
            checkout = f"repository: {dependency}\n"
            self.assertEqual(len(commits), workflow.count(checkout), dependency)
            cursor = 0
            for commit in commits:
                start = workflow.index(checkout, cursor)
                dependency_block = workflow[start:]
                dependency_block = dependency_block[: dependency_block.index("fetch-depth: 1")]
                self.assertIn(f"ref: {commit}", dependency_block, dependency)
                cursor = start + len(checkout)
            for commit in set(commits):
                self.assertEqual(commits.count(commit), workflow.count(f"ref: {commit}"), dependency)

        self.assertIn("path: fleet/repos/chummer-media-factory", workflow)
        self.assertEqual(2, workflow.count("path: chummer-core-engine"))
        self.assertEqual(1, workflow.count("path: chummer-core-content"))
        self.assertEqual(2, workflow.count("--core-root chummer-core-content"))
        self.assertNotIn("--core-root chummer-core-engine", workflow)

    def test_android_uses_play_updates_and_declares_exact_auto_verify_link(self) -> None:
        project = (PROJECT / "Chummer.Android.csproj").read_text(encoding="utf-8")
        system_service = (PROJECT / "Platforms" / "Android" / "AndroidSystemService.cs").read_text(encoding="utf-8")
        activity = (PROJECT / "Platforms" / "Android" / "MainActivity.cs").read_text(encoding="utf-8")
        inspector = (REPO / "scripts" / "inspect_aab.py").read_text(encoding="utf-8")
        policy = (PROJECT / "Platforms" / "Android" / "AndroidInAppUpdatePolicy.cs").read_text(encoding="utf-8")
        review_policy = (PROJECT / "Native" / "PlayReviewPolicy.cs").read_text(encoding="utf-8")
        more = (PROJECT / "Native" / "MorePage.cs").read_text(encoding="utf-8")
        privacy = (PROJECT / "Native" / "AccountPrivacyPage.cs").read_text(encoding="utf-8")
        self.assertIn('Xamarin.Google.Android.Play.App.Update" Version="2.1.0.19"', project)
        self.assertIn("AppUpdateManagerFactory.Create(this)", activity)
        self.assertIn("ResolveInstallerPackageName", activity)
        self.assertIn("PlayReviewPolicy.GooglePlayInstallerPackage", activity)
        self.assertIn(
            'public const string GooglePlayInstallerPackage = "com.android.vending"',
            review_policy,
        )
        self.assertIn("StartUpdateFlowForResult", activity)
        self.assertIn("AppUpdateType.Flexible", activity)
        self.assertIn("RegisterListener", activity)
        self.assertIn("CompleteUpdate", activity)
        self.assertIn("CheckForPlayUpdateAsync(userInitiated: false)", activity)
        self.assertIn("UpdateAvailability.UpdateAvailable", policy)
        self.assertIn("InstallStatus.Downloaded", policy)
        self.assertIn("CheckForUpdatesAsync", system_service)
        self.assertIn("Coordinator.CheckForUpdatesAsync()", more)
        self.assertNotIn("market://details", system_service)
        self.assertNotIn("play.google.com/store/apps/details", system_service)
        self.assertNotIn("OpenStoreListingAsync", system_service)
        self.assertIn("IsGooglePlayManaged", activity)
        self.assertIn("PlayManagedRequired", system_service)
        check_method = system_service[system_service.index("public async Task<AndroidUpdateCheckResult> CheckForUpdatesAsync()"):
                                      system_service.index("public Task ShareTextAsync")]
        self.assertNotIn("Launcher.Default", check_method)
        self.assertIn('"Updates come through Google Play"', more)
        self.assertIn('button.Text = PhoneStrings.Get("Checking", "Checking")', more)
        self.assertNotIn("await RunAsync(async () =>", more[more.index("private async Task CheckUpdatesAsync"):])
        self.assertNotIn("DesktopUpdateRuntime", "".join(p.read_text(encoding="utf-8") for p in PROJECT.rglob("*.cs")))
        self.assertIn('DataHost = "chummer.run"', activity)
        self.assertIn('DataPath = "/app/install-link"', activity)
        self.assertNotIn('DataPathPrefix = "/app"', activity)
        self.assertIn("AutoVerify = true", activity)
        self.assertIn('attr(item, "path")', inspector)
        self.assertNotIn('attr(item, "pathPrefix")', inspector)
        self.assertIn(
            "autoVerify-declared https://chummer.run/app/install-link intent filter is missing",
            inspector,
        )
        self.assertNotIn("verified https://chummer.run", inspector)

    def test_android_account_link_uses_device_proof_and_encrypted_storage(self) -> None:
        service = (PROJECT / "Platform" / "AndroidAccountLinkService.cs").read_text(encoding="utf-8")
        transport = (PROJECT / "Platform" / "AndroidAccountLinkHttpTransport.cs").read_text(encoding="utf-8")
        authority = (PROJECT / "Platform" / "AndroidAccountLinkKeyAuthority.cs").read_text(encoding="utf-8")
        keystore = (
            PROJECT / "Platforms" / "Android" / "AndroidKeystoreDeviceKeyStore.cs"
        ).read_text(encoding="utf-8")
        metadata_store = (
            PROJECT / "Platform" / "MauiSecureAndroidAccountLinkKeyMetadataStore.cs"
        ).read_text(encoding="utf-8")
        program = (PROJECT / "MauiProgram.cs").read_text(encoding="utf-8")
        solution = (REPO / "Chummer.Android.slnx").read_text(encoding="utf-8")
        build_debug = (REPO / "scripts" / "build-debug.sh").read_text(encoding="utf-8")
        activity = (PROJECT / "Platforms" / "Android" / "MainActivity.cs").read_text(encoding="utf-8")
        more = (PROJECT / "Native" / "MorePage.cs").read_text(encoding="utf-8")
        privacy = (PROJECT / "Native" / "AccountPrivacyPage.cs").read_text(encoding="utf-8")
        home = (PROJECT / "Native" / "HomePage.cs").read_text(encoding="utf-8")
        self.assertIn("SecureStorage.Default", metadata_store)
        self.assertIn("IAndroidAccountLinkKeyMetadataStore _metadataStore", service)
        self.assertNotIn("ExportPkcs8PrivateKey", service + authority + keystore)
        self.assertNotIn("ImportPkcs8PrivateKey", service + authority + keystore)
        self.assertIn('Provider = "AndroidKeyStore"', keystore)
        self.assertIn('Signature.GetInstance("SHA256withRSA")', keystore)
        self.assertIn("KeyStorePurpose.Sign", keystore)
        self.assertIn("KeyProperties.SignaturePaddingRsaPkcs1", keystore)
        self.assertIn("RequireNonExportable(generatedPrivateKey)", keystore)
        self.assertIn("encoded = privateKey.GetEncoded()", keystore)
        self.assertIn("ExportSubjectPublicKeyInfo", keystore)
        self.assertIn("LegacyPrivateKeyStorageKey", authority)
        self.assertIn("RemoveLegacyPrivateKeyAsync", authority)
        self.assertNotIn("GetAsync(LegacyPrivateKeyStorageKey", authority)
        self.assertIn("AliasForInstallation", authority)
        self.assertIn("CleanupTombstoneStorageKey", authority)
        self.assertIn("IsExpectedAlias(alias)", keystore)
        self.assertIn("GrantId", authority)
        self.assertIn("RequireLinkedIdentityAsync", service)
        self.assertIn("RequirePendingIdentityAsync", service)
        self.assertIn("PendingInstallationIdKey", service)
        self.assertIn("savedInstallationId, identity.InstallationId", service)
        self.assertIn("VerifyProtocolSignature", authority)
        self.assertIn("chummer.install-link.remote-callback.v2", transport)
        self.assertIn("CaptureResponseAuthorization(response)", transport)
        self.assertIn("ResponseAuthorizations.Remove(response)", transport)
        self.assertIn("/api/v2/install-linking/callbacks/poll", transport)
        self.assertIn('InstallLinkTransport = "proof_poll_v2"', service)
        self.assertIn("string installLinkTransport", transport)
        self.assertIn("/api/v2/install-linking/grants/status", service)
        self.assertIn("/api/v2/install-linking/grants/revoke", service)
        self.assertNotIn("/api/v1/install-linking/", service + transport)
        self.assertIn("response.StatusCode == HttpStatusCode.Conflict", service)
        self.assertIn("TryClearGrantIfCurrentAsync(grant)", service)
        self.assertIn("CreateAndPersistRefreshOperationAsync", service)
        self.assertIn("FixedTimeEqualsSecret(accessToken, expectedGrant.AccessToken)", service)
        self.assertIn("QuarantineInvalidStagedGrantCommitAsync", service)
        self.assertIn("staged.Grant is not null", service)
        self.assertIn("ClearAllCredentialsCoreAsync", service)
        self.assertIn("ClearAllCredentialsAsync", service)
        self.assertIn("expiresAtUtc is null || expiresAtUtc <= DateTimeOffset.UtcNow", service)
        self.assertIn("IsPendingLinkCurrent(pendingStarted)", service)
        self.assertIn("bool hadStoredGrant", service)
        self.assertIn("bool resumeCurrentAttempt", service)
        self.assertIn("string state = resumeCurrentAttempt ? savedState! : NewBase64UrlToken(24);", service)
        self.assertIn("HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized", service)
        self.assertIn("startedAtUtc <= now.AddMinutes(2)", service)
        self.assertIn("HttpStatusCode.NotFound or HttpStatusCode.Gone", service)
        begin_link = service[
            service.index("public async Task BeginLinkAsync"):
            service.index("public async Task ResumePendingLinkAsync")
        ]
        self.assertLess(
            begin_link.index("ReadOrCreatePendingPollOperationAsync"),
            begin_link.index("_systemService.OpenUriAsync"),
        )
        browser_failure = begin_link[begin_link.index('if (!await _systemService.OpenUriAsync'):]
        self.assertNotIn("ClearPendingAsync", browser_failure)
        self.assertIn('AccountText("AccountBrowserUnavailable", "Browser unavailable")', browser_failure)
        self.assertIn('string expectedPath = $"/groups/join/{Uri.EscapeDataString(code)}";', service)
        self.assertIn("!string.Equals(uri.AbsolutePath, expectedPath, StringComparison.Ordinal)", service)
        self.assertIn("!string.IsNullOrEmpty(uri.Query)", service)
        self.assertIn("!string.IsNullOrEmpty(uri.Fragment)", service)
        self.assertNotIn("Preferences.Default", service)
        self.assertIn("IAndroidDeviceKeyStore", program)
        self.assertIn("AndroidKeystoreDeviceKeyStore", program)
        self.assertIn("Chummer.Android.AccountLinkKey.Tests", solution)
        self.assertIn("Chummer.Android.AccountLinkKey.AndroidCompileCheck", solution)
        self.assertIn("Chummer.Android.AccountLinkHttp.Tests", solution)
        self.assertIn('account_link_http_tests_path=', build_debug)
        self.assertIn('account_link_key_tests_path=', build_debug)
        self.assertIn('account_link_key_android_compile_path=', build_debug)
        save_grant = service[
            service.index("private async Task SaveGrantAsync"):
            service.index("private async Task<DateTimeOffset?> ReadGrantExpiryAsync")
        ]
        self.assertLess(
            save_grant.index("StagedGrantCommitKey"),
            save_grant.index("FinalizeStagedGrantCommitAsync(staged)"),
        )
        finalize_grant = save_grant[
            save_grant.index("private async Task FinalizeStagedGrantCommitAsync"):
            save_grant.index("private async Task TryCleanupStagedGrantCommitAsync")
        ]
        self.assertLess(
            finalize_grant.index("AccessTokenKey"),
            finalize_grant.index("GrantExpiryKey"),
        )
        self.assertLess(
            finalize_grant.index("GrantExpiryKey"),
            finalize_grant.index("_keyAuthority.BindGrantAsync"),
        )
        self.assertIn("CancellationToken.None", finalize_grant)
        self.assertNotIn("ClearGrantAsync", save_grant)
        cleanup_grant = save_grant[
            save_grant.index("private async Task TryCleanupStagedGrantCommitAsync"):
            save_grant.index("private static StagedGrantCommit? TryDeserializeStagedGrantCommit")
        ]
        self.assertLess(
            cleanup_grant.index("ClearPendingAsync"),
            cleanup_grant.index("StagedGrantCommitKey"),
        )
        self.assertIn("new AndroidAccountLinkService(", program)
        self.assertIn("AndroidAccountLinkHttpTransport", program)
        self.assertIn("IAndroidAccountLinkKeyMetadataStore", program)
        create_key = keystore[
            keystore.index("public Task<AndroidDevicePublicKey> CreateAsync"):
            keystore.index("public Task<AndroidDevicePublicKey> GetPublicKeyAsync")
        ]
        after_generation = create_key[create_key.index("GenerateKeyPair"):]
        self.assertNotIn("ThrowIfCancellationRequested", after_generation)
        probe_key = keystore[
            keystore.index("public Task<AndroidDevicePublicKey> GetPublicKeyAsync"):
            keystore.index("public Task<byte[]> SignAsync")
        ]
        self.assertIn("RequireNonExportable(privateKey)", probe_key)
        self.assertIn("signer.InitSign(privateKey)", probe_key)
        self.assertIn("OnNewIntent", activity)
        self.assertIn('"/app/install-link"', activity)
        self.assertIn("ResumePendingLinkAsync(uri)", activity)
        self.assertIn("Coordinator.BeginAccountLinkAsync()", home)
        self.assertIn('"Unlink this device?"', privacy)
        self.assertIn('"Account & privacy"', more + privacy)

    def test_keystore_reopens_java_private_keys_not_managed_wrapper_types(self) -> None:
        keystore = (
            PROJECT / "Platforms" / "Android" / "AndroidKeystoreDeviceKeyStore.cs"
        ).read_text(encoding="utf-8")
        # Native regression: GetKey returned a valid Java private key through
        # an IKey wrapper, so a C# `is IPrivateKey` rejected the resumed link.
        # Keep both lookup and signing on Android's runtime-checked cast. The
        # emulator smoke supplies behavioral coverage; this guards the source
        # boundary without pretending the managed fake store exercises JNI.
        self.assertIn("using Android.Runtime;", keystore)
        self.assertNotIn("key is not IPrivateKey", keystore)
        probe = keystore[
            keystore.index("public Task<AndroidDevicePublicKey> GetPublicKeyAsync"):
            keystore.index("public Task<byte[]> SignAsync")
        ]
        signing = keystore[
            keystore.index("public Task<byte[]> SignAsync"):
            keystore.index("public Task DeleteAsync")
        ]
        for operation in (probe, signing):
            self.assertIn("using IPrivateKey? privateKey = key.JavaCast<IPrivateKey>();", operation)
            self.assertIn("if (privateKey is null)", operation)
            self.assertIn("catch (InvalidCastException", operation)
            self.assertIn("AndroidDeviceKeyAvailability.Invalidated", operation)
            self.assertIn("RequireNonExportable(privateKey)", operation)
            self.assertIn("signer.InitSign(privateKey)", operation)

    def test_account_unlink_failure_retains_retryable_grant_authority(self) -> None:
        service = (PROJECT / "Platform" / "AndroidAccountLinkService.cs").read_text(encoding="utf-8")
        unlink = service[
            service.index("public async Task UnlinkAsync"):
            service.index("public async Task OpenAccountAsync")
        ]
        response_failure = unlink[
            unlink.index("if (!response.IsSuccessStatusCode"):
            unlink.index("ClearAllCredentialsAsync")
        ]
        transport_failure = unlink[
            unlink.index("catch (HttpRequestException)"):
            unlink.index("finally")
        ]

        self.assertIn(
            "DateTimeOffset? grantExpiresAtUtc = _snapshot.GrantExpiresAtUtc;",
            unlink,
        )
        self.assertIn(
            "grantExpiresAtUtc ??= await ReadGrantExpiryAsync(cancellationToken);",
            unlink,
        )
        self.assertEqual(
            2,
            unlink.count("AndroidAccountLinkStatus.Linked"),
            "HTTP response and transport failures must both remain linked",
        )
        self.assertEqual(
            4,
            unlink.count("grantExpiresAtUtc"),
            "both failure snapshots must preserve the grant expiry",
        )
        self.assertIn("SetSnapshot(LocalCleanupPendingSnapshot());", unlink)
        self.assertIn("return;", response_failure)
        self.assertNotIn("ClearAllCredentialsAsync", response_failure + transport_failure)

    def test_account_unlink_success_alone_clears_linked_collections(self) -> None:
        service = (PROJECT / "Platform" / "AndroidAccountLinkService.cs").read_text(encoding="utf-8")
        unlink = service[
            service.index("public async Task UnlinkAsync"):
            service.index("public async Task OpenAccountAsync")
        ]
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        coordinator_unlink = coordinator[
            coordinator.index("public async Task UnlinkAccountAsync"):
            coordinator.index("public Task OpenAccountAsync")
        ]

        credentials_clear = unlink.index("ClearAllCredentialsAsync")
        confirmed_unlinked = unlink.index("AndroidAccountLinkStatus.Unlinked")
        self.assertLess(credentials_clear, confirmed_unlinked)
        self.assertIn(
            "if (_account.Snapshot.Status == AndroidAccountLinkStatus.Unlinked)",
            coordinator_unlink,
        )
        clear_guard = coordinator_unlink.index("AndroidAccountLinkStatus.Unlinked")
        for collection in ("_onlineCharacters = [];", "_groups = [];", "_chronicles = [];"):
            self.assertGreater(coordinator_unlink.index(collection), clear_guard)

    def test_account_link_localization_has_exact_de_en_es_key_parity(self) -> None:
        localization = PROJECT / "Resources" / "Localization"

        def load(name: str) -> dict[str, str]:
            entries = ET.parse(localization / name).getroot().findall("data")
            values = {
                entry.attrib["name"]: entry.findtext("value") or ""
                for entry in entries
            }
            self.assertEqual(len(entries), len(values), f"duplicate localization key in {name}")
            return values

        english = load("PhoneStrings.resx")
        german = load("PhoneStrings.de.resx")
        spanish = load("PhoneStrings.es.resx")

        self.assertEqual(set(english), set(german))
        self.assertEqual(set(english), set(spanish))
        for key in english:
            self.assertTrue(english[key].strip(), f"empty English value for {key}")
            self.assertTrue(german[key].strip(), f"empty German value for {key}")
            self.assertTrue(spanish[key].strip(), f"empty Spanish value for {key}")

        self.assertEqual("Weiterhin verknüpft", german["AccountStillLinked"])
        self.assertEqual("Sigue vinculada", spanish["AccountStillLinked"])
        self.assertEqual("Abbrechen", german["Cancel"])
        self.assertEqual("Cancelar", spanish["Cancel"])

    def test_account_link_localization_fallbacks_match_english_resources(self) -> None:
        localization = PROJECT / "Resources" / "Localization"
        english_entries = ET.parse(localization / "PhoneStrings.resx").getroot().findall("data")
        english = {
            entry.attrib["name"]: entry.findtext("value") or ""
            for entry in english_entries
        }
        page_source = (PROJECT / "Native" / "AccountPrivacyPage.cs").read_text(encoding="utf-8")
        page = page_source[:page_source.index("public sealed class AccountDeletionInfoPage")]
        service = (PROJECT / "Platform" / "AndroidAccountLinkService.cs").read_text(encoding="utf-8")
        phone_strings = (PROJECT / "Native" / "PhoneStrings.cs").read_text(encoding="utf-8")
        call_pattern = re.compile(
            r'(?:PhoneStrings\.Get|AccountText)\(\s*"([^"]+)",\s*"([^"]+)"\s*\)',
            re.DOTALL,
        )
        calls = call_pattern.findall(page + service)
        called_keys = {key for key, _ in calls}
        expected_page_keys = {
            "Account",
            "AccountDeletionReceiptDetail",
            "AccountHowDeletionWorks",
            "AccountLinkBeforeDeletion",
            "AccountLinkDeviceDetail",
            "AccountPrivacy",
            "AccountStartVerifiedDeletion",
            "AccountStatus",
            "AccountUnlink",
            "AccountUnlinkDevice",
            "AccountUnlinkDeviceQuestion",
            "AccountUnlinkImpact",
            "Cancel",
            "DeleteAccount",
            "LinkAccount",
        }
        expected_service_keys = {
            "AccountApprovalExpired",
            "AccountApprovalReceivedRetry",
            "AccountApproveBrowser",
            "AccountAvailableOffline",
            "AccountBrowserUnavailable",
            "AccountCheckCanceled",
            "AccountCheckConnection",
            "AccountChooseLinkTryAgain",
            "AccountConnectInternet",
            "AccountCouldNotLink",
            "AccountDeleted",
            "AccountFinishLinking",
            "AccountFreshLinkRequired",
            "AccountIncompleteReply",
            "AccountLinkAgainRestore",
            "AccountLinkExpired",
            "AccountLinkUnavailable",
            "AccountLinked",
            "AccountLoadAgain",
            "AccountLocalCleanupPending",
            "AccountNotLinked",
            "AccountOpenLinkingAgain",
            "AccountReturnRejected",
            "AccountRevokeOffline",
            "AccountRevokeUnavailable",
            "AccountRefreshPending",
            "AccountRefreshRetry",
            "AccountSecureStorageUnavailable",
            "AccountStartFreshLink",
            "AccountStartLinkingAgain",
            "AccountStartLinkingAgainShort",
            "AccountStillLinked",
            "AccountTryAgainMoment",
            "Checking",
        }

        self.assertEqual(expected_page_keys | expected_service_keys, called_keys)
        for key, fallback in calls:
            self.assertEqual(english[key], fallback, f"English fallback drift for {key}")
        for snapshot in re.findall(r"SetSnapshot\(new\((.*?)\)\);", service, re.DOTALL):
            without_localized_text = call_pattern.sub("", snapshot)
            self.assertNotRegex(
                without_localized_text,
                r'"[^"]+"',
                "account snapshots must not expose an unlocalized string",
            )
        self.assertNotRegex(page, r'Title\s*=\s*"')
        self.assertNotRegex(
            page,
            r'NativeTheme\.(?:Eyebrow|Title|Metric|Body|PrimaryButton|SecondaryButton|NavigationRow)\(\s*"',
        )
        self.assertIn("?? englishFallback", phone_strings)
        self.assertIn("catch (MissingManifestResourceException)", phone_strings)

    def test_account_deletion_is_native_confirmed_and_server_first(self) -> None:
        service = (PROJECT / "Platform" / "AndroidAccountLinkService.cs").read_text(encoding="utf-8")
        contract = (PROJECT / "Platform" / "IAndroidAccountLinkService.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        more = (PROJECT / "Native" / "MorePage.cs").read_text(encoding="utf-8")
        privacy = (PROJECT / "Native" / "AccountPrivacyPage.cs").read_text(encoding="utf-8")
        hub_contract = (
            RUN_SERVICES / "Chummer.Run.Contracts" / "AccountErasureContracts.cs"
        ).read_text(encoding="utf-8")
        required_phrase = "ERASE MY CHUMMER ACCOUNT"

        self.assertIn(required_phrase, contract)
        self.assertIn(required_phrase, hub_contract)
        self.assertIn('"/api/v2/android/linked/account/erase"', service)
        server_call = coordinator.index("await _account.EraseAccountAsync")
        local_delete = coordinator.index("await bound.DeleteStoredWorkspaceAsync")
        credentials_clear = service.index("ClearAllCredentialsAsync", service.index("EraseAccountAsync"))
        response_validation = service.index("if (!IsCompleteAccountErasureReceipt(receipt))", service.index("EraseAccountAsync"))
        self.assertLess(server_call, local_delete)
        self.assertIn("IsOriginalAccountCurrent,", coordinator)
        self.assertIn("deleted.Deletion.Success && deleted.Deletion.Value?.Id == id", coordinator)
        self.assertIn("deleted.Deletion.Value.ContentRevision == revision && deleted.LocalProjectionRetired", coordinator)
        self.assertIn("cleanup.RetireOwnerRecovery(recoveryOwner)", coordinator)
        self.assertIn("postCommitBudget.Token", coordinator[local_delete:])
        self.assertIn("localCoverageComplete", coordinator)
        self.assertIn("removeLocalRunners && localOwnerMatched", coordinator)
        self.assertIn("originalOwner.Owner != OwnerScope.LocalSingleUser", coordinator)
        self.assertIn("receipt.LocalWorkspaceOwnerKey", coordinator)
        self.assertIn("ReadErasureOwnerAsync(grant, cancellationToken)", service)
        self.assertIn("Local runners were kept", coordinator)
        deletion_page = privacy[privacy.index("public sealed class AccountDeletionPage"):]
        self.assertLess(deletion_page.index("CaptureAccountErasureRequest"), deletion_page.index("await DisplayAlertAsync"))
        self.assertIn("Coordinator.EraseAccountAsync(originalRequest, removeOriginalLocalRunners)", deletion_page)
        self.assertLess(response_validation, credentials_clear)
        self.assertIn("AccountDeletionPage", privacy)
        self.assertIn("AccountDeletionInfoPage", privacy)
        self.assertIn("if (!Coordinator.Account.IsLinked)", privacy)
        self.assertNotIn("Coordinator.OpenAccountDeletionInfoAsync", privacy)
        self.assertIn("still under review", privacy)
        self.assertNotIn("Active data is removed within 24 hours", privacy)
        self.assertNotIn("Chummer-controlled backups age out within 30 days", privacy)
        self.assertNotIn("Permanently remove your Chummer account", privacy)
        self.assertIn("RequiredErasureComponents", service)
        self.assertIn("IsCompleteAccountErasureReceipt", service)
        self.assertIn("completed.SetEquals(RequiredErasureComponents)", service)
        self.assertIn("Copy receipt", privacy)
        self.assertIn("Clipboard.Default.SetTextAsync(result.Receipt.ReceiptSha256)", privacy)
        self.assertIn("Remove this account's runners saved on this device", privacy)
        self.assertIn("Other accounts' runners were kept", privacy)
        self.assertNotIn("Active account data and this device are cleared", privacy)
        self.assertIn("cleanupRoster.InspectLocalWorkspacesAsync(cleanupOwner, postCommitBudget.Token)", coordinator)
        self.assertIn("This cannot be undone.", privacy)
        self.assertIn("ChummerWebRoutes.AccountDeletion", coordinator)
        self.assertIn("Preferences.Default.Remove(SelectedGroupPreferenceKey)", coordinator)
        data_safety = (REPO / "play" / "data-safety.md").read_text(encoding="utf-8")
        release = (REPO / "docs" / "PLAY_RELEASE.md").read_text(encoding="utf-8")
        self.assertIn("More → Account & privacy → Delete account", data_safety + release)
        self.assertIn("https://chummer.run/account/delete", data_safety + release)
        self.assertIn("Personal info → User IDs", data_safety)
        self.assertIn("App activity → Other user-generated content", data_safety)
        self.assertIn("Device or other IDs", data_safety)
        self.assertIn("opaque installation grant", data_safety)
        self.assertIn("does not upload a runner file", data_safety)
        self.assertIn("no assistant-prompt", data_safety)
        self.assertNotIn("Assistant prompt/context and generated response", data_safety)
        self.assertNotIn("Support report and user-selected diagnostics", data_safety)
        # Preserve the deletion-policy correction as historical evidence, not
        # a requirement to keep Preview 7 labelled as the current release.
        self.assertNotIn("## Current preview.7 release evidence", release)
        historical_release = release.split(
            "## Historical preview.7 release evidence", maxsplit=1
        )[1].split("\n## ", maxsplit=1)[0]
        normalized_history = re.sub(r"\s+", " ", historical_release)
        self.assertIn("version code 7 (`0.1.0-preview.7`)", normalized_history)
        self.assertIn("superseded preview.6", normalized_history)

        more_account = more[more.index("private void AddAccount()"):more.index("private void AddApp()")]
        linked_branch = more_account.index("if (snapshot.IsLinked)")
        privacy_row = more_account.index('"Account & privacy"')
        self.assertGreater(privacy_row, linked_branch)

    def test_android_navigation_is_compact_and_app_owned(self) -> None:
        shell = (PROJECT / "MainShell.cs").read_text(encoding="utf-8")
        routes = (PROJECT / "PhoneShellRoutes.cs").read_text(encoding="utf-8")
        phone_pages = (PROJECT / "Native" / "PhoneShellPages.cs").read_text(encoding="utf-8")
        build = (PROJECT / "Native" / "BuildPage.cs").read_text(encoding="utf-8")
        runners = (PROJECT / "Native" / "HomePage.cs").read_text(encoding="utf-8")
        more = (PROJECT / "Native" / "MorePage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(
            encoding="utf-8"
        )
        project = (PROJECT / "Chummer.Android.csproj").read_text(encoding="utf-8")
        page = (PROJECT / "Native" / "NativePageBase.cs").read_text(encoding="utf-8")
        phone_shell = shell[shell.index("private void BuildPhoneShell"):shell.index("private void BuildTabletShell")]
        tablet_shell = shell[shell.index("private void BuildTabletShell"):]
        self.assertEqual(4, phone_shell.count("tabs.Items.Add(CreatePhoneTab<"))
        for page_type, key, label, route in (
            ("ShadowArchivePage", "ShellStories", "Stories", "Archive"),
            ("RunnersPage", "ShellRunners", "Runners", "Runners"),
            ("BuildPage", "ShellRunner", "Runner", "Runner"),
            ("PhoneMorePage", "ShellMore", "More", "More"),
        ):
            marker = f"CreatePhoneTab<{page_type}>("
            start = phone_shell.index(marker)
            block = phone_shell[start:phone_shell.index("));", start)]
            self.assertIn(f'PhoneStrings.Get("{key}", "{label}")', block)
            self.assertIn(f"PhoneShellRoutes.{route}", block)
        for route in ("archive", "runners", "runner", "play", "table", "more"):
            self.assertIn(f'"{route}"', routes)
            self.assertIn('$"phone-destination-{route}"', shell)
        self.assertIn('AutomationId = "phone-runner-page"', build)
        self.assertIn("private readonly ScrollView _bodyScroll", build)
        self.assertIn("_resetScrollOnNextRefresh = true", build)
        self.assertIn("ResetScrollForCurrentAppearance();", build)
        self.assertIn("await _bodyScroll.ScrollToAsync(0, 0, animated: false)", build)
        self.assertIn("_body.Add(persistedReceipt is null", build)
        self.assertIn('Title = "Create"', build)
        self.assertIn('new("phone-runner-create", "Creation runner")', build)
        self.assertIn('Title = "Sheet"', build)
        self.assertIn('new("phone-runner-sheet", "Career runner")', build)
        self.assertEqual(1, build.count("AddRouteMarker(routeMarker.AutomationId, routeMarker.Label)"))
        self.assertNotIn('AutomationId = "phone-runner-empty"', build)
        self.assertNotIn('AutomationId = "phone-runner-create"', build)
        self.assertNotIn('AutomationId = "phone-runner-sheet"', build)
        self.assertIn('AutomationId = "phone-play-unavailable"', phone_pages)
        self.assertIn('AutomationId = "phone-table-unavailable-authorities"', phone_pages)
        self.assertIn("showUnrestrictedActions: false", phone_pages)
        self.assertIn("runnerRouteAfterOpen: PhoneShellRoutes.RunnerAbsolute", phone_pages)
        self.assertIn("if (_showUnrestrictedActions)", more)
        self.assertIn('allActions.AutomationId = "more-all-actions"', more)
        self.assertIn('open.AutomationId = "more-open-file"', more)
        more_open = more[
            more.index('open.AutomationId = "more-open-file"'):
            more.index('Button save = NativeTheme.SecondaryButton(PhoneStrings.Get("Save", "Save"))')
        ]
        self.assertIn(
            "NativeWorkspaceActivationReceipt? activation = await Coordinator.OpenLocalAsync()",
            more_open,
        )
        self.assertIn("activation?.Matches(", more_open)
        self.assertIn("NativeWorkspaceActivationKind.LocalFile", more_open)
        self.assertNotIn("Coordinator.State.Profile is not null", more_open)
        self.assertNotIn("Coordinator.State.WorkspaceId is not null", more_open)
        self.assertIn("await Shell.Current.GoToAsync(_runnerRouteAfterOpen)", more_open)
        home_open = runners[
            runners.index('open.AutomationId = "home-open-file"'):
            runners.index('create.AutomationId = "home-new-runner"')
        ]
        self.assertIn(
            "NativeWorkspaceActivationReceipt? activation = await Coordinator.OpenLocalAsync()",
            home_open,
        )
        self.assertIn("NativeWorkspaceActivationKind.LocalFile", home_open)
        self.assertNotIn("Coordinator.State.Profile is not null", home_open)
        switch_handler = runners[
            runners.index("await Coordinator.SwitchWorkspaceAsync(workspace)") - 120:
            runners.index("AddOnlineSection();")
        ]
        self.assertIn("NativeWorkspaceActivationKind.WorkspaceSwitch", switch_handler)
        self.assertIn("activation.WorkspaceId.Value", switch_handler)
        self.assertIn("workspace.Id.Value", switch_handler)
        self.assertIn("NativeWorkspaceActivationReceipt", coordinator)
        self.assertIn("return null;", coordinator)
        self.assertNotIn("ActivatedNewWorkspace", coordinator)
        local_import = coordinator[
            coordinator.index("public async Task<NativeWorkspaceActivationReceipt?> OpenLocalAsync("):
            coordinator.index("private static bool WorkspaceIsActive(")
        ]
        self.assertEqual(1, local_import.count("await _presenter.ImportAsync("))
        self.assertEqual(1, local_import.count("if (State.WorkspaceId is { } importedWorkspaceId)"))
        self.assertIn("ComputeExactImportPayloadSha256(document.Content)", local_import)
        self.assertIn("await TryRefreshWorkspaceAuthorityAsync(", local_import)
        self.assertIn("expectedPayloadSha256,", local_import)
        self.assertIn("verifiedAuthority?.Matches(State) == true", local_import)
        self.assertIn("WorkspaceIsActive(State, stableWorkspaceId)", local_import)
        self.assertLess(
            local_import.index("await _presenter.ImportAsync("),
            local_import.index("await TryRefreshWorkspaceAuthorityAsync("),
        )
        self.assertLess(
            local_import.index("verifiedAuthority?.Matches(State) == true"),
            local_import.index("NativeWorkspaceActivationKind.LocalFile"),
        )
        legacy_online = coordinator[
            coordinator.index("public Task<NativeWorkspaceActivationReceipt?> OpenOnlineAsync("):
            coordinator.index("public async Task CreateRunnerAsync(")
        ]
        self.assertIn("Task.FromResult<NativeWorkspaceActivationReceipt?>(null)", legacy_online)
        self.assertNotIn("ImportAsync(", legacy_online)
        online_review = runners[runners.index("using NativeWorkspaceContinuationReview? review ="):]
        self.assertIn("await Coordinator.ReviewOnlineAsync(character)", online_review)
        self.assertIn("if (!review.CanConfirm)", online_review)
        self.assertIn("bool confirmed = await DisplayAlertAsync(", online_review)
        self.assertIn("await Coordinator.ConfirmOnlineAsync(review, confirmed)", online_review)
        self.assertIn("Coordinator.IsWorkspaceActivationCurrent(activation, NativeWorkspaceActivationKind.OnlineCharacter)", online_review)
        self.assertLess(
            online_review.index("bool confirmed = await DisplayAlertAsync("),
            online_review.index("await Coordinator.ConfirmOnlineAsync(review, confirmed)"),
        )
        self.assertLess(
            online_review.index("Coordinator.IsWorkspaceActivationCurrent("),
            online_review.index("await Shell.Current.GoToAsync(_runnerRoute)"),
        )
        self.assertIn("NativeWorkspaceActivationKind.LocalFile", coordinator)
        self.assertIn("ResolveInitialPhoneRouteAsync", phone_shell)
        initial_phone_route = shell[
            shell.index("private async Task ResolveInitialPhoneRouteAsync"):
            shell.index("private void BuildTabletShell")
        ]
        self.assertIn("coordinator.State.Profile is not null", initial_phone_route)
        self.assertIn("coordinator.State.WorkspaceId is not null", initial_phone_route)
        self.assertLess(
            initial_phone_route.index("coordinator.State.Profile is not null"),
            initial_phone_route.index("GoToAsync(PhoneShellRoutes.RunnerAbsolute)"),
        )
        self.assertLess(
            initial_phone_route.index("coordinator.State.WorkspaceId is not null"),
            initial_phone_route.index("GoToAsync(PhoneShellRoutes.RunnerAbsolute)"),
        )
        create_handler = runners[
            runners.index('create.AutomationId = "home-new-runner"'):
            runners.index("quick.Add(open)")
        ]
        self.assertIn("Coordinator.CreateRunnerAsync()", create_handler)
        self.assertNotIn("Coordinator.State.Profile", create_handler)
        self.assertNotIn("Coordinator.State.WorkspaceId", create_handler)
        self.assertNotIn("GoToAsync", create_handler)
        self.assertNotIn("CreatePhoneTab<PlayPage>", phone_shell)
        self.assertNotIn("CreatePhoneTab<CampaignPage>", phone_shell)
        self.assertNotIn("CreatePhoneTab<PhonePlayPage>", phone_shell)
        self.assertNotIn("CreatePhoneTab<PhoneTablePage>", phone_shell)
        self.assertNotIn("AddTransient<PhonePlayPage>", (PROJECT / "MauiProgram.cs").read_text(encoding="utf-8"))
        self.assertNotIn("AddTransient<PhoneTablePage>", (PROJECT / "MauiProgram.cs").read_text(encoding="utf-8"))
        self.assertNotIn("new NativeCommandPage", build)
        self.assertNotIn("SetExhaustiveActionsVisible", build)
        self.assertNotIn("AddTools", build)
        self.assertNotIn(
            "new NativeCommandPage",
            (PROJECT / "Native" / "BuildFlowPages.cs").read_text(encoding="utf-8"),
        )
        for marker in (
            'CreateTabletDestination<HomePage>',
            'CreateTabletDestination<TabletBuildPage>',
            'CreateTabletDestination<PlayPage>',
            'CreateTabletDestination<CampaignPage>',
            'CreateTabletDestination<MorePage>',
        ):
            self.assertIn(marker, tablet_shell)
        self.assertIn('this(coordinator, "//tablet-build", "Home")', runners)
        self.assertNotIn('this(coordinator, "//build", "Home")', runners)
        self.assertIn("TabBar", shell)
        self.assertIn("Shell.SetTabBar", shell)
        self.assertIn("ContentPage", page)
        self.assertEqual(2, page.count("if (!_actionGate.TryClaim())"))
        self.assertEqual(2, page.count("_actionGate.Release();"))
        for method, next_method in (
            ("private void TryScheduleCoordinatorRefresh", "private void DispatchCoordinatorRefresh"),
            ("private async Task DrainCoordinatorRefreshAsync", "private async Task NotifyPlayReviewSafeMomentAsync"),
        ):
            with self.subTest(refresh_guard=method):
                method_body = page.split(method, 1)[1].split(next_method, 1)[0]
                # Both scheduling and the eventual callback must reject a claimed
                # action before reading or consuming pending refresh work.
                self.assertRegex(
                    method_body,
                    r"if\s*\(!IsCurrentAppearanceGeneration\(appearanceGeneration\)"
                    r"\s*\|\|\s*_actionGate\.IsClaimed"
                    r"\s*\|\|\s*Volatile\.Read\(ref _appearanceRefreshActive\) > 0\)"
                    r"\s*\{\s*return;\s*\}",
                )
                self.assertLess(
                    method_body.index("_actionGate.IsClaimed"),
                    method_body.index("_coordinatorRefresh.TryGetPendingRequest("),
                )
        self.assertNotIn("_runningActionDepth", page)
        self.assertNotIn("Microsoft.NET.Sdk.Razor", project)
        self.assertNotIn("Components.WebView.Maui", project)
        self.assertNotIn("Chummer.Blazor", project)

    def test_phone_beta_hides_rook_launches_but_keeps_dormant_implementation(self) -> None:
        launch_surfaces = "\n".join(
            (PROJECT / "Native" / filename).read_text(encoding="utf-8")
            for filename in (
                "BuildPage.cs",
                "CreationFoundationPage.cs",
                "CreationPrerequisitePage.cs",
                "CreationPrerequisitePreviewPage.cs",
                "AttributeEditPage.cs",
            )
        )
        self.assertNotIn("new RookConversationPage", launch_surfaces)
        self.assertNotIn("Ask Build Ghost", launch_surfaces)
        self.assertNotIn("Ask Rook", launch_surfaces)
        self.assertTrue((PROJECT / "Native" / "RookConversationPage.cs").is_file())
        self.assertTrue((PROJECT / "Native" / "RookConversation.cs").is_file())

    def test_android_restores_the_last_local_workspace_after_process_restart(self) -> None:
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        initialize = coordinator[coordinator.index("public async Task InitializeAsync") :]
        initialize = initialize[
            : initialize.index(
                "public async Task<NativeWorkspaceActivationReceipt?> OpenLocalAsync"
            )
        ]
        restore = coordinator[coordinator.index("private async Task RestoreSelectedWorkspaceAsync") :]
        restore = restore[: restore.index("private void RefreshSurface")]

        self.assertIn("SelectedWorkspacePreferenceKey", coordinator)
        self.assertLess(
            initialize.index("await _presenter.InitializeAsync"),
            initialize.index("await RestoreSelectedWorkspaceAsync"),
        )
        self.assertIn("State.OpenWorkspaces.Count == 1", restore)
        self.assertIn("State.Session.ActiveWorkspaceId", restore)
        self.assertIn("State.Profile is not null", restore)
        self.assertIn("new CharacterWorkspaceId(selectedId)", restore)
        self.assertIn("await _presenter.LoadAsync(workspaceId.Value", restore)
        self.assertIn("await _presenter.LoadAsync", restore)
        self.assertNotIn("await _presenter.SwitchWorkspaceAsync", restore)
        self.assertIn("else if (_initialized && State.OpenWorkspaces.Count == 0)", coordinator)
        self.assertIn("Preferences.Default.Set(SelectedWorkspacePreferenceKey", coordinator)

    def test_character_settings_catalog_survives_android_process_restart(self) -> None:
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")

        initialize = coordinator[coordinator.index("public async Task InitializeAsync") :]
        initialize = initialize[
            : initialize.index(
                "public async Task<NativeWorkspaceActivationReceipt?> OpenLocalAsync"
            )
        ]
        state_changed = coordinator[coordinator.index("private void OnPresenterStateChanged") :]
        state_changed = state_changed[: state_changed.index("private void OnShellStateChanged")]

        self.assertIn("CharacterSettingsCatalogPreferenceKey", coordinator)
        self.assertLess(
            initialize.index("RestoreCharacterSettingsCatalog();"),
            initialize.index("await _presenter.InitializeAsync"),
        )
        self.assertIn("PersistCharacterSettingsCatalog();", state_changed)
        self.assertIn("DesktopPreferenceStateRuntime.SetCurrent", coordinator)

    def test_build_uses_native_drill_down_navigation_without_horizontal_pwa_tabs(self) -> None:
        build = (PROJECT / "Native" / "BuildPage.cs").read_text(encoding="utf-8")
        flow = (PROJECT / "Native" / "BuildFlowPages.cs").read_text(encoding="utf-8")
        commands = (PROJECT / "Native" / "NativeCommandPage.cs").read_text(encoding="utf-8")
        theme = (PROJECT / "Native" / "NativeTheme.cs").read_text(encoding="utf-8")

        self.assertIn("BuildSectionPage", build + flow)
        self.assertIn("BuildValueGroupPage", flow)
        self.assertIn("BuildNavigation.GroupKey", flow)
        self.assertIn("NativeCommandGroupPage", commands)
        self.assertIn("NativeTheme.NavigationRow", build + flow + commands)
        navigation_row = theme[theme.index("public static Border NavigationRow") :]
        navigation_row = navigation_row[: navigation_row.index("public static Label FieldLabel")]
        self.assertIn("Button interaction = new()", navigation_row)
        self.assertIn("interaction.Clicked +=", navigation_row)
        self.assertIn("Grid.SetColumnSpan(interaction, 2)", navigation_row)
        self.assertNotIn("TapGestureRecognizer", navigation_row)
        self.assertIn("SemanticProperties.SetDescription", theme)
        self.assertIn("CollectionItemTitle(item.Label)", flow)
        collection_first = flow[flow.index("if (Coordinator.State.ActiveCollectionEditor is not null)") :]
        collection_first = collection_first[: collection_first.index("else")]
        self.assertLess(collection_first.index("AddValueGroups();"), collection_first.index("AddQuickActions();"))
        self.assertLess(collection_first.index("AddQuickActions();"), collection_first.index("AddSectionActions();"))
        self.assertNotIn("ScrollOrientation.Horizontal", build)
        self.assertNotIn("AddTabs", build)
        self.assertNotIn("Show all", build)

    def test_action_search_and_groups_present_dynamic_dialogs(self) -> None:
        commands = (PROJECT / "Native" / "NativeCommandPage.cs").read_text(encoding="utf-8")
        dialog = (PROJECT / "Native" / "NativeDialogPage.cs").read_text(encoding="utf-8")

        self.assertIn('AutomationId = "command-search"', commands)
        self.assertEqual(
            2,
            commands.count(
                "await Navigation.PushModalAsync(new NavigationPage(new NativeDialogPage"
            ),
        )
        self.assertIn('row.AutomationId = $"command-action-{Token(command.Id)}"', commands)
        self.assertIn("RequiresStructuralRerender", dialog)
        self.assertIn("FieldShapeMatches", dialog)
        self.assertIn("OptionsMatch", dialog)

    def test_tablet_collection_keeps_item_name_visible_ahead_of_metadata(self) -> None:
        tablet = (PROJECT / "Native" / "TabletBuildPage.cs").read_text(encoding="utf-8")
        self.assertIn("CollectionItemCopy(item.Label)", tablet)
        self.assertIn('label.IndexOf(" · ", StringComparison.Ordinal)', tablet)

    def test_dialog_commit_recovers_the_active_section_projection(self) -> None:
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        self.assertIn("State.ContentRevision > contentRevision", coordinator)
        self.assertIn("State.ActiveDialog is null", coordinator)
        self.assertIn("_presenter.ExecuteWorkspaceActionAsync(activeSectionAction", coordinator)

    def test_attributes_and_origin_dossier_have_native_mutation_paths(self) -> None:
        build = (PROJECT / "Native" / "BuildPage.cs").read_text(encoding="utf-8")
        flow = (PROJECT / "Native" / "BuildFlowPages.cs").read_text(encoding="utf-8")
        attributes = (PROJECT / "Native" / "AttributeEditPage.cs").read_text(encoding="utf-8")
        dossier = (PROJECT / "Native" / "OriginDossierPage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")

        self.assertIn('"Origin dossier"', build + dossier)
        self.assertIn('automationId: "build-origin-dossier"', build)
        self.assertIn("AttributeWorkbenchProjector.BuildRows", flow + attributes)
        self.assertIn("AttributeEditRequest", attributes + coordinator)
        self.assertIn("OriginDossierEditRequest", dossier + coordinator)
        self.assertIn("_presenter.ApplyAttributeEditAsync", coordinator)
        self.assertIn("_presenter.ApplyOriginDossierEditAsync", coordinator)
        for automation_id in (
            "attribute-save-",
            "origin-dossier-identity",
            "origin-dossier-story",
        ):
            self.assertIn(automation_id, attributes + dossier)
        self.assertIn('save.AutomationId = $"origin-dossier-', dossier)
        self.assertNotIn("WebView", attributes + dossier)

    def test_character_notes_have_revision_bound_phone_save_path(self) -> None:
        build = (PROJECT / "Native" / "BuildPage.cs").read_text(encoding="utf-8")
        notes = (PROJECT / "Native" / "CharacterNotesPage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")

        self.assertIn('automationId: "build-character-notes"', build)
        self.assertIn('"character-notes-editor"', notes)
        self.assertIn('"character-game-notes-editor"', notes)
        self.assertIn('"character-group-notes-editor"', notes)
        self.assertIn("if (profile.Created)", notes)
        self.assertIn('_save.AutomationId = "character-notes-save"', notes)
        self.assertIn("CharacterNotesEditRequest", notes + coordinator)
        self.assertIn("ExpectedContentRevision", coordinator)
        self.assertIn("State.WorkspaceId != request.WorkspaceId", coordinator)
        self.assertIn("State.ContentRevision != request.ExpectedContentRevision", coordinator)
        self.assertIn("_presenter.UpdateMetadataAsync", coordinator)
        self.assertIn("new UpdateWorkspaceMetadata(profile.Name, profile.Alias, request.CharacterNotes)", coordinator)
        self.assertIn("GameNotes = request.GameNotes", coordinator)
        self.assertIn("GroupNotes = request.GroupNotes", coordinator)
        self.assertIn("await _presenter.SaveAsync", coordinator)
        self.assertIn("coordinator.CharacterNotes", notes)
        self.assertIn("coordinator.GameNotes", notes)
        self.assertIn("coordinator.GroupNotes", notes)
        self.assertIn("State.Profile?.CharacterNotes", coordinator)
        self.assertIn("State.Profile?.GameNotes", coordinator)
        self.assertIn("State.Profile?.GroupNotes", coordinator)
        self.assertIn("_characterNotes = request.CharacterNotes", coordinator)
        self.assertIn("_gameNotes = request.GameNotes", coordinator)
        self.assertIn("_groupNotes = request.GroupNotes", coordinator)
        self.assertIn("await Navigation.PopAsync", notes)
        self.assertNotIn("XDocument", notes + coordinator)
        self.assertNotIn("<notes>", notes + coordinator)

    def test_character_notes_have_digest_bound_api36_restart_proof_lane(self) -> None:
        driver = (REPO / "tests" / "run_api36_character_notes_e2e.py").read_text(
            encoding="utf-8"
        )

        self.assertIn('"character-notes"', driver)
        self.assertIn('"characterNotesEditPersisted": "pass"', driver)
        self.assertIn('"allCreationNotesEdited": "pass"', driver)
        self.assertIn('"creationWorkspaceXmlPersisted": "pass"', driver)
        self.assertIn('"creationProcessRestartUiReadback": "pass"', driver)
        self.assertIn('"allCareerNotesEdited": "pass"', driver)
        self.assertIn('"careerWorkspaceXmlPersisted": "pass"', driver)
        self.assertIn('"careerProcessRestartUiReadback": "pass"', driver)
        self.assertIn('"controls": control_proofs', driver)
        self.assertIn('api != "36"', driver)
        self.assertIn('"apkSha256": shared.sha256(args.apk.resolve())', driver)
        self.assertIn('"driverSha256": shared.sha256(driver)', driver)
        self.assertIn('"sharedDriverSha256": Path(shared.__file__).resolve()', driver)
        self.assertIn('device.shell("am", "force-stop", shared.PACKAGE)', driver)

    def test_career_reputation_has_revision_and_source_bound_phone_save_path(self) -> None:
        build = (PROJECT / "Native" / "BuildPage.cs").read_text(encoding="utf-8")
        page = (PROJECT / "Native" / "CareerReputationPage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")

        self.assertIn('automationId: "build-career-reputation"', build)
        self.assertIn("if (Coordinator.State.Profile?.Created == true)", build)
        self.assertIn("PrepareCareerReputationEditAsync", build + coordinator)
        self.assertIn("ApplyCareerReputationEditAsync", page + coordinator)
        self.assertIn("CareerReputationEditRequest", page)
        self.assertIn("BurnStreetCredRequest", page + coordinator)
        self.assertIn("ApplyBurnStreetCredAsync", page + coordinator)
        self.assertIn("ExpectedContentRevision", coordinator)
        self.assertIn("State.WorkspaceId != request.WorkspaceId", coordinator)
        self.assertIn("State.ContentRevision != request.ExpectedContentRevision", coordinator)
        self.assertIn("await _presenter.SaveAsync", coordinator)
        for automation_id in (
            "career-reputation-street-cred",
            "career-reputation-notoriety",
            "career-reputation-public-awareness",
            "career-reputation-astral",
            "career-reputation-wild",
            "career-reputation-save",
            "career-reputation-burn-street-cred",
        ):
            self.assertIn(automation_id, page)
        self.assertIn("if (editor.AstralReputationVisible)", page)
        self.assertIn("if (editor.WildReputationVisible)", page)
        self.assertIn("Enumerable.Range(0, 101)", page)
        self.assertNotIn("XDocument", page + coordinator)

    def test_career_reputation_has_digest_bound_api36_restart_proof_lane(self) -> None:
        driver = (REPO / "tests" / "run_api36_career_reputation_e2e.py").read_text(
            encoding="utf-8"
        )

        self.assertIn('"career-reputation"', driver)
        for control in (
            "nudStreetCred",
            "nudNotoriety",
            "nudPublicAware",
            "nudAstralReputation",
            "nudWildReputation",
        ):
            self.assertIn(f'"{control}"', driver)
        self.assertIn('"coreOnlySourceVisibilityEnforced": "pass"', driver)
        self.assertIn('"allCareerReputationEdited": "pass"', driver)
        self.assertIn('"streetCredBurnConfirmed": "pass"', driver)
        self.assertIn('"burntStreetCredIncrementedByTwo": "pass"', driver)
        self.assertIn('"cmdBurnStreetCred"', driver)
        self.assertIn('"careerWorkspaceXmlPersisted": "pass"', driver)
        self.assertIn('"careerUiReopenReadback": "pass"', driver)
        self.assertIn('"careerProcessRestartUiReadback": "pass"', driver)
        self.assertIn('"controls": controls', driver)
        self.assertIn('api != "36"', driver)
        self.assertIn('"apkSha256": shared.sha256(args.apk.resolve())', driver)
        self.assertIn('"driverSha256": shared.sha256(driver)', driver)
        self.assertIn('device.shell("am", "force-stop", shared.PACKAGE)', driver)

    def test_situational_modifiers_have_revision_bound_creation_and_career_save_path(self) -> None:
        build = (PROJECT / "Native" / "BuildPage.cs").read_text(encoding="utf-8")
        page = (PROJECT / "Native" / "SituationalModifiersPage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")

        self.assertIn('automationId: "build-situational-modifiers"', build)
        self.assertIn("PrepareSituationalModifiersEditAsync", build + coordinator)
        self.assertIn("ApplySituationalModifiersEditAsync", page + coordinator)
        self.assertIn("SituationalModifiersEditRequest", page)
        self.assertIn("ExpectedContentRevision", coordinator)
        self.assertIn("State.WorkspaceId != request.WorkspaceId", coordinator)
        self.assertIn("State.ContentRevision != request.ExpectedContentRevision", coordinator)
        self.assertIn("await _presenter.SaveAsync", coordinator)
        self.assertIn('"situational-counterspelling-dice"', page)
        self.assertIn('"situational-lift-carry-hits"', page)
        self.assertIn('"situational-modifiers-save"', page)
        self.assertIn("Enumerable.Range(0, 101)", page)
        self.assertNotIn("XDocument", page + coordinator)

    def test_situational_modifiers_have_digest_bound_api36_restart_proof_lane(self) -> None:
        driver = (REPO / "tests" / "run_api36_situational_modifiers_e2e.py").read_text(
            encoding="utf-8"
        )

        self.assertIn('"journey": "situational-modifiers"', driver)
        for form in ("CharacterCreate", "CharacterCareer"):
            self.assertIn(f'"{form}"', driver)
        for control in ("nudCounterspellingDice", "nudLiftCarryHits"):
            self.assertIn(f'"{control}"', driver)
        self.assertIn('"allCreationSituationalModifiersEdited": "pass"', driver)
        self.assertIn('"creationWorkspaceXmlPersisted": "pass"', driver)
        self.assertIn('"creationUiReopenReadback": "pass"', driver)
        self.assertIn('"creationProcessRestartUiReadback": "pass"', driver)
        self.assertIn('"allCareerSituationalModifiersEdited": "pass"', driver)
        self.assertIn('"careerWorkspaceXmlPersisted": "pass"', driver)
        self.assertIn('"careerUiReopenReadback": "pass"', driver)
        self.assertIn('"careerProcessRestartUiReadback": "pass"', driver)
        self.assertIn('"controls": controls', driver)
        self.assertIn('api != "36"', driver)
        self.assertIn('"apkSha256": shared.sha256(args.apk.resolve())', driver)
        self.assertIn('"driverSha256": shared.sha256(driver)', driver)
        self.assertIn('device.shell("am", "force-stop", shared.PACKAGE)', driver)

    def test_primary_arm_has_revision_bound_ambidextrous_safe_phone_path(self) -> None:
        # Reuse the tested unique-member selector; no imported TestCase at module scope.
        from test_api36_e2e_driver import Api36EditingE2EDriverTests
        member = Api36EditingE2EDriverTests._coordinator_member
        build = (PROJECT / "Native" / "BuildPage.cs").read_text(encoding="utf-8")
        page = (PROJECT / "Native" / "PrimaryArmPage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        save = member(page, "private async Task SaveAsync(")
        prepare = member(coordinator, "internal async Task<PrimaryArmEditorState?> PreparePrimaryArmEditAsync(")
        issued = member(coordinator, "internal Task<bool> TryApplyBoundPrimaryArmEditAsync(")
        core = member(coordinator, "private async Task<bool> ApplyPrimaryArmEditCoreAsync(")

        self.assertIn('automationId: "build-primary-arm"', build)
        self.assertIn("Coordinator.PreparePrimaryArmEditAsync(original)", build)
        self.assertEqual(2, prepare.count("IsNativeEditDisplayCurrent(original)"))
        self.assertLess(prepare.index("IsNativeEditDisplayCurrent(original)"),
                        prepare.index("await _presenter.PreparePrimaryArmEditAsync"))
        self.assertLess(prepare.index("editor.ContentRevision != original.ContentRevision"),
                        prepare.index("_primaryArmEditors.GetValue(editor, _ => original);"))
        self.assertIn("editor.WorkspaceId != original.WorkspaceId", prepare)
        self.assertLess(issued.index("_primaryArmEditors.TryGetValue(editor, out CharacterOverviewState? original)"),
                        issued.index("WithWorkspaceActivationGateAsync"))
        self.assertIn("return Task.FromResult(false);", issued)
        self.assertLess(issued.index("!isCurrentEditor()"), issued.index("ApplyPrimaryArmEditCoreAsync("))
        self.assertIn("new(editor.WorkspaceId, editor.ContentRevision, value), original, cancellationToken)", issued)
        self.assertNotIn("= State;", issued)
        self.assertNotIn("_presenter.", issued)
        self.assertLess(save.index("if (_editor.Ambidextrous)"), save.index("TryApplyBoundPrimaryArmEditAsync("))
        self.assertLess(save.index("long appearance = CaptureAppearanceGeneration();"),
                        save.index("TryApplyBoundPrimaryArmEditAsync("))
        self.assertIn("_editor, value, () => IsCurrentAppearanceGeneration(appearance)", save)
        self.assertLess(save.index("saved && IsCurrentAppearanceGeneration(appearance)"),
                        save.index("await Navigation.PopAsync();"))
        self.assertLess(save.index("Coordinator.IsPrimaryArmSaveCurrent(_editor)"),
                        save.index("await Navigation.PopAsync();"))
        self.assertNotIn("Coordinator.ApplyPrimaryArmEditAsync(", save)
        self.assertNotIn("PrimaryArmEditRequest", page)  # Coordinator constructs it from the issued editor.
        mutation = core.index("await bound.ApplyPrimaryArmEditAsync(")
        checkpoint = core.index("await persistence.SaveAsync(")
        for guard in (
            "!IsNativeEditDisplayCurrent(original)",
            "original.WorkspaceId != request.WorkspaceId",
            "original.ContentRevision != request.ExpectedContentRevision",
            "original.DisplayOwnerContext is not { IsValid: true } owner",
            "_presenter is not IOwnerBoundWorkspaceMutationPresenter bound",
            "_presenter is not IOwnerBoundWorkspacePersistencePresenter persistence",
        ):
            self.assertLess(core.index(guard), mutation)
        self.assertIn("request, owner, cancellationToken);", core)
        for guard in (
            "!mutation.Success", "mutation.Value is not { } committed",
            "committed.Id != request.WorkspaceId", "original.ContentRevision == long.MaxValue",
            "committed.ContentRevision != original.ContentRevision + 1",
            "committed.SavedRevision != original.SavedRevision",
            "!IsNativeMutationObservationCurrent(original, committed.ContentRevision)",
        ):
            self.assertLess(mutation, core.index(guard))
            self.assertLess(core.index(guard), checkpoint)
        self.assertIn("owner, committed.Id, committed.ContentRevision, cancellationToken);", core)
        for guard in (
            "!saved.Success", "saved.Value is not { } receipt", "receipt.Id != committed.Id",
            "receipt.ContentRevision != committed.ContentRevision",
            "receipt.SavedRevision != committed.ContentRevision",
            "!IsNativeMutationObservationCurrent(original, receipt.ContentRevision)",
            "State.SavedRevision != receipt.SavedRevision",
        ):
            self.assertLess(checkpoint, core.index(guard))
            self.assertLess(core.index(guard), core.index("TimeSpan.FromSeconds(5)"))
        self.assertEqual(1, core.count("await bound.ApplyPrimaryArmEditAsync("))
        self.assertEqual(1, core.count("await persistence.SaveAsync("))
        self.assertNotIn("await _presenter.", core)
        self.assertIn('["Ambidextrous"]', page)
        self.assertIn('["Left", "Right"]', page)
        self.assertIn('"primary-arm-choice"', page)
        self.assertIn('"primary-arm-save"', page)
        self.assertNotIn("XDocument", page + coordinator)

    def test_primary_arm_has_digest_bound_api36_restart_and_gate_proof_lane(self) -> None:
        driver = (REPO / "tests" / "run_api36_primary_arm_e2e.py").read_text(
            encoding="utf-8"
        )

        self.assertIn('"journey": "primary-arm"', driver)
        for form in ("CharacterCreate", "CharacterCareer"):
            self.assertIn(f'"{form}"', driver)
        self.assertIn('CONTROL = "cboPrimaryArm"', driver)
        self.assertIn('"creationPrimaryArmEdited": "pass"', driver)
        self.assertIn('"creationWorkspaceXmlPersisted": "pass"', driver)
        self.assertIn('"creationProcessRestartUiReadback": "pass"', driver)
        self.assertIn('"careerPrimaryArmEdited": "pass"', driver)
        self.assertIn('"careerWorkspaceXmlPersisted": "pass"', driver)
        self.assertIn('"careerProcessRestartUiReadback": "pass"', driver)
        self.assertIn('"ambidextrousReadOnlyGateEnforced": "pass"', driver)
        self.assertIn('picker.attributes.get("enabled") != "false"', driver)
        self.assertIn('save.attributes.get("enabled") != "false"', driver)
        self.assertIn('"controls": controls', driver)
        self.assertIn('api != "36"', driver)
        self.assertIn('"apkSha256": shared.sha256(args.apk.resolve())', driver)
        self.assertIn('"driverSha256": shared.sha256(driver)', driver)
        self.assertIn('device.shell("am", "force-stop", shared.PACKAGE)', driver)

    def test_explicit_save_actions_are_truthful_and_have_api36_restart_proof(self) -> None:
        build = (PROJECT / "Native" / "BuildPage.cs").read_text(encoding="utf-8")
        more = (PROJECT / "Native" / "MorePage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(
            encoding="utf-8"
        )
        driver = (REPO / "tests" / "run_api36_explicit_save_e2e.py").read_text(
            encoding="utf-8"
        )
        shared_driver = (REPO / "tests" / "run_api36_editing_e2e.py").read_text(
            encoding="utf-8"
        )

        self.assertIn('AutomationId = "build-save-runner"', build)
        self.assertIn('save.AutomationId = "more-save-runner"', more)
        self.assertIn("Coordinator.SaveAsync", build + more)
        self.assertIn("await _presenter.SaveAsync", coordinator)
        self.assertIn("_durableSaveNotice = null;", coordinator)
        self.assertIn("TryRefreshWorkspaceAuthorityAsync", coordinator)
        self.assertIn("bool durableSaveVerified = IsNativePersistenceViewCurrent(original,", coordinator)
        self.assertIn("CommandResult<WorkspaceSaveReceipt> saved = await bound.SaveAsync(owner, workspaceId,", coordinator)
        self.assertIn("OriginalOwner = original.DisplayOwnerContext", coordinator)
        self.assertIn("_durableSaveNotice = new NativeDurableSaveNotice(", coordinator)
        self.assertIn('_notice = "Saved.";', coordinator)
        self.assertIn('"journey": "explicit-save"', driver)
        self.assertIn('"creationBuildToolbarSaveInvoked": "pass"', driver)
        self.assertIn('"creationMorePageSaveInvoked": "pass"', driver)
        self.assertIn('"careerBuildToolbarSaveInvoked": "pass"', driver)
        self.assertIn('"careerMorePageSaveInvoked": "pass"', driver)
        self.assertIn('saved_revision != content_revision', driver)
        self.assertIn('device.shell("am", "force-stop", shared.PACKAGE)', driver)
        self.assertIn("shared.assert_phone_shell_surface(", driver)
        self.assertIn('"phoneShellObservations": {', driver)
        self.assertIn('route_resource_id="phone-more"', driver)
        self.assertIn("observed_destination_ids != expected_ids", shared_driver)
        self.assertIn("forbidden_destination_labels", shared_driver)
        self.assertIn("forbidden_support_labels", shared_driver)
        for postponed in ("Play", "Table", "Campaign", "Rook", "Tough Tongue", "All actions"):
            self.assertIn(f'"{postponed}"', shared_driver)
        self.assertNotIn('device.wait("Continue building"', driver)
        self.assertNotIn('device.wait("Runner"', driver)
        self.assertIn('"controls": controls', driver)
        self.assertIn('api != "36"', driver)
        self.assertIn('"apkSha256": shared.sha256(args.apk.resolve())', driver)
        self.assertIn('"driverSha256": shared.sha256(driver)', driver)

    def test_nested_collection_notes_have_digest_bound_api36_restart_proof_lane(self) -> None:
        driver = (
            REPO / "tests" / "run_api36_nested_collection_notes_e2e.py"
        ).read_text(encoding="utf-8")

        self.assertIn('"nested-collection-notes"', driver)
        self.assertIn('"CharacterCreate"', driver)
        self.assertIn('"CharacterCareer"', driver)
        self.assertIn('"tsWeaponAccessoryNotes"', driver)
        self.assertIn('"tsArmorModNotes"', driver)
        self.assertIn('"tsGearPluginNotes"', driver)
        self.assertIn('"allCreationNestedNotesEdited": "pass"', driver)
        self.assertIn('"creationWorkspaceXmlPersisted": "pass"', driver)
        self.assertIn('"creationProcessRestartUiReadback": "pass"', driver)
        self.assertIn('"allCareerNestedNotesEdited": "pass"', driver)
        self.assertIn('"careerWorkspaceXmlPersisted": "pass"', driver)
        self.assertIn('"careerProcessRestartUiReadback": "pass"', driver)
        self.assertIn('"controls": control_proofs', driver)
        self.assertIn('api != "36"', driver)
        self.assertIn('"apkSha256": shared.sha256(args.apk.resolve())', driver)
        self.assertIn('"driverSha256": shared.sha256(driver)', driver)
        self.assertIn('device.shell("am", "force-stop", shared.PACKAGE)', driver)
        self.assertIn('read_nested_note(character, target)', driver)

    def test_collection_items_have_typed_stable_id_phone_editing_paths(self) -> None:
        flow = (PROJECT / "Native" / "BuildFlowPages.cs").read_text(encoding="utf-8")
        editor = (PROJECT / "Native" / "CollectionEditorPages.cs").read_text(encoding="utf-8")
        tablet = (PROJECT / "Native" / "TabletBuildPage.cs").read_text(encoding="utf-8")
        page = (PROJECT / "Native" / "NativePageBase.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")

        self.assertIn("ActiveCollectionEditor", flow + editor)
        self.assertIn("WorkspaceCollectionItemTarget", editor)
        self.assertIn("WorkspacePatchCollectionItemRequest", editor)
        self.assertIn("WorkspaceMoveCollectionItemRequest", editor)
        self.assertIn("WorkspaceDeleteCollectionItemRequest", editor)
        self.assertIn("WorkspaceAddNestedCollectionItemRequest", editor)
        self.assertIn("SectionQuickActionCatalog.ForSection", flow)
        self.assertIn("_presenter.ApplyCollectionMutationAsync", coordinator)
        self.assertIn("_presenter.HandleUiControlAsync", coordinator)
        self.assertIn("Coordinator.HandleUiControlAsync(action.ControlId)", flow)
        self.assertNotIn("Coordinator.ExecuteCommandAsync(action.ControlId)", flow)
        self.assertIn("new CollectionItemEditorPage", flow)
        self.assertIn("new NestedCollectionAddPage", editor)
        self.assertIn("RunWithConditionalRefreshAsync", page + editor + tablet)
        self.assertIn("private async Task<bool> SaveAsync", editor)
        self.assertIn("private async Task<bool> SaveInspectorAsync", tablet)
        self.assertIn("return false;", editor + tablet)
        for automation_id in (
            "collection-item-",
            "collection-field-",
            "collection-save-",
            "collection-move-up-",
            "collection-move-down-",
            "collection-delete-",
            "collection-add-",
            "nested-save",
            "section-quick-",
        ):
            self.assertIn(automation_id, flow + editor)
        self.assertNotIn("XDocument", editor)
        self.assertNotIn("XPath", editor)
        self.assertNotIn("<character", editor)

    def test_condition_monitors_have_closed_career_phone_and_tablet_editors(self) -> None:
        from test_api36_e2e_driver import Api36EditingE2EDriverTests
        member = Api36EditingE2EDriverTests._coordinator_member
        flow = (PROJECT / "Native" / "BuildFlowPages.cs").read_text(encoding="utf-8")
        phone = (PROJECT / "Native" / "ConditionMonitorEditPage.cs").read_text(encoding="utf-8")
        tablet = (PROJECT / "Native" / "TabletBuildPage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        presentation = (
            WORKSPACE / "chummer-presentation" / "Chummer.Presentation"
            / "Overview" / "WorkspaceXmlMutationCatalog.cs"
        ).read_text(encoding="utf-8")

        refresh = member(phone, "protected override void Refresh(")
        dispatch = "Coordinator.TryApplyBoundConditionMonitorEditAsync("
        self.assertLess(refresh.index("long generation = ++_renderGeneration;"), refresh.index(dispatch))
        self.assertLess(refresh.index("long appearance = CaptureAppearanceGeneration();"), refresh.index(dispatch))
        self.assertLess(refresh.index("CharacterOverviewState original = Coordinator.State;"), refresh.index(dispatch))
        self.assertEqual(2, refresh.count(dispatch))
        self.assertEqual(2, refresh.count(
            "original, () => generation == _renderGeneration && IsCurrentAppearanceGeneration(appearance)"))
        self.assertIn("new ConditionMonitorEditRequest(track.Track, SelectedNumber(filled, track.Filled))", refresh)
        self.assertIn("new ConditionMonitorEditRequest(track.Track, 0)", refresh)
        self.assertNotIn("Coordinator.ApplyConditionMonitorEditAsync(", refresh)
        inspector = member(tablet, "private async Task<bool> ApplyConditionInspectorAsync(")
        self.assertIn("Coordinator.TryApplyBoundConditionMonitorEditAsync(request, expected,", inspector)
        self.assertIn("() => IsCurrentConditionInspector(generation, expected, request.Track)", inspector)
        core = member(coordinator, "private async Task<bool> ApplyConditionMonitorEditCoreAsync(")
        mutation = core.index("await bound.ApplyConditionMonitorEditAsync(")
        for guard in (
            "original.DisplayOwnerContext is not { IsValid: true } owner",
            "original.WorkspaceId is not { } workspaceId",
            "_presenter is not IOwnerBoundWorkspaceMutationPresenter bound",
        ):
            self.assertLess(core.index(guard), mutation)
        self.assertIn("request, owner, workspaceId, original.ContentRevision, cancellationToken);", core)
        for guard in (
            "!result.Success", "result.Value is not { } receipt", "receipt.Id != workspaceId",
            "original.ContentRevision == long.MaxValue",
            "receipt.ContentRevision != original.ContentRevision + 1",
            "receipt.SavedRevision != original.SavedRevision",
            "!IsNativeMutationObservationCurrent(original, receipt.ContentRevision)",
            "State.SavedRevision != original.SavedRevision",
        ):
            self.assertLess(mutation, core.index(guard))
            self.assertLess(core.index(guard), core.index("await SyncShellAsync("))
        self.assertEqual(1, core.count("await bound.ApplyConditionMonitorEditAsync("))
        self.assertEqual(2, core.count("!IsNativeMutationObservationCurrent(original, receipt.ContentRevision)"))
        self.assertNotIn("await _presenter.", core)
        self.assertNotIn("SaveAsync(", core)  # Generic editing remains dirty; wizard checkpoint is separate.
        self.assertIn("ActiveConditionMonitor", flow + phone + tablet)
        self.assertIn("ConditionMonitorEditRequest", phone + tablet + coordinator)
        self.assertIn("Condition monitors can only be changed for a created/career runner", presentation)
        for automation_id in (
            "condition-monitor-editor-", "condition-monitor-filled-",
            "condition-monitor-save-", "condition-monitor-clear-",
            "tablet-condition-track-", "tablet-condition-filled-",
            "tablet-condition-save-", "tablet-condition-clear-",
        ):
            self.assertIn(automation_id, flow + phone + tablet)
        self.assertNotIn("XDocument", phone + tablet)
        self.assertNotIn("XPath", phone + tablet)
        self.assertNotIn("<character", phone + tablet)

    def test_gear_location_add_is_revision_bound_phone_deep_navigation(self) -> None:
        flow = (PROJECT / "Native" / "BuildFlowPages.cs").read_text(encoding="utf-8")
        page = (PROJECT / "Native" / "GearLocationAddPage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")

        self.assertIn('"gearlocations"', flow)
        self.assertIn("new GearLocationAddPage", flow)
        self.assertIn('automationId: "gear-location-open-add"', flow)
        self.assertIn('AutomationId = "gear-location-name"', page)
        self.assertIn('AutomationId = "gear-location-add"', page)
        self.assertIn("GearLocationAddRequest.MaximumNameLength", page)
        self.assertIn("_workspaceId", page)
        self.assertIn("_contentRevision", page)
        self.assertIn("Coordinator.ApplyGearLocationAddAsync", page)
        self.assertIn("State.WorkspaceId != request.WorkspaceId", coordinator)
        self.assertIn("State.ContentRevision != request.ExpectedContentRevision", coordinator)
        self.assertIn("_presenter.ApplyGearLocationAddAsync", coordinator)
        self.assertIn("await _presenter.SaveAsync", coordinator)
        self.assertNotIn("XDocument", page + coordinator)
        self.assertNotIn("XPath", page + coordinator)
        self.assertNotIn("<gearlocations", page + coordinator)

    def test_weapon_location_add_is_revision_bound_phone_deep_navigation(self) -> None:
        flow = (PROJECT / "Native" / "BuildFlowPages.cs").read_text(encoding="utf-8")
        page = (PROJECT / "Native" / "WeaponLocationAddPage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")

        self.assertIn('case "weaponlocations"', flow)
        self.assertIn("new WeaponLocationAddPage", flow)
        self.assertIn('automationId: "weapon-location-open-add"', flow)
        self.assertIn('AutomationId = "weapon-location-name"', page)
        self.assertIn('AutomationId = "weapon-location-add"', page)
        self.assertIn("WeaponLocationAddRequest.MaximumNameLength", page)
        self.assertIn("_workspaceId", page)
        self.assertIn("_contentRevision", page)
        self.assertIn("Coordinator.ApplyWeaponLocationAddAsync", page)
        self.assertIn("State.WorkspaceId != request.WorkspaceId", coordinator)
        self.assertIn("State.ContentRevision != request.ExpectedContentRevision", coordinator)
        self.assertIn("_presenter.ApplyWeaponLocationAddAsync", coordinator)
        self.assertIn("await _presenter.SaveAsync", coordinator)
        self.assertNotIn("XDocument", page + coordinator)
        self.assertNotIn("XPath", page + coordinator)
        self.assertNotIn("<weaponlocations", page + coordinator)

    def test_vehicle_location_add_covers_global_and_selected_vehicle_branches_with_typed_identity(self) -> None:
        flow = (PROJECT / "Native" / "BuildFlowPages.cs").read_text(encoding="utf-8")
        editor = (PROJECT / "Native" / "CollectionEditorPages.cs").read_text(encoding="utf-8")
        page = (PROJECT / "Native" / "VehicleLocationAddPage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")

        self.assertIn('case "vehiclelocations"', flow)
        self.assertIn("new VehicleLocationAddPage", flow + editor)
        self.assertIn('automationId: "vehicle-location-open-add-global"', flow)
        self.assertIn('"vehicle-location-open-add-{vehicleId:N}"', editor)
        self.assertIn("item.VehicleLocations is null", editor)
        self.assertIn('Guid.TryParseExact(_target.ItemId, "D"', editor)
        self.assertIn('vehicleId?.ToString("N") ?? "global"', page)
        self.assertIn("VehicleLocationAddRequest.MaximumNameLength", page)
        self.assertIn("_vehicleId", page)
        self.assertIn("_workspaceId", page)
        self.assertIn("_contentRevision", page)
        self.assertIn("Coordinator.ApplyVehicleLocationAddAsync", page)
        self.assertIn("State.WorkspaceId != request.WorkspaceId", coordinator)
        self.assertIn("State.ContentRevision != request.ExpectedContentRevision", coordinator)
        self.assertIn("_presenter.ApplyVehicleLocationAddAsync", coordinator)
        self.assertIn("await _presenter.SaveAsync", coordinator)
        self.assertNotIn("XDocument", page + editor + coordinator)
        self.assertNotIn("XPath", page + editor + coordinator)
        self.assertNotIn("<vehiclelocations", page + editor + coordinator)
        self.assertNotIn("<locations", page + editor + coordinator)

    def test_location_rename_is_typed_stable_revision_bound_phone_navigation(self) -> None:
        flow = (PROJECT / "Native" / "BuildFlowPages.cs").read_text(encoding="utf-8")
        page = (PROJECT / "Native" / "LocationRenamePage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")

        self.assertIn("ActiveLocationEditor", flow)
        self.assertIn("WorkspaceLocationItemState", flow)
        self.assertIn("new LocationRenamePage", flow)
        self.assertIn('"location-rename-open-', flow)
        self.assertIn('AutomationId = "location-rename-name"', page)
        self.assertIn('AutomationId = "location-rename-save"', page)
        self.assertIn("LocationRenameRequest.MaximumNameLength", page)
        self.assertIn("_location.Id", page)
        self.assertIn("Coordinator.ApplyLocationRenameAsync", page)
        self.assertIn("State.WorkspaceId != request.WorkspaceId", coordinator)
        self.assertIn("State.ContentRevision != request.ExpectedContentRevision", coordinator)
        self.assertIn("_presenter.ApplyLocationRenameAsync", coordinator)
        self.assertIn("await _presenter.SaveAsync", coordinator)
        self.assertNotIn("XDocument", page + coordinator)
        self.assertNotIn("XPath", page + coordinator)
        self.assertNotIn("<location", page + coordinator)

    def test_device_damage_tracks_use_exact_shared_phone_and_tablet_patch(self) -> None:
        phone = (PROJECT / "Native" / "CollectionEditorPages.cs").read_text(encoding="utf-8")
        tablet = (PROJECT / "Native" / "TabletBuildPage.cs").read_text(encoding="utf-8")
        state = (
            WORKSPACE
            / "chummer-presentation"
            / "Chummer.Presentation"
            / "Overview"
            / "WorkspaceCollectionEditorState.cs"
        ).read_text(encoding="utf-8")
        request = (
            WORKSPACE
            / "chummer-presentation"
            / "Chummer.Presentation"
            / "Overview"
            / "WorkspaceCollectionMutationRequest.cs"
        ).read_text(encoding="utf-8")
        mutation = (
            WORKSPACE
            / "chummer-presentation"
            / "Chummer.Presentation"
            / "Overview"
            / "WorkspaceXmlMutationCatalog.cs"
        ).read_text(encoding="utf-8")
        projector = (
            WORKSPACE
            / "chummer-presentation"
            / "Chummer.Presentation"
            / "Overview"
            / "WorkspaceCollectionEditorProjector.cs"
        ).read_text(encoding="utf-8")

        self.assertIn("WorkspaceItemConditionMonitorState", state)
        self.assertIn("PhysicalConditionMonitor", state + phone + tablet)
        self.assertIn("MatrixConditionMonitor", state + phone + tablet)
        self.assertIn("VehiclePhysicalDamage", request + phone + tablet)
        self.assertIn("VehicleMatrixDamage", request + phone + tablet)
        self.assertIn("GearMatrixDamage", request + phone + tablet)
        self.assertIn("ArmorMatrixDamage", request + phone + tablet)
        self.assertIn("WeaponMatrixDamage", request + phone + tablet)
        self.assertIn("CyberwareMatrixDamage", request + phone + tablet)
        self.assertIn("CharacterVehicleConditionMonitorCalculator.TryCalculatePhysicalMaximum", mutation)
        self.assertIn("CharacterMatrixConditionMonitorCalculator.TryCalculateMaximum", mutation)
        self.assertIn("WorkspaceNestedCollectionKind.Gear", projector)
        self.assertIn("exact condition-monitor maximum is unavailable", mutation)
        self.assertIn("collection-vehicle-physical-damage-", phone)
        self.assertIn("collection-vehicle-matrix-damage-", phone)
        self.assertIn("collection-gear-matrix-damage-", phone)
        self.assertIn("collection-armor-matrix-damage-", phone)
        self.assertIn("collection-weapon-matrix-damage-", phone)
        self.assertIn("collection-cyberware-matrix-damage-", phone)
        self.assertIn('AutomationId = "tablet-vehicle-physical-damage"', tablet)
        self.assertIn('"tablet-vehicle-matrix-damage"', tablet)
        self.assertIn('"tablet-gear-matrix-damage"', tablet)
        self.assertIn('"tablet-armor-matrix-damage"', tablet)
        self.assertIn('"tablet-weapon-matrix-damage"', tablet)
        self.assertIn('"tablet-cyberware-matrix-damage"', tablet)
        self.assertIn("WorkspacePatchCollectionItemRequest", phone + tablet)
        self.assertNotIn("XDocument", phone + tablet)
        self.assertNotIn("XPath", phone + tablet)
        self.assertNotIn("<character", phone + tablet)

    def test_contacts_use_shared_chummer5_semantics_on_phone_and_tablet(self) -> None:
        phone = (PROJECT / "Native" / "CollectionEditorPages.cs").read_text(encoding="utf-8")
        tablet = (PROJECT / "Native" / "TabletBuildPage.cs").read_text(encoding="utf-8")
        e2e = (REPO / "tests" / "run_api36_editing_e2e.py").read_text(encoding="utf-8")
        core = (
            WORKSPACE
            / "chummer-core-engine"
            / "Chummer.Contracts"
            / "Characters"
            / "CharacterContactEditSemantics.cs"
        ).read_text(encoding="utf-8")
        state = (
            WORKSPACE
            / "chummer-presentation"
            / "Chummer.Presentation"
            / "Overview"
            / "WorkspaceCollectionEditorState.cs"
        ).read_text(encoding="utf-8")
        request = (
            WORKSPACE
            / "chummer-presentation"
            / "Chummer.Presentation"
            / "Overview"
            / "WorkspaceCollectionMutationRequest.cs"
        ).read_text(encoding="utf-8")
        mutation = (
            WORKSPACE
            / "chummer-presentation"
            / "Chummer.Presentation"
            / "Overview"
            / "WorkspaceXmlMutationCatalog.cs"
        ).read_text(encoding="utf-8")

        for marker in (
            "FriendsInHighPlaces",
            "ContactForceGroup",
            "ContactMakeFree",
            "ContactForcedLoyalty",
            "IdentityEditable",
            "ConnectionMaximum",
            "CanDelete",
        ):
            self.assertIn(marker, core)
        self.assertIn("WorkspaceContactEditorState", state + phone + tablet)
        self.assertIn("ContactConnection", request + mutation + phone + tablet)
        self.assertIn("ContactLoyalty", request + mutation + phone + tablet)
        self.assertIn("original.IsEnabled", phone + tablet)
        self.assertIn("IsEnabled = value.IsEnabled", phone + tablet)
        self.assertIn("collection-contact-connection-", phone)
        self.assertIn("collection-contact-loyalty-", phone)
        self.assertIn('"tablet-contact-connection"', tablet)
        self.assertIn('"tablet-contact-loyalty"', tablet)
        self.assertIn("item.CanDelete", phone + tablet)
        self.assertIn("WorkspacePatchCollectionItemRequest", phone + tablet)
        for marker in (
            'tap_phone_build_section(device, "relationships")',
            "build-action-tab-relationships-contacts",
            "tablet-build-tab-tab-relationships",
            "tablet-build-action-tab-relationships-contacts",
            "collection-contact-connection-",
            "tablet-contact-connection",
            '"contactInvalidBoundsRejected": "pass"',
            '"contactEditPersisted": "pass"',
            '"contactDeletePersisted": "pass"',
            '"processRestartContactPersistence": "pass"',
        ):
            self.assertIn(marker, e2e)
        self.assertNotIn("XDocument", phone + tablet)
        self.assertNotIn("XPath", phone + tablet)
        self.assertNotIn("<character", phone + tablet)

    def test_pets_use_type_safe_shared_phone_and_tablet_editing(self) -> None:
        phone = (PROJECT / "Native" / "CollectionEditorPages.cs").read_text(encoding="utf-8")
        tablet = (PROJECT / "Native" / "TabletBuildPage.cs").read_text(encoding="utf-8")
        e2e = (REPO / "tests" / "run_api36_editing_e2e.py").read_text(encoding="utf-8")
        core = (
            WORKSPACE
            / "chummer-core-engine"
            / "Chummer.Contracts"
            / "Characters"
            / "CharacterPetEditSemantics.cs"
        ).read_text(encoding="utf-8")
        request = (
            WORKSPACE
            / "chummer-presentation"
            / "Chummer.Presentation"
            / "Overview"
            / "WorkspaceCollectionMutationRequest.cs"
        ).read_text(encoding="utf-8")
        projector = (
            WORKSPACE
            / "chummer-presentation"
            / "Chummer.Presentation"
            / "Overview"
            / "WorkspaceCollectionEditorProjector.cs"
        ).read_text(encoding="utf-8")
        mutation = (
            WORKSPACE
            / "chummer-presentation"
            / "Chummer.Presentation"
            / "Overview"
            / "WorkspaceXmlMutationCatalog.cs"
        ).read_text(encoding="utf-8")
        dialog = (
            WORKSPACE
            / "chummer-presentation"
            / "Chummer.Presentation"
            / "Overview"
            / "DialogCoordinator.cs"
        ).read_text(encoding="utf-8")

        self.assertIn("CharacterPetEditSemanticsResolver", core)
        self.assertIn("IdentityEditable", core)
        self.assertIn("WorkspaceCollectionKind.Pet", projector + mutation)
        self.assertIn('"pets" => new(key, "contacts", WorkspaceCollectionKind.Pet)', projector)
        self.assertIn("IsExpectedContactRecordType", mutation)
        self.assertIn("ResolvePetSemantics", mutation)
        self.assertIn("AddPet", mutation)
        self.assertIn("WorkspaceQuickAddKinds.Pet", dialog)
        self.assertIn("    Pet,", request)
        for marker in (
            "collection-field-",
            "collection-delete-",
            "original.IsEnabled",
            "WorkspacePatchCollectionItemRequest",
        ):
            self.assertIn(marker, phone)
        for marker in (
            "tablet-field-",
            "tablet-inspector-delete",
            "original.IsEnabled",
            "WorkspacePatchCollectionItemRequest",
        ):
            self.assertIn(marker, tablet)
        for marker in (
            "build-action-tab-relationships-pets",
            "tablet-build-action-tab-relationships-pets",
            'f"{prefix}-field-metatype"',
            'f"{prefix}-field-notes"',
            '"petInvalidNameRejected": "pass"',
            '"petEditPersisted": "pass"',
            '"petDeletePersisted": "pass"',
            '"processRestartPetPersistence": "pass"',
        ):
            self.assertIn(marker, e2e)
        self.assertNotIn("XDocument", phone + tablet)
        self.assertNotIn("XPath", phone + tablet)
        self.assertNotIn("<character", phone + tablet)

    def test_linked_chummer5_runners_use_governed_phone_and_tablet_mutations(self) -> None:
        phone = (PROJECT / "Native" / "CollectionEditorPages.cs").read_text(encoding="utf-8")
        tablet = (PROJECT / "Native" / "TabletBuildPage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        staging = (PROJECT / "Platform" / "IAndroidLinkedCharacterFileService.cs").read_text(encoding="utf-8")
        coordinator += (PROJECT / "Native" / "RunnerSessionCoordinator.LinkedCharacters.cs").read_text(encoding="utf-8")
        program = (PROJECT / "MauiProgram.cs").read_text(encoding="utf-8")
        e2e = (REPO / "tests" / "run_api36_editing_e2e.py").read_text(encoding="utf-8")
        state = (
            WORKSPACE
            / "chummer-presentation"
            / "Chummer.Presentation"
            / "Overview"
            / "WorkspaceCollectionEditorState.cs"
        ).read_text(encoding="utf-8")
        request = (
            WORKSPACE
            / "chummer-presentation"
            / "Chummer.Presentation"
            / "Overview"
            / "WorkspaceCollectionMutationRequest.cs"
        ).read_text(encoding="utf-8")
        mutation = (
            WORKSPACE
            / "chummer-presentation"
            / "Chummer.Presentation"
            / "Overview"
            / "WorkspaceXmlMutationCatalog.cs"
        ).read_text(encoding="utf-8")

        self.assertIn("WorkspaceLinkedCharacterState", state)
        self.assertIn("WorkspaceSetLinkedCharacterRequest", request + mutation + coordinator)
        self.assertIn("WorkspaceRemoveLinkedCharacterRequest", request + mutation + coordinator)
        self.assertIn("ICharacterLinkedDocumentCodec", staging)
        self.assertIn('DirectoryName = "linked-characters"', staging)
        self.assertIn("SHA256.HashData(selected.Content)", staging)
        self.assertIn("File.Move(temporaryPath, finalPath, overwrite: false)", staging)
        self.assertIn("Guid.NewGuid():N", staging)
        self.assertIn("CryptographicOperations.ZeroMemory(selected.Content)", staging)
        self.assertIn("BuildTargetPrefix(target)", staging)
        self.assertIn("AddSingleton<IAndroidLinkedCharacterFileService, AndroidLinkedCharacterFileService>", program)
        self.assertIn("_linkedCharacters.StageAsync", coordinator)
        self.assertIn("_linkedCharacters.DeleteOwnedAsync", coordinator)
        for marker in (
            "collection-linked-status-",
            "collection-linked-attach-",
            "collection-linked-remove-",
        ):
            self.assertIn(marker, phone)
        for marker in (
            "tablet-linked-status",
            "tablet-linked-attach",
            "tablet-linked-remove",
        ):
            self.assertIn(marker, tablet)
        for marker in (
            '"/sdcard/Download/linked-runner-e2e.chum5"',
            '"/sdcard/Download/invalid-linked-runner-e2e.chum5"',
            "assert_linked_identity",
            "assert_link_persisted_then_remove",
            '"linkedRunnerInvalidDocumentRejected": "pass"',
            '"contactLinkedRunnerAttachPersisted": "pass"',
            '"contactLinkedRunnerRemoveRestoredIdentity": "pass"',
            '"petLinkedRunnerAttachPersisted": "pass"',
            '"petLinkedRunnerRemoveRestoredIdentity": "pass"',
        ):
            self.assertIn(marker, e2e)

        for marker in (
            '"/sdcard/Download/career-condition-monitor-e2e.chum5"',
            'if args.journey in {"condition-monitor", "contact-pet"}:',
            'select_android_document(device, fixture_name)',
            '"careerRunnerImport": "pass"',
            '"inputFixtureSha256": condition_runner_sha256',
        ):
            self.assertIn(marker, e2e)
        self.assertNotIn("XDocument", phone + tablet + coordinator + staging)
        self.assertNotIn("XPath", phone + tablet + coordinator + staging)

    def test_tablet_uses_explicit_large_screen_shell_and_persistent_editing_panes(self) -> None:
        shell = (PROJECT / "MainShell.cs").read_text(encoding="utf-8")
        policy = (PROJECT / "Native" / "TabletLayoutPolicy.cs").read_text(encoding="utf-8")
        tablet = (PROJECT / "Native" / "TabletBuildPage.cs").read_text(encoding="utf-8")
        program = (PROJECT / "MauiProgram.cs").read_text(encoding="utf-8")
        e2e = (REPO / "tests" / "run_api36_editing_e2e.py").read_text(encoding="utf-8")

        self.assertIn("ExpandedWidthDip = 840d", policy)
        self.assertIn("idiom == DeviceIdiom.Tablet || widthDip >= ExpandedWidthDip", policy)
        self.assertIn("TabletLayoutPolicy.UseTabletComposition", shell)
        self.assertIn("BuildTabletShell", shell)
        self.assertIn("FlyoutBehavior.Flyout", shell)
        self.assertIn("CreateTabletDestination<TabletBuildPage>", shell)
        self.assertIn("AddTransient<TabletBuildPage>", program)
        for automation_id in (
            "tablet-build-layout",
            "tablet-build-navigation-pane",
            "tablet-build-collection-pane",
            "tablet-build-inspector-pane",
            "tablet-inspector-save",
            "tablet-inspector-delete",
            "tablet-origin-dossier",
            "tablet-attribute-",
            "tablet-attribute-base-",
            "tablet-attribute-karma-",
            "tablet-attribute-save-",
            "tablet-attribute-improve-",
            "tablet-attribute-burn-edge",
            "tablet-condition-track-",
            "tablet-condition-filled-",
            "tablet-condition-save-",
            "tablet-condition-clear-",
            "tablet-vehicle-physical-damage",
            "tablet-vehicle-matrix-damage",
            "tablet-gear-matrix-damage",
            "tablet-armor-matrix-damage",
            "tablet-weapon-matrix-damage",
            "tablet-cyberware-matrix-damage",
            "tablet-contact-connection",
            "tablet-contact-loyalty",
        ):
            self.assertIn(automation_id, tablet)
        self.assertIn("SizeChanged", tablet)
        self.assertIn("_selectedTarget", tablet)
        self.assertIn("_selectedAttributeName", tablet)
        self.assertIn("AttributeWorkbenchProjector.BuildRows", tablet)
        self.assertIn("AttributeEditRequest", tablet)
        self.assertIn("WorkspacePatchCollectionItemRequest", tablet)
        self.assertIn("WorkspaceMoveCollectionItemRequest", tablet)
        self.assertIn("WorkspaceDeleteCollectionItemRequest", tablet)
        self.assertIn("SectionQuickActionCatalog.ForSection", tablet)
        self.assertIn("Coordinator.HandleUiControlAsync(action.ControlId)", tablet)
        self.assertNotIn("Coordinator.ExecuteCommandAsync(action.ControlId)", tablet)
        self.assertNotIn("WebView", tablet)
        self.assertNotIn("XDocument", tablet)
        for automation_id in (
            "tablet-build-tab-tab-attributes",
            "tablet-attribute-bod",
            "tablet-attribute-improve-bod",
        ):
            self.assertIn(automation_id, e2e)
        self.assertIn('"careerAttributeImprovePersisted": "pass"', e2e)
        self.assertNotIn("not_covered", e2e)

    def test_editing_parity_matrix_is_explicit_and_fail_closed(self) -> None:
        parity = self.registry["editing_parity"]
        surfaces = parity["surfaces"]
        control_inventory = parity["control_inventory"]
        profiles = self.registry["ui_profiles"]
        self.assertIn("Every value that Chummer5 allows", parity["goal"])
        self.assertIn("API 36 emulator persistence journey", parity["completion_rule"])
        self.assertEqual("deep_native_navigation", profiles["phone"]["composition"])
        self.assertEqual("adaptive_master_detail_multi_pane", profiles["tablet"]["composition"])
        self.assertEqual("implemented_pending_emulator", surfaces["attributes"]["status"])
        self.assertEqual("implemented_pending_emulator", surfaces["origin_dossier"]["status"])
        self.assertGreaterEqual(len(surfaces), 20)
        allowed = set(parity["status_legend"])
        self.assertTrue(all(surface["status"] in allowed for surface in surfaces.values()))
        self.assertTrue(all(surface["phone_status"] in allowed for surface in surfaces.values()))
        self.assertTrue(all(surface["tablet_status"] in allowed for surface in surfaces.values()))
        self.assertTrue(any(surface["status"] == "missing" for surface in surfaces.values()))
        self.assertTrue(any(surface["status"] == "partial_create_only" for surface in surfaces.values()))
        self.assertTrue(any(surface["tablet_status"] == "missing" for surface in surfaces.values()))
        self.assertEqual(
            "chummer.android.chummer5-editability-inventory/v1",
            control_inventory["schema"],
        )
        self.assertEqual(
            "chummer-android/docs/ANDROID_CHUMMER5_EDITABILITY_INVENTORY.generated.json",
            control_inventory["artifact"],
        )
        self.assertEqual(
            "materialized_incomplete_fail_closed",
            control_inventory["status"],
        )

        inventory = json.loads(EDITABILITY_INVENTORY.read_text(encoding="utf-8"))
        rows = inventory["rows"]
        self.assertEqual(control_inventory["schema"], inventory["schema"])
        self.assertEqual("incomplete_fail_closed", inventory["status"])
        self.assertFalse(inventory["completionProven"])
        self.assertEqual(len(rows), inventory["summary"]["rowCount"])
        self.assertGreater(len(rows), 1000)
        self.assertEqual(len(rows), len({row["id"] for row in rows}))
        self.assertEqual(0, inventory["summary"]["reviewRequiredCount"])
        self.assertEqual(len(rows), inventory["summary"]["legacyReviewCompleteCount"])
        self.assertGreater(inventory["summary"]["reviewedNonMutatingCount"], 0)
        self.assertEqual(0, inventory["summary"]["unclassifiedCount"])
        self.assertEqual(
            inventory["summary"]["reviewedNonMutatingCount"],
            inventory["summary"]["completionProvenCount"],
        )
        required_fields = set(inventory["requiredRowFields"])
        for row in rows:
            self.assertTrue(required_fields.issubset(row))
            self.assertTrue(row["legacyReviewComplete"])
            self.assertTrue(row["legacy"]["dispositionEvidence"])
            if row["completionProven"]:
                self.assertIn(
                    row["overallStatus"],
                    {"complete", "not_applicable_non_mutating"},
                )
            if not row["editParityRequired"]:
                self.assertTrue(row["completionProven"])
                self.assertEqual("not_applicable_non_mutating", row["overallStatus"])
            self.assertIn(row["mutationFamily"], surfaces)
            self.assertFalse(Path(row["legacy"]["sourcePath"]).is_absolute())

        product_spec = (DESIGN / "products" / "chummer" / "ANDROID_APP_PRODUCT_SPEC.md").read_text(
            encoding="utf-8"
        )
        normalized_spec = " ".join(product_spec.split())
        self.assertIn("### Phone composition", product_spec)
        self.assertIn("### Tablet composition", product_spec)
        self.assertIn("### Shared capability contract", product_spec)
        self.assertIn("A larger screen capture of the phone stack does not count", normalized_spec)
        self.assertIn("purpose-designed tablet surface", normalized_spec)

    def test_android_copy_is_short_and_human(self) -> None:
        account = (PROJECT / "Platform" / "AndroidAccountLinkService.cs").read_text(encoding="utf-8")
        ui_source = account + "".join(
            path.read_text(encoding="utf-8") for path in (PROJECT / "Native").glob("*.cs")
        )
        rendered_copy = "\n".join(re.findall(r'"([^"\\]*(?:\\.[^"\\]*)*)"', ui_source))
        for phrase in (
            "Runner desk",
            "Campaign command",
            "GM command",
            "Organizer desk",
            "Finish the handoff",
            "protected device identity",
            "incomplete grant",
            "new runner workflow",
        ):
            self.assertNotIn(phrase, rendered_copy)
        self.assertNotIn("workbench", rendered_copy.lower())
        self.assertIn("Your runners", rendered_copy)
        self.assertIn("Online runners", rendered_copy)
        self.assertIn("All actions", rendered_copy)

    def test_android_replaces_shared_layout_radios_with_a_compact_combobox(self) -> None:
        dialog = (PROJECT / "Native" / "NativeDialogPage.cs").read_text(encoding="utf-8")
        play = (PROJECT / "Native" / "PlayPage.cs").read_text(encoding="utf-8")
        campaign = (PROJECT / "Native" / "CampaignPage.cs").read_text(encoding="utf-8")
        self.assertIn(
            'string.Equals(field.InputType, "select", StringComparison.OrdinalIgnoreCase)',
            dialog,
        )
        self.assertIn("field.Options ?? []", dialog)
        self.assertIn("Picker picker", dialog)
        self.assertIn("Picker groups", play)
        self.assertIn("Picker picker", campaign)
        self.assertNotIn("RadioButton", dialog + play + campaign)

    def test_android_dynamic_dialog_fields_rerender_and_build_reads_metavariant(self) -> None:
        dialog = (PROJECT / "Native" / "NativeDialogPage.cs").read_text(encoding="utf-8")
        build = (PROJECT / "Native" / "BuildPage.cs").read_text(encoding="utf-8")
        update = dialog[dialog.index("private Task UpdateFieldAsync") :]
        self.assertIn("await _coordinator.UpdateDialogFieldAsync(binding.FieldId, value)", update)
        self.assertIn("DesktopDialogState? previous = _coordinator.State.ActiveDialog", update)
        self.assertIn("DesktopDialogState? next = _coordinator.State.ActiveDialog", update)
        self.assertIn("RequiresStructuralRerender(previous, next, binding.FieldId)", update)
        self.assertIn("!FieldShapeMatches(previousField, nextField)", update)
        self.assertIn("!previous.Actions.SequenceEqual(next.Actions)", update)
        self.assertIn("Render(next)", update)
        self.assertIn('NativeTheme.Metric(PhoneStrings.Get("RunnerMetavariant", "Metavariant")', build)
        self.assertIn("Coordinator.State.Profile?.Metavariant", build)

    def test_android_handoffs_use_canonical_public_routes(self) -> None:
        routes = (PROJECT / "Platform" / "ChummerWebRoutes.cs").read_text(encoding="utf-8")
        campaign = (PROJECT / "Native" / "CampaignPage.cs").read_text(encoding="utf-8")
        public_controller = (
            RUN_SERVICES / "Chummer.Run.Api" / "Controllers" / "PublicLandingController.cs"
        ).read_text(encoding="utf-8")
        self.assertIn('AccountAccess = "/account/access"', routes)
        self.assertNotIn("/account/devices", routes + campaign)
        for route in ("/gm", "/organizers", "/play", "/account/delete"):
            self.assertIn(route, public_controller)
        self.assertIn("CreateGroupInviteAsync", campaign)
        self.assertIn("Clipboard.Default.SetTextAsync", campaign)

    def test_play_and_groups_stay_inside_the_android_app(self) -> None:
        play = (PROJECT / "Native" / "PlayPage.cs").read_text(encoding="utf-8")
        campaign = (PROJECT / "Native" / "CampaignPage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        service = (PROJECT / "Platform" / "AndroidAccountLinkService.cs").read_text(encoding="utf-8")
        project = (PROJECT / "Chummer.Android.csproj").read_text(encoding="utf-8")
        activity = (PROJECT / "Platforms" / "Android" / "MainActivity.cs").read_text(encoding="utf-8")

        self.assertIn("RollDice", play)
        self.assertIn("SetDamage", play)
        self.assertIn("SetPlayNotes", play)
        self.assertIn("SelectedGroup", play + coordinator)
        self.assertIn("CreateGroupAsync", campaign)
        self.assertIn("UpdateGroupAsync", campaign)
        self.assertIn("CreateGroupInviteAsync", campaign)
        self.assertIn('"/api/v2/android/linked/groups"', service)
        self.assertNotIn("WebView", play + campaign + coordinator + project)
        self.assertNotIn("IAndroidPlayHostService", activity)

    def test_chronicle_studio_is_native_and_preserves_approval_boundaries(self) -> None:
        campaign = (PROJECT / "Native" / "CampaignPage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        service = (PROJECT / "Platform" / "AndroidAccountLinkService.cs").read_text(encoding="utf-8")
        controller = (
            RUN_SERVICES
            / "Chummer.Run.Api"
            / "Controllers"
            / "AndroidLinkedCampaignController.cs"
        ).read_text(encoding="utf-8")

        self.assertIn("ChronicleEditorPage", campaign)
        self.assertIn("Picker(BookLabels", campaign)
        self.assertIn('"Approve source"', campaign)
        self.assertIn('"Approve source upload"', campaign)
        self.assertIn('"Approve generation"', campaign)
        self.assertIn('"Approve reviewed outline"', campaign)
        self.assertIn('"Add finished export"', campaign)
        self.assertIn('"Approve publication"', campaign)
        self.assertIn('"Approve external sharing"', campaign)
        self.assertIn('"Save operator handoff"', campaign)
        self.assertIn('"Finished books shared with this group."', campaign)
        self.assertIn("else if (!string.IsNullOrWhiteSpace(selected.ExportFormat))", campaign)
        self.assertIn("SpoilerReviewConfirmed", campaign + service + controller)
        self.assertIn("UploadApprovedAtUtc", service + controller)
        self.assertNotIn('"approve_handoff"', campaign + controller)
        self.assertIn("SaveChroniclePacketAsync", coordinator)
        self.assertIn("SaveChronicleHandoffAsync", coordinator)
        self.assertIn("DownloadChronicleHandoffAsync", service)
        self.assertIn("AdvanceChronicleAsync", coordinator)
        self.assertIn("/chronicles/create", service)
        self.assertIn("/handoff", service)
        self.assertIn("/chronicles/{chronicleProjectId}/actions", controller)
        self.assertIn("CryptographicOperations.ZeroMemory(packet)", controller)
        self.assertIn("GetChronicleOperatorHandoff", controller)
        self.assertIn("CryptographicOperations.ZeroMemory(handoff)", controller)
        self.assertNotIn("WebView", campaign + coordinator + service)

    def test_runner_output_is_routed_to_native_android(self) -> None:
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        system_service = (PROJECT / "Platforms" / "Android" / "AndroidSystemService.cs").read_text(encoding="utf-8")
        self.assertIn("PendingDownload", coordinator)
        self.assertIn("PendingExport", coordinator)
        self.assertIn("PendingPrint", coordinator)
        self.assertIn("SaveAsAsync", coordinator)
        self.assertIn("PrintPdfAsync", coordinator)
        self.assertIn("PdfFilePrintDocumentAdapter", system_service)
        self.assertIn("PrintManager", system_service)
        self.assertNotIn("PrintCurrentViewAsync", system_service)

    def test_web_shell_is_not_built_into_the_android_app(self) -> None:
        project = (PROJECT / "Chummer.Android.csproj").read_text(encoding="utf-8")
        program = (PROJECT / "MauiProgram.cs").read_text(encoding="utf-8")
        self.assertIn('<Content Remove="wwwroot/**" />', project)
        self.assertNotIn("BlazorWebView", project + program)
        self.assertNotIn("AddMauiBlazorWebView", program)
        self.assertNotIn("IWorkbenchCoachApiClient", program)

    def test_android_document_picker_imports_into_shared_presenter(self) -> None:
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        service = (PROJECT / "Platforms" / "Android" / "AndroidDocumentService.cs").read_text(encoding="utf-8")
        self.assertIn("_documents.OpenAsync", coordinator)
        self.assertIn("_presenter.ImportAsync", coordinator)
        self.assertIn("WorkspaceImportDocument.FromUtf8Bytes", coordinator)
        self.assertIn("OpenInputStream", service)
        self.assertIn("MaxDocumentBytes", service)
        self.assertIn("CryptographicOperations.ZeroMemory", service)

    def test_android_shell_has_direct_new_runner_and_durable_feedback(self) -> None:
        home = (PROJECT / "Native" / "HomePage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        self.assertIn("Coordinator.CreateRunnerAsync()", home)
        self.assertIn('ExecuteCommandAsync("new_character"', coordinator)
        self.assertIn('Preferences.Default.Set(SelectedGroupPreferenceKey', coordinator)
        self.assertIn('Opened {document.DisplayName}', coordinator)

    def test_android_shell_accessibility_and_output_copy_are_polished(self) -> None:
        theme = (PROJECT / "Native" / "NativeTheme.cs").read_text(encoding="utf-8")
        more = (PROJECT / "Native" / "MorePage.cs").read_text(encoding="utf-8")
        dialog = (PROJECT / "Native" / "NativeDialogPage.cs").read_text(encoding="utf-8")
        self.assertIn("HeightRequest = 50", theme)
        self.assertIn("LineBreakMode.WordWrap", theme)
        self.assertIn(
            'NativeTheme.SecondaryButton(PhoneStrings.Get("Print", "Print"))',
            more,
        )
        self.assertIn('Text = PhoneStrings.Get("Close", "Close")', dialog)
        self.assertNotIn("Print current view", more + dialog)

    def test_android_uses_native_maui_pages_over_shared_presenters(self) -> None:
        android_project = (PROJECT / "Chummer.Android.csproj").read_text(encoding="utf-8")
        program = (PROJECT / "MauiProgram.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        self.assertIn('Project Sdk="Microsoft.NET.Sdk"', android_project)
        self.assertNotIn("Chummer.Blazor.Mobile.csproj", android_project)
        self.assertIn("AddSingleton<ICharacterOverviewPresenter", program)
        self.assertIn("AddSingleton<RunnerSessionCoordinator>", program)
        self.assertIn("ICharacterOverviewPresenter presenter", coordinator)
        self.assertIn("IShellSurfaceResolver surfaceResolver", coordinator)

    def test_linked_http_transport_is_registered_after_local_runtime(self) -> None:
        program = (PROJECT / "MauiProgram.cs").read_text(encoding="utf-8")
        transport_registration = program.index("AndroidAccountLinkHttpTransport.CreateDefault")
        account_registration = program.index("AddSingleton<IAndroidAccountLinkService")
        self.assertLess(transport_registration, account_registration)

    def test_no_signing_secret_or_broad_provider_file_is_tracked(self) -> None:
        forbidden_suffixes = {".jks", ".keystore", ".p12"}
        for path in REPO.rglob("*"):
            if path.is_file():
                self.assertNotIn(path.suffix.lower(), forbidden_suffixes)
                self.assertNotEqual(path.name, "google-services.json")

    def test_release_automation_is_fail_closed(self) -> None:
        build = (REPO / "scripts" / "build-release.sh").read_text(encoding="utf-8")
        prepare = (REPO / "scripts" / "prepare-release-inputs.sh").read_text(encoding="utf-8")
        restore_routing = (REPO / "eng" / "ReleaseRestoreRouting.props").read_text(
            encoding="utf-8"
        )
        debug_build = (REPO / "scripts" / "build-debug.sh").read_text(encoding="utf-8")
        source_graph = (REPO / "scripts" / "verify_release_source_graph.py").read_text(encoding="utf-8")
        two_green_verifier = (
            REPO / "scripts" / "verify_api36_two_green_release_eligibility.py"
        ).read_text(encoding="utf-8")
        two_green_signer = (
            REPO / "scripts" / "sign_api36_two_green_release_approval.py"
        ).read_text(encoding="utf-8")
        publication_materializer = (
            REPO / "scripts" / "materialize_next_play_internal_publication_receipt.py"
        ).read_text(encoding="utf-8")
        release_approver_public_key = (
            REPO
            / "eng"
            / "trusted-release-approvers"
            / "local-release-builder-2026.public.pem"
        ).read_bytes()
        bootstrap = (REPO / "scripts" / "bootstrap-build-environment.sh").read_text(encoding="utf-8")
        provision = (REPO / "scripts" / "provision-upload-key.sh").read_text(encoding="utf-8")
        recovery = (REPO / "scripts" / "import-signing-recovery.py").read_text(encoding="utf-8")
        validate = (REPO / "scripts" / "validate-aab.sh").read_text(encoding="utf-8")
        inspect = (REPO / "scripts" / "inspect_aab.py").read_text(encoding="utf-8")
        version_reader = (REPO / "scripts" / "read_android_version.py").read_text(encoding="utf-8")
        self.assertIn("set -euo pipefail", build)
        self.assertIn("umask 077", build)
        self.assertIn("set -euo pipefail", debug_build)
        self.assertIn('runtime_identifier="${CHUMMER_ANDROID_RUNTIME_ID:-android-arm64}"', debug_build)
        self.assertIn('android-arm64|android-x64', debug_build)
        self.assertIn('-p:ChummerAndroidRuntimeIdentifier="$runtime_identifier"', debug_build)
        self.assertIn('restore "$solution_path" \\\n  --disable-parallel', debug_build)
        self.assertIn('restore "$solution_path" \\\n  --disable-parallel', bootstrap)
        self.assertIn('-p:ChummerDesktopRuntimeIdentifiers=', debug_build)
        self.assertNotIn('--runtime "$runtime_identifier"', debug_build)
        self.assertIn('--no-restore', debug_build)
        self.assertIn('compile_check_path=', debug_build)
        self.assertIn("ChummerUseLocalCompatibilityTree=true", debug_build)
        self.assertIn("AndroidSigningKeyStore", build)
        self.assertIn("verify_release_source_graph.py", build)
        self.assertIn("ChummerUseLocalCompatibilityTree=false", build)
        self.assertIn("ChummerUseLockedOwnerContractPackages=true", build)
        self.assertIn("materialize_release_package_authority.py", build)
        self.assertIn("CHUMMER_CURRENT_UI_PACKAGE_AUTHORITY_RECEIPT", build)
        self.assertIn("CHUMMER_INTERNAL_PHONE_BETA_PACKAGE_FEED", build)
        self.assertIn("--authority-root", build)
        self.assertIn("locked-restore-assets-package-root-drift", build)
        self.assertIn(".packageFolders | keys | length == 1 and\n", build)
        self.assertNotIn(".packageFolders | keys | length == 1 and \\\n", build)
        self.assertIn("seal_release_restore_consumption.py", build)
        self.assertIn("locked-restore-consumption-pre-publish", build)
        self.assertIn("locked-restore-consumption-post-publish", build)
        self.assertIn('release_attempt_id="$(basename -- "$release_tmp")"', build)
        self.assertIn(
            'restore_drift_diagnostic="$release_input_root/$release_attempt_id.restore-drift.json"',
            build,
        )
        self.assertIn("restore-drift-diagnostic-already-exists", build)
        self.assertIn('--drift-diagnostic "$restore_drift_diagnostic"', build)
        self.assertIn('NUGET_PACKAGES="$isolated_packages"', build)
        self.assertIn("release-workspace-stale-bin-obj", build)
        self.assertIn("--routed-lock-root", build)
        self.assertIn("ChummerReleaseLockRoot", build)
        self.assertIn("Chummer.Desktop.Runtime.packages.lock.json", build)
        self.assertIn("Chummer.Presentation.packages.lock.json", build)
        self.assertIn("--no-restore", build)
        self.assertIn("-m:1", build)
        self.assertIn("--disable-build-servers", build)
        self.assertIn("UseSharedCompilation=false", build)
        self.assertIn("BuildInParallel=false", build)
        self.assertIn("DOTNET_CLI_USE_MSBUILD_SERVER=0", build)
        self.assertIn("MSBUILDDISABLENODEREUSE=1", build)
        self.assertIn('-p:AndroidSdkDirectory="$AndroidSdkDirectory"', build)
        self.assertIn('-p:JavaSdkDirectory="$JavaSdkDirectory"', build)
        self.assertIn('--output "$staged_publish_dir"', build)
        self.assertIn('-p:PublishDir="$staged_publish_dir/"', build)
        self.assertIn('mkdir -m 0700 -- "$staged_publish_dir"', build)
        self.assertIn("verify_release_publish_output.py", build)
        self.assertIn("--require-empty", build)
        self.assertIn("--resolve-exact-unsigned-aab", build)
        self.assertNotIn('publish_dir="$repo_dir/src/Chummer.Android/bin', build)
        self.assertIn("versioned-output-already-exists", build)
        self.assertIn('output_aab="$artifact_dir/chummer-android-$version_name-unsigned.aab"', build)
        self.assertIn(
            'output_graph="$artifact_dir/chummer-android-$version_name-source-graph.json"',
            build,
        )
        self.assertIn("sign_android_release_build_attestation.py", build)
        self.assertIn("prepare-external-signer", build)
        self.assertIn("unsigned-external-signer-handoff", build)
        self.assertNotIn("capture_authentication_key", build)
        self.assertIn("descriptor-held inputs", build)
        self.assertIn("--verify-existing", build)
        self.assertIn("bundletool-digest-mismatch", build)
        self.assertIn("upload-certificate-pin-mismatch", build)
        self.assertIn("external-signer-required-readable-signing-input-rejected", build)
        self.assertIn("-p:AndroidKeyStore=false", build)
        self.assertNotIn("signing-keystore-certificate-mismatch", build)
        self.assertIn("preflight_native_android_toolchain.py", build)
        self.assertIn("CHUMMER_ANDROID_RELEASE_TOOLCHAIN_AUTHORITY", build)
        self.assertIn("verify-toolchain", build)
        self.assertIn("caller-dotnet-differs-from-trusted-toolchain", build)
        self.assertNotIn("CHUMMER_ANDROID_PUBLISH_DIR", build)
        self.assertIn('"chummer.android.release-source-graph/v3"', source_graph)
        self.assertIn('"releaseIdentity"', source_graph)
        self.assertIn("ownerPackagePins", source_graph)
        self.assertIn("local_review_required", source_graph)
        self.assertIn("CHUMMER_ANDROID_EXPECTED_VERSION_NAME", build)
        self.assertIn("CHUMMER_ANDROID_EXPECTED_VERSION_CODE", build)
        self.assertIn("release-version-intent-missing", build)
        self.assertIn("release-version-intent-invalid", build)
        self.assertNotIn("preview10-version-contract-drift", build)
        self.assertGreaterEqual(build.count('--expected-version-name "$version_name"'), 2)
        self.assertGreaterEqual(build.count('--expected-version-code "$version_code"'), 2)
        self.assertIn('-p:ApplicationDisplayVersion="$version_name"', build)
        self.assertIn('-p:ApplicationVersion="$version_code"', build)
        self.assertIn("--package-authority", build)
        self.assertIn("CHUMMER_ANDROID_RELEASE_PACKAGE_AUTHORITY", build)
        self.assertIn("CHUMMER_ANDROID_TWO_GREEN_ELIGIBILITY_RECEIPT", build)
        self.assertIn("CHUMMER_ANDROID_TWO_GREEN_RELEASE_APPROVAL", build)
        self.assertNotIn("CHUMMER_ANDROID_TWO_GREEN_ELIGIBILITY_SHA256", build)
        self.assertIn("--approval", build)
        self.assertGreaterEqual(
            build.count("verify_api36_two_green_release_eligibility.py"), 3
        )
        self.assertIn('|| fail "two-green-pre-build-binding-invalid"', build)
        self.assertIn("set -euo pipefail", prepare)
        self.assertIn("umask 077", prepare)
        self.assertIn("release-input-directory-inside-workspace", prepare)
        self.assertIn("--locked-mode", prepare)
        self.assertNotIn("--force-evaluate", prepare)
        self.assertNotIn("--force-evaluate", build)
        self.assertIn("--no-http-cache", prepare)
        self.assertIn("ChummerUseLocalCompatibilityTree=false", prepare)
        self.assertIn("ChummerUseLockedOwnerContractPackages=true", prepare)
        self.assertIn("materialize_release_package_authority.py", prepare)
        self.assertIn("CHUMMER_ANDROID_TWO_GREEN_ELIGIBILITY_RECEIPT", prepare)
        self.assertIn("CHUMMER_ANDROID_TWO_GREEN_RELEASE_APPROVAL", prepare)
        self.assertIn("CHUMMER_ANDROID_RELEASE_TOOLCHAIN_AUTHORITY", prepare)
        self.assertNotIn("CHUMMER_ANDROID_TWO_GREEN_ELIGIBILITY_SHA256", prepare)
        self.assertIn("--approval", prepare)
        self.assertIn("chummer.android.two-green-release-approval/v1", two_green_verifier)
        self.assertIn("pkeyutl", two_green_verifier)
        self.assertIn("pkeyutl", two_green_signer)
        self.assertIn("--github-token-file", two_green_signer)
        self.assertNotIn("--provenance-replay", two_green_signer)
        self.assertIn("publicationAuthorized\": False", two_green_signer)
        self.assertNotIn("--expected-receipt-sha256", two_green_verifier)
        self.assertNotIn("--expected-source-graph-sha256", publication_materializer)
        self.assertNotIn("--expected-aab-sha256", publication_materializer)
        self.assertIn("--build-attestation", publication_materializer)
        self.assertIn("--build-sidecar", publication_materializer)
        self.assertIn("--two-green-approval", publication_materializer)
        self.assertIn(
            hashlib.sha256(release_approver_public_key).hexdigest(),
            two_green_verifier,
        )
        self.assertIn(b"BEGIN PUBLIC KEY", release_approver_public_key)
        self.assertNotIn(b"PRIVATE KEY", release_approver_public_key)
        self.assertGreaterEqual(
            prepare.count("verify_api36_two_green_release_eligibility.py"), 2
        )
        self.assertIn("two-green-release-input-binding-invalid", prepare)
        self.assertIn("two_green_receipt_sha256=%s", build)
        self.assertIn("google_play_upload_authorized=false", build)
        self.assertIn("--verify-existing", prepare)
        self.assertIn("release-input-directory-not-empty", prepare)
        environment_handoff = prepare[prepare.index("{\n  printf 'export CHUMMER_ANDROID_RELEASE_PACKAGE_AUTHORITY") :]
        self.assertNotIn("export CHUMMER_ANDROID_TWO_GREEN_ELIGIBILITY_RECEIPT", environment_handoff)
        self.assertNotIn("export CHUMMER_ANDROID_TWO_GREEN_RELEASE_APPROVAL", environment_handoff)
        self.assertIn("prepare-external-signer", build)
        self.assertIn("publication_authorized=false", prepare)
        self.assertIn("ChummerReleaseIntermediateRoot", prepare)
        self.assertIn("ChummerReleaseLockRoot", prepare)
        self.assertIn("--assets-root", prepare)
        self.assertIn("$(MSBuildProjectName).packages.lock.json", restore_routing)
        self.assertIn("$(MSBuildProjectName)/", restore_routing)
        self.assertNotIn("google play", prepare.lower())
        self.assertIn('"google_play_upload"', source_graph)
        self.assertIn('"tester_installation"', source_graph)
        self.assertIn('"status", "--porcelain", "--untracked-files=all"', source_graph)
        self.assertIn("release source checkout is dirty", source_graph)
        self.assertIn("CHUMMER_ANDROID_REVISION", source_graph)
        self.assertIn("CHUMMER_PRESENTATION_REVISION", source_graph)
        self.assertIn("CHUMMER_CORE_ENGINE_REVISION", source_graph)
        self.assertIn("CHUMMER_DESIGN_REVISION", source_graph)
        self.assertIn("os.O_EXCL", source_graph)
        self.assertIn("release source repository authority drifted", source_graph)
        self.assertIn("ChummerAndroidSigningStorePass", build)
        self.assertNotIn("-p:AndroidSigningStorePass", build)
        self.assertNotIn('printf "%s" "$ChummerAndroidSigningStorePass"', build)
        self.assertIn("CHUMMER_ANDROID_SIGNING_DIR", provision)
        self.assertIn("must be stored outside the Chummer Android repository", provision)
        self.assertIn("Refusing to replace existing signing material", provision)
        self.assertIn("-storepass:env CHUMMER_PROVISION_STORE_PASSWORD", provision)
        self.assertIn("AndroidSigningKeyStore=", provision)
        self.assertIn("CHUMMER_ANDROID_UPLOAD_CERTIFICATE_PATH=", provision)
        self.assertNotIn("echo ${chummer_store_password}", provision)
        self.assertIn("signing material must be stored outside", recovery)
        self.assertIn("base64.b64decode", recovery)
        self.assertIn("validate=True", recovery)
        self.assertIn("certificate_sha256_fingerprint", recovery)
        self.assertIn("CHUMMER_RECOVERY_STORE_PASSWORD", recovery)
        self.assertNotIn("shell=True", recovery)
        self.assertIn("require_private_regular_file CHUMMER_ANDROID_UPLOAD_CERTIFICATE_PATH", build)
        self.assertIn("verify_android_release_intent.py", build)
        release_intent = (REPO / "scripts" / "verify_android_release_intent.py").read_text(
            encoding="utf-8"
        )
        self.assertIn("read_android_version", release_intent)
        self.assertNotIn('version_name="0.1.0-preview.', build)
        self.assertIn('source_sha256="$(sha256sum "$output_aab"', build)
        self.assertIn('graph_sha256="$(sha256sum "$output_graph"', build)
        self.assertNotIn("--authentication-key", build)
        self.assertIn("descriptor-held inputs", build)
        self.assertIn("CHUMMER_JARSIGNER", build)
        self.assertIn("CHUMMER_BUNDLETOOL_JAR", validate)
        self.assertIn("bundletool validation passed", validate)
        self.assertIn("-verify -certs", validate)
        self.assertIn("AAB signer does not match", validate)
        self.assertIn("ALLOWED_PERMISSIONS", inspect)
        self.assertIn("CHUMMER_EXPECTED_VERSION_NAME", inspect)
        self.assertIn("CHUMMER_EXPECTED_VERSION_CODE", inspect)
        self.assertNotIn("read_project_version", inspect)
        self.assertNotIn('versionName") == "0.1.0-preview.', inspect)
        self.assertIn('native_abis == {"arm64-v8a"}', inspect)
        self.assertIn("ApplicationDisplayVersion", version_reader)
        self.assertIn("ApplicationVersion", version_reader)
        self.assertIn("set -euo pipefail", bootstrap)
        self.assertIn('approval_token="install-android-sdk36-jdk-and-accept-licenses"', bootstrap)
        self.assertIn("CHUMMER_ANDROID_TOOLCHAIN_APPROVAL", bootstrap)
        self.assertIn("CHUMMER_ANDROID_TOOLCHAIN_DIR must be an explicit absolute path", bootstrap)
        self.assertIn("Resolved Android toolchain directory must remain outside", bootstrap)
        self.assertIn("CHUMMER_ANDROID_TOOLCHAIN_REPLACE_ENV=replace", bootstrap)
        self.assertIn("Refusing symlinked Android SDK or Java SDK directory", bootstrap)
        self.assertIn("-t:InstallAndroidDependencies", bootstrap)
        self.assertIn("-p:AcceptAndroidSDKLicenses=True", bootstrap)
        self.assertIn('runtime_identifier="android-arm64"', bootstrap)
        self.assertGreaterEqual(bootstrap.count('-p:ChummerAndroidRuntimeIdentifier="$runtime_identifier"'), 2)
        self.assertGreaterEqual(bootstrap.count('-p:ChummerDesktopRuntimeIdentifiers='), 3)
        self.assertNotIn('--runtime "$runtime_identifier"', bootstrap)
        self.assertIn('compile_check_path=', bootstrap)
        self.assertIn("ChummerUseLocalCompatibilityTree=true", bootstrap)
        self.assertIn("-p:AndroidSdkDirectory", bootstrap)
        self.assertIn("-p:JavaSdkDirectory", bootstrap)
        self.assertIn('chmod 0600 "$environment_temp"', bootstrap)
        self.assertNotIn("AcceptAndroidSDKLicenses=True", build)

    def test_release_suite_and_its_subprocesses_receive_no_signing_environment(self) -> None:
        signing_variables = (
            "AndroidSigningKeyStore",
            "ChummerAndroidSigningStorePass",
            "ChummerAndroidSigningKeyPass",
            "ChummerAndroidSigningKeyAlias",
            "CHUMMER_ANDROID_UPLOAD_CERTIFICATE_PATH",
            "CHUMMER_ANDROID_PREFLIGHT_STORE_PASSWORD",
            "CHUMMER_ANDROID_SIGNING_DIR",
            "CHUMMER_PROVISION_STORE_PASSWORD",
            "CHUMMER_RECOVERY_STORE_PASSWORD",
            "CHUMMER_ANDROID_TWO_GREEN_ELIGIBILITY_RECEIPT",
            "CHUMMER_ANDROID_TWO_GREEN_RELEASE_APPROVAL",
        )
        build = (REPO / "scripts" / "build-release.sh").read_text(encoding="utf-8")
        deexport_boundary = build.index("for release_secret_variable in")
        repo_boundary = build.index('repo_dir="${CHUMMER_RELEASE_REPO_ROOT:-')
        self.assertLess(deexport_boundary, repo_boundary)
        self.assertIn(
            'unset "$release_secret_variable"',
            build[:repo_boundary],
        )
        for variable in signing_variables:
            self.assertIn(variable, build[:repo_boundary])
        self.assertNotIn("release_test_environment", build)
        self.assertIn("/usr/bin/env -i", build)
        self.assertNotIn("require_private_regular_file AndroidSigningKeyStore", build)
        self.assertNotIn("require_secret_variable ChummerAndroidSigningStorePass", build)
        self.assertNotIn("require_secret_variable ChummerAndroidSigningKeyPass", build)
        self.assertNotIn("require_secret_variable ChummerAndroidSigningKeyAlias", build)
        pre_publish_verify = build.index('|| fail "locked-restore-consumption-pre-publish"')
        pre_publish_verify_start = build.rfind("python3 ", 0, pre_publish_verify)
        signing_rejection = build.index(
            "external-signer-required-readable-signing-input-rejected"
        )
        self.assertGreater(pre_publish_verify_start, signing_rejection)
        publish_boundary = build.index('"$dotnet_command" publish')
        self.assertLess(pre_publish_verify_start, publish_boundary)
        self.assertIn("-p:AndroidKeyStore=false", build[publish_boundary:])
        self.assertIn("prepare-external-signer", build[publish_boundary:])
        self.assertIn("signing_authorized=false", build[publish_boundary:])

        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary).resolve()
            child_environment = root / "child.env"
            clean_exec_start = build.index('release_child_home=""')
            clean_exec_end = build.index("\n# Every child starts", clean_exec_start)
            probe = root / "clean-env-probe.sh"
            probe.write_text(
                "#!/bin/bash -p\nset -euo pipefail\n"
                + build[clean_exec_start:clean_exec_end]
                + '\nclean_exec /usr/bin/env > "$1"\n',
                encoding="utf-8",
            )
            hostile_environment = dict(os.environ)
            canaries = {
                variable: f"must-not-reach-tests-{index}"
                for index, variable in enumerate(signing_variables, start=1)
            }
            hostile_environment.update(canaries)
            hostile_environment["UNRELATED_CALLER_SECRET"] = "must-not-reach-child"
            hostile_environment["CHUMMER_ANDROID_REVISION"] = "a" * 40
            completed = subprocess.run(
                ["/bin/bash", "-p", str(probe), str(child_environment)],
                check=False,
                capture_output=True,
                env=hostile_environment,
                text=True,
            )
            self.assertEqual(0, completed.returncode, completed.stdout + completed.stderr)
            combined_output = (
                completed.stdout + completed.stderr + child_environment.read_text(encoding="utf-8")
            )
            for canary in canaries.values():
                self.assertNotIn(canary, combined_output)
            self.assertNotIn("must-not-reach-child", combined_output)
            self.assertIn("CHUMMER_ANDROID_REVISION=" + "a" * 40, combined_output)

    def test_release_version_reader_matches_project(self) -> None:
        import importlib.util

        reader_path = REPO / "scripts" / "read_android_version.py"
        spec = importlib.util.spec_from_file_location("android_version_reader", reader_path)
        self.assertIsNotNone(spec)
        self.assertIsNotNone(spec.loader)
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)

        project_xml = ET.parse(PROJECT / "Chummer.Android.csproj")
        self.assertEqual(
            (
                project_xml.findtext("PropertyGroup/ApplicationDisplayVersion"),
                project_xml.findtext("PropertyGroup/ApplicationVersion"),
            ),
            module.read_project_version(PROJECT / "Chummer.Android.csproj"),
        )
        for version_name, version_code in (("0.1.0-preview.12", "12"), ("0.1.0-preview.28", "28")):
            with self.subTest(version=version_code):
                fixture = (
                    "<Project><PropertyGroup>"
                    f"<ApplicationDisplayVersion>{version_name}</ApplicationDisplayVersion>"
                    f"<ApplicationVersion>{version_code}</ApplicationVersion>"
                    "</PropertyGroup></Project>"
                ).encode()
                self.assertEqual((version_name, version_code), module.read_project_version_bytes(fixture))

    def test_store_listing_limits_and_truthful_preview_copy(self) -> None:
        listing = REPO / "play" / "listing" / "en-US"
        title = (listing / "title.txt").read_text(encoding="utf-8").strip()
        short_description = (listing / "short-description.txt").read_text(encoding="utf-8").strip()
        full_description = (listing / "full-description.txt").read_text(encoding="utf-8").strip()
        release_notes = (listing / "release-notes-12.txt").read_text(encoding="utf-8").strip()
        for historical_version in (10, 11):
            self.assertTrue(
                (listing / f"release-notes-{historical_version}.txt").is_file(),
                f"preview.{historical_version} release notes are immutable historical evidence",
            )
        self.assertLessEqual(len(title), 30)
        self.assertLessEqual(len(short_description), 80)
        self.assertLessEqual(len(full_description), 4000)
        self.assertLessEqual(len(release_notes), 500)
        combined = "\n".join((short_description, full_description, release_notes)).lower()
        self.assertNotIn("verified app links", combined)
        self.assertNotIn("queued, synced", combined)

    def test_troll_launcher_uses_transparent_foreground_and_separate_unmasked_background(self) -> None:
        project = ET.parse(PROJECT / "Chummer.Android.csproj")
        icons = project.getroot().findall(".//MauiIcon")
        self.assertEqual(1, len(icons))
        icon = icons[0]
        foreground = PROJECT / icon.attrib["ForegroundFile"]
        self.assertEqual("appiconfg.svg", foreground.name)
        artwork = ET.parse(foreground).getroot()
        svg = "{http://www.w3.org/2000/svg}"
        self.assertEqual(svg + "svg", artwork.tag)
        self.assertEqual("0 0 2048 2048", artwork.attrib["viewBox"])
        self.assertEqual(artwork.attrib["width"], artwork.attrib["height"])
        self.assertEqual(208, len(artwork.findall(svg + "path")))
        self.assertEqual(14, len(artwork.findall(".//" + svg + "linearGradient")))
        self.assertEqual({svg + "defs", svg + "path"}, {shape.tag for shape in artwork})
        self.assertFalse(artwork.findall(".//" + svg + "image"), "keep the user's vector, not a raster replacement")
        self.assertFalse(artwork.findall(".//" + svg + "script"))
        for element in artwork.iter():
            self.assertFalse(any(key.lower().endswith("href") for key in element.attrib), "icon must be self-contained")
        self.assertGreater(float(icon.attrib["ForegroundScale"]), 0)
        self.assertLessEqual(float(icon.attrib["ForegroundScale"]), 0.60)
        background = ET.parse(PROJECT / icon.attrib["Include"]).getroot()
        shapes = list(background)
        self.assertEqual(1, len(shapes), "the old S/hexagon must not remain behind the troll")
        self.assertEqual("{http://www.w3.org/2000/svg}rect", shapes[0].tag)
        self.assertEqual(icon.attrib["Color"], shapes[0].attrib["fill"])
        self.assertNotIn("rx", shapes[0].attrib, "Android owns the adaptive corner mask")

    def test_store_graphics_have_upload_dimensions(self) -> None:
        assets = REPO / "play" / "assets"
        feature = self._png_header(assets / "feature-graphic-1024x500.png")
        icon = self._png_header(assets / "app-icon-512x512.png")
        self.assertEqual((1024, 500), feature[:2])
        self.assertNotIn(feature[2], {4, 6}, "feature graphic must not have alpha")
        self.assertEqual((512, 512), icon[:2])
        self.assertNotIn(icon[2], {4, 6}, "store icon must be opaque; Play supplies its own mask")

        phones = sorted((assets / "screenshots").glob("phone-*.png"))
        tablets = sorted((assets / "screenshots").glob("tablet-*.png"))
        self.assertGreaterEqual(len(phones), 5)
        self.assertGreaterEqual(len(tablets), 4)
        self.assertTrue(
            {
                "phone-01-home.png",
                "phone-02-build.png",
                "phone-03-new-runner.png",
                "phone-04-play.png",
                "phone-05-campaign.png",
            }.issubset({path.name for path in phones})
        )
        self.assertNotIn("phone-04-import.png", {path.name for path in phones})
        self.assertTrue(
            {
                "tablet-01-home.png",
                "tablet-02-build.png",
                "tablet-03-new-runner.png",
                "tablet-04-native-tools.png",
            }.issubset({path.name for path in tablets})
        )
        self.assertTrue(all(self._png_header(path)[:2] == (1080, 2400) for path in phones))
        self.assertTrue(all(self._png_header(path)[:2] == (1440, 2560) for path in tablets))

    def test_android_lifecycle_and_sensitive_print_cleanup_are_explicit(self) -> None:
        activity = (PROJECT / "Platforms" / "Android" / "MainActivity.cs").read_text(encoding="utf-8")
        shell = (PROJECT / "MainShell.cs").read_text(encoding="utf-8")
        print_service = (PROJECT / "Platforms" / "Android" / "AndroidSystemService.cs").read_text(encoding="utf-8")
        broker = (PROJECT / "Platforms" / "Android" / "DocumentIntentBroker.cs").read_text(encoding="utf-8")
        self.assertIn("HandleBackNavigation", activity)
        self.assertIn("RegisterOnBackInvokedCallback", activity)
        self.assertIn("EnableOnBackInvokedCallback = true", activity)
        self.assertIn("navigation?.ModalStack", activity)
        self.assertIn("navigation?.NavigationStack", activity)
        self.assertIn("FlyoutBehavior.Disabled", shell)
        self.assertIn("OnFinish", print_service)
        self.assertIn("File.Delete(_path)", print_service)
        self.assertIn("CryptographicOperations.ZeroMemory(buffer)", print_service)
        self.assertIn("Interlocked.CompareExchange", broker)

    def test_native_compile_gate_owns_platform_dependencies_and_preflight(self) -> None:
        compile_root = (
            REPO
            / "tests"
            / "Chummer.Android.Native.CompileCheck"
        )
        compile_project = (compile_root / "Chummer.Android.Native.CompileCheck.csproj").read_text(
            encoding="utf-8"
        )
        inputs = (compile_root / "NativeCompileInputs.props").read_text(encoding="utf-8")
        stubs = (compile_root / "CompileStubs.cs").read_text(encoding="utf-8")
        self.assertIn('<Import Project="NativeCompileInputs.props" />', compile_project)
        self.assertIn("VerifyNativeCompileGraph", compile_project)
        self.assertIn(
            "../../src/Chummer.Android/Platform/"
            "IAndroidLinkedCharacterFileService.cs",
            inputs,
        )
        self.assertIn("IAndroidImageDocumentService.cs", inputs)
        self.assertIn("PhoneShellRoutes.cs", inputs)
        self.assertIn(
            "class AndroidImageDocumentService : IAndroidImageDocumentService",
            stubs,
        )

    def test_phone_gear_quantity_lifecycle_is_stable_revision_bound_and_career_exact(self) -> None:
        page = (PROJECT / "Native" / "GearQuantityPage.cs").read_text(encoding="utf-8")
        editor = (PROJECT / "Native" / "CollectionEditorPages.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        presentation = WORKSPACE / "chummer-presentation" / "Chummer.Presentation" / "Overview"
        request = (presentation / "GearQuantityEditRequest.cs").read_text(encoding="utf-8")
        mutation = (presentation / "WorkspaceXmlMutationCatalog.cs").read_text(encoding="utf-8")
        presenter = (presentation / "CharacterOverviewPresenter.WorkspaceMutations.cs").read_text(encoding="utf-8")

        for token in (
            'AutomationId = $"gear-quantity-page-{targetToken}"',
            '$"gear-quantity-increase-{targetToken}"',
            '$"gear-quantity-reduce-{targetToken}"',
            '$"gear-quantity-split-{targetToken}"',
            '$"gear-quantity-merge-{targetToken}"',
            'AutomationId = $"gear-quantity-amount-{targetToken}"',
            'AutomationId = $"gear-quantity-merge-target-{targetToken}"',
            "reductionConfirmed = await DisplayAlertAsync",
        ):
            self.assertIn(token, page)
        self.assertIn('automationId: $"gear-quantity-open-{lifecycle.GearId:N}"', editor)
        self.assertIn("item.GearQuantityLifecycleRequired", editor)
        self.assertIn("ApplyGearQuantityEditAsync", coordinator)
        self.assertIn("_presenter.SaveAsync", coordinator)
        self.assertIn("ExpectedContentRevision", request)
        self.assertIn("Guid GearId", request)
        self.assertIn("ApplyGearQuantityEdit", mutation)
        self.assertIn("CharacterGearQuantityRules.AreIdenticalForMerge", mutation)
        self.assertIn("AppendGearPurchaseExpense", mutation)
        self.assertIn("ApplyWorkspaceXmlMutationAsync", presenter)
        self.assertNotIn("WeaponAccessory", page)

    def test_phone_quality_level_is_stable_revision_bound_and_create_career_exact(self) -> None:
        page = (PROJECT / "Native" / "QualityLevelPage.cs").read_text(encoding="utf-8")
        editor = (PROJECT / "Native" / "CollectionEditorPages.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        presentation = WORKSPACE / "chummer-presentation" / "Chummer.Presentation" / "Overview"
        request = (presentation / "QualityLevelEditRequest.cs").read_text(encoding="utf-8")
        mutation = (presentation / "WorkspaceXmlMutationCatalog.cs").read_text(encoding="utf-8")
        presenter = (presentation / "CharacterOverviewPresenter.WorkspaceMutations.cs").read_text(encoding="utf-8")

        for token in (
            'AutomationId = $"quality-level-page-{token}"',
            '$"quality-level-current-{token}"',
            '$"quality-level-value-{token}"',
            '$"quality-level-save-{token}"',
            '"Confirm Quality Level increase"',
        ):
            self.assertIn(token, page)
        self.assertIn('automationId: $"quality-level-open-{qualityId:N}"', editor)
        self.assertIn("item.QualityLevel is not { } qualityLevel", editor)
        self.assertIn("ApplyQualityLevelEditAsync", coordinator)
        self.assertIn("_presenter.SaveAsync", coordinator)
        self.assertIn("ExpectedContentRevision", request)
        self.assertIn("Guid QualityId", request)
        self.assertIn("ExpectedLevel", request)
        self.assertIn("ApplyQualityLevelEdit", mutation)
        self.assertIn("CharacterSectionService(sourceDataResolver)", mutation)
        self.assertIn("AppendFreeCareerQualityExpense", mutation)
        self.assertIn("AppendFreeCareerNegativeQualityRemovalExpense", mutation)
        self.assertIn("ApplyWorkspaceXmlMutationAsync", presenter)
        self.assertNotIn("GearQuantity", page)

    def test_phone_critter_power_count_is_stable_revision_bound_and_legacy_exact(self) -> None:
        page = (PROJECT / "Native" / "CritterPowerCountPage.cs").read_text(encoding="utf-8")
        editor = (PROJECT / "Native" / "CollectionEditorPages.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        presentation = WORKSPACE / "chummer-presentation" / "Chummer.Presentation" / "Overview"
        core = WORKSPACE / "chummer-core-engine"
        request = (presentation / "CritterPowerCountEditRequest.cs").read_text(encoding="utf-8")
        mutation = (presentation / "WorkspaceXmlMutationCatalog.cs").read_text(encoding="utf-8")
        presenter = (presentation / "CharacterOverviewPresenter.WorkspaceMutations.cs").read_text(encoding="utf-8")
        persistence = (presentation / "CharacterOverviewPresenter.Persistence.cs").read_text(encoding="utf-8")
        rules = (core / "Chummer.Contracts" / "Characters" / "CharacterCritterPowerCountRules.cs").read_text(encoding="utf-8")
        workspace_store = (core / "Chummer.Infrastructure" / "Workspaces" / "FileWorkspaceStore.cs").read_text(encoding="utf-8")

        for token in (
            'AutomationId = $"critter-power-count-page-{targetToken}"',
            '$"critter-power-count-toggle-{targetToken}"',
            '$"critter-power-count-save-{targetToken}"',
            '"Counts towards Critter Power limit"',
        ):
            self.assertIn(token, page)
        self.assertIn('automationId: $"critter-power-count-open-{critterPowerId:N}"', editor)
        self.assertIn("item.CritterPowerCount", editor)
        self.assertIn("ApplyCritterPowerCountEditAsync", coordinator)
        self.assertIn("_presenter.SaveAsync", coordinator)
        self.assertIn("ExpectedContentRevision", request)
        self.assertIn("Guid CritterPowerId", request)
        self.assertIn("ApplyCritterPowerCountEdit", mutation)
        self.assertIn("ApplyWorkspaceXmlMutationAsync", presenter)
        self.assertIn("TryCaptureRecoveryPayloadAsync", persistence)
        self.assertIn("postcommit save recovery", persistence)
        self.assertIn("WriteRecordAtomically", workspace_store)
        self.assertIn("Flush(true)", workspace_store)
        self.assertIn("LegacyDefault = true", rules)
        self.assertIn("savedValues.Count > 1", rules)
        self.assertNotIn("nudQualityLevel", page)

    def test_phone_group_name_is_revision_bound_and_distinct_from_contact_groups(self) -> None:
        page = (PROJECT / "Native" / "GroupNamePage.cs").read_text(encoding="utf-8")
        build = (PROJECT / "Native" / "BuildPage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        presentation = WORKSPACE / "chummer-presentation" / "Chummer.Presentation" / "Overview"
        core = WORKSPACE / "chummer-core-engine"
        request = (presentation / "GroupNameEditRequest.cs").read_text(encoding="utf-8")
        mutation = (presentation / "WorkspaceXmlMutationCatalog.cs").read_text(encoding="utf-8")
        presenter = (presentation / "CharacterOverviewPresenter.WorkspaceMutations.cs").read_text(encoding="utf-8")
        persistence = (presentation / "CharacterOverviewPresenter.Persistence.cs").read_text(encoding="utf-8")
        rules = (core / "Chummer.Contracts" / "Characters" / "CharacterGroupNameRules.cs").read_text(encoding="utf-8")
        store = (core / "Chummer.Infrastructure" / "Workspaces" / "FileWorkspaceStore.cs").read_text(encoding="utf-8")

        for token in (
            'AutomationId = "group-name-page"',
            'AutomationId = "group-name-value"',
            'AutomationId = "group-name-save"',
            "MaxLength = CharacterGroupNameRules.MaximumLength",
        ):
            self.assertIn(token, page)
        self.assertIn('automationId: "build-group-name"', build)
        self.assertIn("new GroupNamePage", build)
        self.assertIn("ApplyGroupNameEditAsync", coordinator)
        self.assertIn("_presenter.SaveAsync", coordinator)
        self.assertIn("ExpectedContentRevision", request)
        self.assertIn("ExpectedGroupName", request)
        self.assertIn('root.Elements("groupname").Take(2)', request)
        self.assertIn("ApplyGroupNameEdit", mutation)
        self.assertIn("CharacterGroupNameRules.TryValidate", mutation)
        self.assertIn("ApplyWorkspaceXmlMutationAsync", presenter)
        self.assertIn("TryCaptureRecoveryPayloadAsync", persistence)
        self.assertIn("WriteRecordAtomically", store)
        self.assertIn("MaximumLength = 32_767", rules)
        self.assertNotIn("Contact", request)
        self.assertNotIn("GroupMembershipEditRequest", page)

    def test_phone_tradition_name_is_custom_source_revision_and_identity_bound(self) -> None:
        page = (PROJECT / "Native" / "TraditionNamePage.cs").read_text(encoding="utf-8")
        build = (PROJECT / "Native" / "BuildPage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        presentation = WORKSPACE / "chummer-presentation" / "Chummer.Presentation" / "Overview"
        core = WORKSPACE / "chummer-core-engine"
        request = (presentation / "TraditionNameEditRequest.cs").read_text(encoding="utf-8")
        mutation = (presentation / "WorkspaceXmlMutationCatalog.cs").read_text(encoding="utf-8")
        presenter = (presentation / "CharacterOverviewPresenter.WorkspaceMutations.cs").read_text(encoding="utf-8")
        persistence = (presentation / "CharacterOverviewPresenter.Persistence.cs").read_text(encoding="utf-8")
        rules = (core / "Chummer.Contracts" / "Characters" / "CharacterTraditionNameRules.cs").read_text(encoding="utf-8")
        store = (core / "Chummer.Infrastructure" / "Workspaces" / "FileWorkspaceStore.cs").read_text(encoding="utf-8")

        for token in (
            'AutomationId = "tradition-name-page"',
            'AutomationId = "tradition-name-value"',
            'AutomationId = "tradition-name-save"',
            "MaxLength = CharacterTraditionNameRules.MaximumLength",
        ):
            self.assertIn(token, page)
        self.assertIn('automationId: "build-tradition-name"', build)
        self.assertIn("new TraditionNamePage", build)
        self.assertIn("ApplyTraditionNameEditAsync", coordinator)
        self.assertIn("_presenter.SaveAsync", coordinator)
        self.assertIn("ExpectedContentRevision", request)
        self.assertIn("TraditionId", request)
        self.assertIn("ExpectedTraditionName", request)
        self.assertIn('root.Elements("tradition").Take(2)', request)
        self.assertIn("CharacterTraditionNameRules.CustomMagicalTraditionSourceId", request)
        self.assertIn("ApplyTraditionNameEdit", mutation)
        self.assertIn("CharacterTraditionNameRules.TryValidate", mutation)
        self.assertIn("ApplyWorkspaceXmlMutationAsync", presenter)
        self.assertIn("TryCaptureRecoveryPayloadAsync", persistence)
        self.assertIn("WriteRecordAtomically", store)
        self.assertIn("616ba093-306c-45fc-8f41-0b98c8cccb46", rules)
        self.assertIn("MaximumLength = 32_767", rules)
        self.assertNotIn("cboTradition", page)
        self.assertNotIn("cboDrain", page)

    def test_phone_tradition_drain_is_source_allowlisted_revision_and_identity_bound(self) -> None:
        page = (PROJECT / "Native" / "TraditionDrainPage.cs").read_text(encoding="utf-8")
        build = (PROJECT / "Native" / "BuildPage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        presentation = WORKSPACE / "chummer-presentation" / "Chummer.Presentation" / "Overview"
        core = WORKSPACE / "chummer-core-engine"
        request = (presentation / "TraditionDrainEditRequest.cs").read_text(encoding="utf-8")
        mutation = (presentation / "WorkspaceXmlMutationCatalog.cs").read_text(encoding="utf-8")
        presenter = (presentation / "CharacterOverviewPresenter.WorkspaceMutations.cs").read_text(encoding="utf-8")
        persistence = (presentation / "CharacterOverviewPresenter.Persistence.cs").read_text(encoding="utf-8")
        rules = (core / "Chummer.Contracts" / "Characters" / "CharacterTraditionDrainRules.cs").read_text(encoding="utf-8")
        resolver_contract = (core / "Chummer.Application" / "Characters" / "ICharacterSourceDataResolver.cs").read_text(encoding="utf-8")
        resolver = (core / "Chummer.Infrastructure" / "Xml" / "FileSystemCharacterSourceDataResolver.cs").read_text(encoding="utf-8")
        store = (core / "Chummer.Infrastructure" / "Workspaces" / "FileWorkspaceStore.cs").read_text(encoding="utf-8")

        for token in (
            'AutomationId = "tradition-drain-page"',
            'AutomationId = "tradition-drain-value"',
            'AutomationId = "tradition-drain-save"',
            "CharacterTraditionDrainRules.TryValidateRequestedExpression",
        ):
            self.assertIn(token, page)
        self.assertIn('automationId: "build-tradition-drain"', build)
        self.assertIn("new TraditionDrainPage", build)
        self.assertIn("ApplyTraditionDrainEditAsync", coordinator)
        self.assertIn("_presenter.SaveAsync", coordinator)
        self.assertIn("ExpectedContentRevision", request)
        self.assertIn("TraditionId", request)
        self.assertIn("ExpectedDrainExpression", request)
        self.assertIn('root.Elements("tradition").Take(2)', request)
        self.assertIn('ReadOptionalBoolean(root, "adept")', request)
        self.assertIn('ReadOptionalBoolean(root, "magician")', request)
        self.assertIn("TryResolveTraditionDrainExpressions", resolver_contract)
        self.assertIn('TryLoadEffectiveDocument(_catalog, "traditions.xml"', resolver)
        self.assertIn('Elements("drainattributes").Take(2)', resolver)
        self.assertIn("ApplyTraditionDrainEdit", mutation)
        self.assertIn("_characterSourceDataResolver", presenter)
        self.assertIn("ApplyWorkspaceXmlMutationAsync", presenter)
        self.assertIn("TryCaptureRecoveryPayloadAsync", persistence)
        self.assertIn("WriteRecordAtomically", store)
        self.assertIn("CharacterTraditionNameRules.CustomMagicalTraditionSourceId", rules)
        self.assertIn("adeptEnabled && !magicianEnabled", rules)
        self.assertNotIn("Entry", page)

    def test_phone_gear_name_is_stable_guid_revision_and_exact_element_bound(self) -> None:
        page = (PROJECT / "Native" / "CollectionEditorPages.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        overview = WORKSPACE / "chummer-presentation" / "Chummer.Presentation" / "Overview"
        request = (overview / "WorkspaceCollectionMutationRequest.cs").read_text(encoding="utf-8")
        projector = (overview / "WorkspaceCollectionEditorProjector.cs").read_text(encoding="utf-8")
        mutation = (overview / "WorkspaceXmlMutationCatalog.cs").read_text(encoding="utf-8")
        workspace_mutations = (overview / "CharacterOverviewPresenter.WorkspaceMutations.cs").read_text(
            encoding="utf-8"
        )
        persistence = (overview / "CharacterOverviewPresenter.Persistence.cs").read_text(encoding="utf-8")
        core = WORKSPACE / "chummer-core-engine"
        models = (core / "Chummer.Contracts" / "Characters" / "CharacterSectionModels.cs").read_text(encoding="utf-8")
        sections = (core / "Chummer.Infrastructure" / "Xml" / "CharacterSectionService.cs").read_text(encoding="utf-8")
        store = (core / "Chummer.Infrastructure" / "Workspaces" / "FileWorkspaceStore.cs").read_text(encoding="utf-8")

        self.assertIn("WorkspaceCollectionTextField.GearName", page)
        self.assertIn('=> "gearname"', page)
        self.assertIn("WorkspacePatchCollectionItemRequest", page)
        self.assertIn("ApplyCollectionMutationAsync", coordinator)
        self.assertIn("GearName", request)
        self.assertIn("WorkspaceSetCollectionTextRequest", request)
        self.assertIn("MaximumSelectTextLength = 32_767", projector)
        self.assertIn('WorkspaceCollectionTextField.GearName => "gearName"', projector)
        self.assertIn("WorkspaceNestedCollectionKind.Gear", projector)
        self.assertIn("MaximumSelectTextLength = 32_767", mutation)
        self.assertIn("WorkspaceCollectionTextField.GearName", mutation)
        self.assertIn('return "gearname"', mutation)
        self.assertIn("ApplyWorkspaceXmlMutationAsync", workspace_mutations)
        self.assertIn("TryCaptureRecoveryPayloadAsync", persistence)
        self.assertIn('string GearName = ""', models)
        self.assertIn('GearName: ReadValue(item, "gearname")', sections)
        self.assertIn("WriteRecordAtomically", store)

    def test_phone_lifestyle_name_is_stable_guid_revision_and_exact_extra_bound(self) -> None:
        page = (PROJECT / "Native" / "CollectionEditorPages.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        overview = WORKSPACE / "chummer-presentation" / "Chummer.Presentation" / "Overview"
        request = (overview / "WorkspaceCollectionMutationRequest.cs").read_text(encoding="utf-8")
        projector = (overview / "WorkspaceCollectionEditorProjector.cs").read_text(encoding="utf-8")
        mutation = (overview / "WorkspaceXmlMutationCatalog.cs").read_text(encoding="utf-8")
        workspace_mutations = (overview / "CharacterOverviewPresenter.WorkspaceMutations.cs").read_text(
            encoding="utf-8"
        )
        persistence = (overview / "CharacterOverviewPresenter.Persistence.cs").read_text(encoding="utf-8")
        core = WORKSPACE / "chummer-core-engine"
        models = (core / "Chummer.Contracts" / "Characters" / "CharacterSectionModels.cs").read_text(
            encoding="utf-8"
        )
        sections = (core / "Chummer.Infrastructure" / "Xml" / "CharacterSectionService.cs").read_text(
            encoding="utf-8"
        )
        store = (core / "Chummer.Infrastructure" / "Workspaces" / "FileWorkspaceStore.cs").read_text(
            encoding="utf-8"
        )

        self.assertIn("WorkspaceCollectionKind.Lifestyle", page)
        self.assertIn("WorkspaceCollectionTextField.CustomName", page)
        self.assertIn("WorkspaceCollectionTextField.NotesColor", page)
        self.assertIn('"Lifestyle Name"', page)
        self.assertIn('"Notes Color"', page)
        self.assertIn('=> "lifestylename"', page)
        self.assertIn('=> "notescolor"', page)
        self.assertIn("!item.CanMove && !item.CanDelete", page)
        self.assertIn("ApplyCollectionMutationAsync", coordinator)
        self.assertIn("Lifestyle", request)
        self.assertIn("WorkspaceSetCollectionTextRequest", request)
        self.assertIn("NotesColor", request)
        self.assertIn('"lifestyles" => new(key, "lifestyles", WorkspaceCollectionKind.Lifestyle)', projector)
        self.assertIn("MaximumSelectTextLength = 32_767", projector)
        self.assertIn("MaximumRichTextLength = int.MaxValue", projector)
        self.assertIn("MaximumNotesColorLength = 32", projector)
        self.assertIn("CanDelete: schema.Kind != WorkspaceCollectionKind.Lifestyle", projector)
        self.assertIn("CanMove: schema.Kind != WorkspaceCollectionKind.Lifestyle", projector)
        self.assertIn("WorkspaceCollectionKind.Lifestyle", mutation)
        self.assertIn('new(["lifestyles"], "lifestyle")', mutation)
        self.assertIn('return "extra"', mutation)
        self.assertIn('return "notesColor"', mutation)
        self.assertIn("NormalizeNotesColor", mutation)
        self.assertIn("ApplyWorkspaceXmlMutationAsync", workspace_mutations)
        self.assertIn("TryCaptureRecoveryPayloadAsync", persistence)
        self.assertIn("CharacterLifestyleSummary", models)
        self.assertIn('string CustomName = ""', models)
        self.assertIn('string NotesColor = ""', models)
        self.assertIn('CustomName: ReadValue(lifestyle, "extra")', sections)
        self.assertIn('NotesColor: ReadValue(lifestyle, "notesColor")', sections)
        self.assertIn("WriteRecordAtomically", store)

    def test_phone_lifestyle_intervals_preserve_exact_creation_and_career_transactions(self) -> None:
        page = (PROJECT / "Native" / "LifestyleIncrementPage.cs").read_text(encoding="utf-8")
        collection_page = (PROJECT / "Native" / "CollectionEditorPages.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        presentation = WORKSPACE / "chummer-presentation" / "Chummer.Presentation" / "Overview"
        request = (presentation / "LifestyleIncrementEditRequest.cs").read_text(encoding="utf-8")
        state = (presentation / "WorkspaceCollectionEditorState.cs").read_text(encoding="utf-8")
        projector = (presentation / "WorkspaceCollectionEditorProjector.cs").read_text(encoding="utf-8")
        mutation = (presentation / "WorkspaceXmlMutationCatalog.cs").read_text(encoding="utf-8")
        presenter = (presentation / "CharacterOverviewPresenter.WorkspaceMutations.cs").read_text(encoding="utf-8")
        core = WORKSPACE / "chummer-core-engine"
        rules = (core / "Chummer.Contracts" / "Characters" / "CharacterLifestyleIncrementRules.cs").read_text(encoding="utf-8")
        models = (core / "Chummer.Contracts" / "Characters" / "CharacterSectionModels.cs").read_text(encoding="utf-8")
        sections = (core / "Chummer.Infrastructure" / "Xml" / "CharacterSectionService.cs").read_text(encoding="utf-8")

        self.assertIn("LifestyleIncrementPage", collection_page)
        self.assertIn('lifestyle-increments-open-', collection_page)
        self.assertIn('lifestyle-increments-set-', page)
        self.assertIn('lifestyle-increments-increase-', page)
        self.assertIn('lifestyle-increments-decrease-', page)
        self.assertIn("CharacterLifestyleIncrementRules.Quote", page)
        self.assertIn("LifestyleIncrementEditRequest", request + page + coordinator)
        self.assertIn("ExpectedContentRevision", request + presenter)
        self.assertIn("LifestyleIncrement", state + projector)
        self.assertIn("ApplyLifestyleIncrementEdit", mutation + presenter)
        self.assertIn('new XElement("nuyentype", "IncreaseLifestyle")', mutation)
        self.assertIn('new XElement("amount", amount.ToString', mutation)
        self.assertIn("CreationMinimum = 1", rules)
        self.assertIn("CreationMaximum = 100", rules)
        self.assertIn("Chummer5 intentionally does not impose a lower bound", rules)
        self.assertIn("CharacterLifestyleIncrementState", models)
        self.assertIn('ReadValue(lifestyle, "totalmonthlycost")', sections)

    def test_phone_psyche_active_is_shared_revision_bound_and_surface_exact(self) -> None:
        page = (PROJECT / "Native" / "SustainedObjectsPage.cs").read_text(encoding="utf-8")
        build = (PROJECT / "Native" / "BuildPage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        presentation = WORKSPACE / "chummer-presentation" / "Chummer.Presentation" / "Overview"
        contract = (presentation / "SustainedObjectEditRequest.cs").read_text(encoding="utf-8")
        mutation = (presentation / "WorkspaceXmlMutationCatalog.cs").read_text(encoding="utf-8")
        presenter = (presentation / "CharacterOverviewPresenter.WorkspaceMutations.cs").read_text(encoding="utf-8")
        persistence = (presentation / "CharacterOverviewPresenter.Persistence.cs").read_text(encoding="utf-8")
        core = WORKSPACE / "chummer-core-engine"
        rules = (core / "Chummer.Contracts" / "Characters" / "CharacterSustainedObjectRules.cs").read_text(encoding="utf-8")
        store = (core / "Chummer.Infrastructure" / "Workspaces" / "FileWorkspaceStore.cs").read_text(encoding="utf-8")

        self.assertIn('automationId: "build-sustained-effects"', build)
        self.assertIn('"sustained-psyche-active-magician"', page)
        self.assertIn('"sustained-psyche-active-technomancer"', page)
        self.assertIn("CharacterPsycheActiveSurface.Magician", page)
        self.assertIn("CharacterPsycheActiveSurface.Technomancer", page)
        self.assertIn("ApplyPsycheActiveEditAsync", page + coordinator + presenter)
        self.assertIn("_presenter.SaveAsync", coordinator)
        self.assertIn("PsycheActiveEditRequest", contract)
        self.assertIn("ExpectedContentRevision", contract + presenter)
        self.assertIn("ProjectPsycheActiveState", contract + mutation)
        self.assertIn('SetElementValue(document.Root!, "psyche"', mutation)
        self.assertIn("CanSetPsycheActive", rules + mutation)
        self.assertIn("TryCaptureRecoveryPayloadAsync", persistence)
        self.assertIn("WriteRecordAtomically", store)

    def test_phone_manual_nuyen_is_revision_bound_source_exact_and_atomically_saved(self) -> None:
        page = (PROJECT / "Native" / "CareerManualNuyenPage.cs").read_text(encoding="utf-8")
        build = (PROJECT / "Native" / "BuildPage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        presentation = WORKSPACE / "chummer-presentation" / "Chummer.Presentation" / "Overview"
        core = WORKSPACE / "chummer-core-engine"
        request = (presentation / "CareerManualNuyenEditRequest.cs").read_text(encoding="utf-8")
        mutation = (presentation / "WorkspaceXmlMutationCatalog.cs").read_text(encoding="utf-8")
        presenter = (presentation / "CharacterOverviewPresenter.WorkspaceMutations.cs").read_text(encoding="utf-8")
        persistence = (presentation / "CharacterOverviewPresenter.Persistence.cs").read_text(encoding="utf-8")
        rules = (core / "Chummer.Contracts" / "Characters" / "CharacterCareerManualNuyenRules.cs").read_text(encoding="utf-8")
        store = (core / "Chummer.Infrastructure" / "Workspaces" / "FileWorkspaceStore.cs").read_text(encoding="utf-8")

        for token in (
            'AutomationId = "career-manual-nuyen-page"',
            'AutomationId = "career-manual-nuyen-amount"',
            'AutomationId = "career-manual-nuyen-percent"',
            '"career-manual-nuyen-refund"',
            '"career-manual-nuyen-exchange"',
            '"career-manual-nuyen-force-career-visible"',
            'AutomationId = "career-manual-nuyen-gain"',
            'AutomationId = "career-manual-nuyen-spend"',
        ):
            self.assertIn(token, page)
        self.assertIn('automationId: "build-career-manual-nuyen"', build)
        self.assertIn("new CareerManualNuyenPage", build)
        self.assertIn("PrepareCareerManualNuyenEditAsync", coordinator + presenter)
        self.assertIn("ApplyCareerManualNuyenEditAsync", coordinator + presenter)
        self.assertIn("_presenter.SaveAsync", coordinator)
        self.assertIn("ExpectedContentRevision", request + presenter)
        self.assertIn("CharacterCareerManualNuyenState ExpectedState", request)
        self.assertIn("TryResolveKarmaNuyenExchangeRates", request)
        self.assertIn("ApplyCareerManualNuyenEdit", mutation)
        self.assertIn("CharacterCareerManualNuyenRules.TryQuote", mutation)
        self.assertIn('EnsureElement(root, "nuyen")', mutation)
        self.assertIn('EnsureElement(root, "karma")', mutation)
        self.assertIn("InsertManualKarmaExpenseSorted", mutation)
        self.assertIn("TryBeginCaptureIntent", persistence)
        self.assertIn("WriteRecordAtomically", store)
        self.assertIn("enteredAmount * percent / 100m", rules)
        self.assertIn("decimal.ToInt32(nuyenAmount / conversionRate)", rules)

    def _check_expense_correction(self, currency, coordinator, page):
        begin = coordinator.index(f"internal async Task<CareerSaveFeedback> ApplyCareer{currency}ExpenseWithFeedbackAsync")
        route = coordinator[begin:coordinator.index("\n    }", begin)]
        guard = route.index("original.ContentRevision != request.ExpectedContentRevision")
        attempt = route.index("BeginCareerNonstructuralSave(original)", guard)
        mutation = route.index(f"_presenter.ApplyCareer{currency}ExpenseEditAsync", attempt)
        if currency == "Karma":
            self.assertIn("request.ExpectedReasonNormalizationLanguage", route[guard:mutation])
        self.assertIn(f"CompleteExpenseCorrectionAsync(attempt, new Workspace{currency}ExpenseEdit(", route[mutation:])
        self.assertNotIn("_presenter.SaveAsync", route)
        start = coordinator.index("private async Task<CareerSaveFeedback> CompleteExpenseCorrectionAsync(")
        finish = coordinator[start:coordinator.index("\n    }", start)]
        for token in ("IsCareerNonstructuralSuccessorCurrent(attempt)", "WorkspaceWizardTransaction.RequestDigest",
                      "WorkspaceWizardTransaction.ValidLedger", "receipt.OwnerId == owner.Owner.NormalizedValue",
                      "receipt.OperationId == operation", "receipt.CommittedRevision == revision + 1",
                      "!State.IsDirty && State.SavedRevision == revision + 1"):
            self.assertIn(token, finish)
        save = finish.index("SaveExactCareerNonstructuralSuccessorAsync", finish.index("else if (State.IsDirty"))
        authority = finish.index("TryRefreshWorkspaceAuthorityAsync", save)
        authority_match = finish.index("authority.Matches(State)", authority)
        self.assertIn("PublishCareerNonstructuralSaveAsync", finish[authority_match:])
        start = coordinator.index("private async Task<bool> SaveExactCareerNonstructuralSuccessorAsync(")
        persistence = coordinator[start:coordinator.index("\n    }", start)]
        self.assertIn("persistence.SaveAsync(", persistence)
        self.assertIn("owner, workspaceId, revision, cancellationToken", persistence)
        self.assertIn("receipt.ContentRevision == revision && receipt.SavedRevision == revision", persistence)
        self.assertIn("Coordinator.SaveFeedbackContext.Selection == _selection", page)
        self.assertIn(f"await Coordinator.ApplyCareer{currency}ExpenseWithFeedbackAsync(request)", page)
        self.assertIn("_recorded = feedback.Recorded && MatchesSavedEntry()", page)
        self.assertIn("_recorded && feedback.MayReturn && IsCurrentAppearanceGeneration(appearance)", page)
        self.assertIn("_recorded && MatchesSavedEntry()", page)
        self.assertIn("MatchesRevision(_editor.ContentRevision + 1)", page)
        self.assertIn("Coordinator.State.SavedRevision == Coordinator.State.ContentRevision", page)
        self.assertIn("Navigation.ModalStack.Count == 0", page[page.index("if (_recorded"):])

    def test_phone_nuyen_expense_edit_is_guid_revision_and_atomic_persistence_bound(self) -> None:
        page = (PROJECT / "Native" / "CareerNuyenExpensePage.cs").read_text(encoding="utf-8")
        build = (PROJECT / "Native" / "BuildPage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        presentation = WORKSPACE / "chummer-presentation" / "Chummer.Presentation" / "Overview"
        core = WORKSPACE / "chummer-core-engine"
        request = (presentation / "CareerNuyenExpenseEditRequest.cs").read_text(encoding="utf-8")
        mutation = (presentation / "WorkspaceXmlMutationCatalog.cs").read_text(encoding="utf-8")
        presenter = (presentation / "CharacterOverviewPresenter.WorkspaceMutations.cs").read_text(encoding="utf-8")
        persistence = (presentation / "CharacterOverviewPresenter.Persistence.cs").read_text(encoding="utf-8")
        rules = (core / "Chummer.Contracts" / "Characters" / "CharacterCareerNuyenExpenseEditRules.cs").read_text(encoding="utf-8")
        store = (core / "Chummer.Infrastructure" / "Workspaces" / "FileWorkspaceStore.cs").read_text(encoding="utf-8")

        for token in (
            'AutomationId = "career-nuyen-expense-page"',
            'AutomationId = "career-nuyen-expense-picker"',
            'AutomationId = "career-nuyen-expense-amount"',
            '"career-nuyen-expense-reason"',
            'AutomationId = "career-nuyen-expense-date"',
            'AutomationId = "career-nuyen-expense-time"',
            'AutomationId = "career-nuyen-expense-save"',
            "_amount.IsEnabled = current && _selected is { AmountEditable: true }",
        ):
            self.assertIn(token, page)
        self.assertIn('automationId: "build-career-nuyen-expenses"', build)
        self.assertIn("new CareerNuyenExpensePage", build)
        self.assertIn("PrepareCareerNuyenExpenseEditAsync", coordinator + presenter)
        self.assertIn("ApplyCareerNuyenExpenseEditAsync", coordinator + presenter)
        self._check_expense_correction("Nuyen", coordinator, page)
        self.assertIn("ExpectedContentRevision", request + presenter)
        self.assertIn("CharacterCareerNuyenExpenseEntry ExpectedExpense", request)
        self.assertIn('ReadRequiredGuid(expense, "guid")', request)
        self.assertIn('ReadNuyenUndoType(expense)', request)
        self.assertIn("ApplyCareerNuyenExpenseEdit", mutation)
        self.assertIn("request.ExpectedAvailableNuyen", mutation)
        self.assertIn("request.ExpectedExpense.ExpenseId", mutation)
        self.assertIn("CharacterCareerNuyenExpenseEditRules.TryEdit", mutation)
        self.assertIn("IsAmountEditable", rules)
        self.assertIn("ManualAdd", rules)
        self.assertIn("ManualSubtract", rules)
        self.assertIn("amount - current.Amount", rules)
        self.assertIn("TryBeginCaptureIntent", persistence)
        self.assertIn("WriteRecordAtomically", store)

    def test_phone_karma_expense_edit_is_source_exact_revision_and_durable_save_bound(self) -> None:
        page = (PROJECT / "Native" / "CareerKarmaExpensePage.cs").read_text(encoding="utf-8")
        build = (PROJECT / "Native" / "BuildPage.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        presentation = WORKSPACE / "chummer-presentation" / "Chummer.Presentation" / "Overview"
        request = (presentation / "CareerKarmaExpenseEditRequest.cs").read_text(encoding="utf-8")
        presenter = (presentation / "CharacterOverviewPresenter.WorkspaceMutations.cs").read_text(
            encoding="utf-8"
        )
        core = WORKSPACE / "chummer-core-engine"
        rules = (
            core
            / "Chummer.Contracts"
            / "Characters"
            / "CharacterCareerKarmaExpenseEditRules.cs"
        ).read_text(encoding="utf-8")

        for token in (
            'AutomationId = "career-karma-expense-page"',
            'AutomationId = "career-karma-expense-picker"',
            'AutomationId = "career-karma-expense-balance"',
            'AutomationId = "career-karma-expense-amount"',
            '"career-karma-expense-reason"',
            'AutomationId = "career-karma-expense-date"',
            'AutomationId = "career-karma-expense-time"',
            'AutomationId = "career-karma-expense-save-progress"',
            'AutomationId = "career-karma-expense-save"',
            "_amount.IsEnabled = current && _selected is { AmountEditable: true }",
            "CharacterCareerKarmaExpenseEditRules.TryEdit",
            "_editor.ReasonNormalizationLanguage",
            "Coordinator.State.Preferences.Language",
            "DesktopLocalizationCatalog.NormalizeOrDefault",
            "{expense.ExpenseDateLocal:yyyy-MM-dd HH:mm}",
            "Coordinator.IsCareerNavigationOwnerCurrent(_ownerContext)",
            "IsCurrentAppearanceGeneration(appearance)",
            "ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)",
        ):
            self.assertIn(token, page)

        route = build.index('automationId: "build-career-karma-expenses"')
        career_gate = build.rindex("if (Coordinator.State.Profile?.Created == true)", 0, route)
        self.assertLess(career_gate, route)
        self.assertIn("new CareerKarmaExpensePage", build)
        self.assertIn("PrepareCareerKarmaExpenseEditAsync", coordinator + presenter)
        self.assertIn("ApplyCareerKarmaExpenseEditAsync", coordinator + presenter)
        self.assertIn("WorkspaceDocumentFormat.NativeXml", presenter)
        self.assertIn("CharacterCareerKarmaExpenseEntry ExpectedExpense", request)
        self.assertIn("ExpectedAvailableKarma", request + coordinator)
        self.assertIn("ExpectedContentRevision", request + coordinator)
        self.assertIn("ExpectedReasonNormalizationLanguage", request + coordinator)
        self.assertIn("_editor.ReasonNormalizationLanguage", page)
        route_start = coordinator.index("internal async Task<CareerSaveFeedback> ApplyCareerKarmaExpenseWithFeedbackAsync")
        locale_guard = coordinator.index("original.Preferences.Language", route_start)
        self.assertLess(locale_guard, coordinator.index("BeginCareerNonstructuralSave(original)", route_start))
        self.assertIn("DesktopLocalizationCatalog.NormalizeOrDefault", page + coordinator)
        self.assertIn("KarmaUndoTypeElementPresent", request + rules)
        self.assertIn("RawKarmaUndoType", request + rules)

        self._check_expense_correction("Karma", coordinator, page)
        self.assertNotIn("{expense.ExpenseId:D}", page)
        locale_page_guard = page.index("_editor.ReasonNormalizationLanguage")
        page_request = page.rindex("_editor.ReasonNormalizationLanguage")
        self.assertLess(locale_page_guard, page.index("_save.IsEnabled"))
        self.assertLess(page.index("_save.IsEnabled"), page_request)
        self.assertIn("await Navigation.PopAsync()", page[page.index("if (_recorded"):])
        self.assertNotIn("Navigation.PopAsync", page[:page.index("if (_recorded")])

        self.assertIn("karmaUndoTypeElementPresent", rules)
        self.assertIn("rawKarmaUndoType", rules)
        self.assertIn("ManualAdd", rules)
        self.assertIn("ManualSubtract", rules)
        self.assertIn("decimal.ToInt32(current.Amount)", rules)
        self.assertIn("newAmount - oldAmount", rules)

    def test_phone_cyberware_commerce_is_stable_revision_bound_and_source_exact(self) -> None:
        page = (PROJECT / "Native" / "CyberwareCommercePage.cs").read_text(encoding="utf-8")
        editor = (PROJECT / "Native" / "CollectionEditorPages.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        presentation = WORKSPACE / "chummer-presentation" / "Chummer.Presentation" / "Overview"
        core = WORKSPACE / "chummer-core-engine"
        request = (presentation / "CyberwareCommerceRequest.cs").read_text(encoding="utf-8")
        mutation = (presentation / "WorkspaceXmlMutationCatalog.cs").read_text(encoding="utf-8")
        presenter = (presentation / "CharacterOverviewPresenter.WorkspaceMutations.cs").read_text(encoding="utf-8")
        rules = (core / "Chummer.Contracts" / "Characters" / "CharacterCyberwareCommerceRules.cs").read_text(encoding="utf-8")
        section = (core / "Chummer.Infrastructure" / "Xml" / "CharacterSectionService.cs").read_text(encoding="utf-8")

        for token in (
            'AutomationId = $"cyberware-commerce-page-{token}"',
            '$"cyberware-commerce-grade-{token}"',
            '$"cyberware-commerce-rating-{token}"',
            '$"cyberware-commerce-refund-percent-{token}"',
            '$"cyberware-commerce-free-cost-{token}"',
            '$"cyberware-commerce-upgrade-{token}"',
            '$"cyberware-commerce-sell-{token}"',
            '"Confirm Cyberware upgrade"',
            '"Confirm Cyberware sale"',
        ):
            self.assertIn(token, page)
        self.assertIn('automationId: $"cyberware-commerce-open-{cyberwareId:N}"', editor)
        self.assertIn("CyberwareCommerceRequired", editor)
        self.assertIn("PrepareCyberwareCommerceEditAsync", coordinator)
        self.assertIn("ApplyCyberwareCommerceEditAsync", coordinator)
        self.assertIn("_presenter.SaveAsync", coordinator)
        self.assertIn("ExpectedContentRevision", request)
        self.assertIn("Guid CyberwareId", request)
        self.assertIn("string QuoteDigest", request)
        self.assertIn("ApplyCyberwareCommerceEdit", mutation)
        self.assertIn("QuoteUpgrade", mutation)
        self.assertIn("QuoteSale", mutation)
        self.assertIn('new XElement("nuyentype", "AddGear")', mutation)
        self.assertIn("ApplyWorkspaceXmlMutationAsync", presenter)
        self.assertIn("TryNormalizeRefundPercentage", rules)
        self.assertIn("TryPlanEssenceHole", rules)
        self.assertIn("Linked Capacity=[*] child", section)
        self.assertNotIn("ArmorDamage", page)

    def test_phone_career_weapon_fire_is_typed_revision_bound_and_atomic(self) -> None:
        page = (PROJECT / "Native" / "CareerWeaponFirePage.cs").read_text(encoding="utf-8")
        editor = (PROJECT / "Native" / "CollectionEditorPages.cs").read_text(encoding="utf-8")
        coordinator = (PROJECT / "Native" / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        presentation = WORKSPACE / "chummer-presentation" / "Chummer.Presentation" / "Overview"
        core = WORKSPACE / "chummer-core-engine"
        request = (presentation / "CareerWeaponFireRequest.cs").read_text(encoding="utf-8")
        mutation = (presentation / "WorkspaceXmlMutationCatalog.cs").read_text(encoding="utf-8")
        presenter = (presentation / "CharacterOverviewPresenter.WorkspaceMutations.cs").read_text(
            encoding="utf-8"
        )
        persistence = (presentation / "CharacterOverviewPresenter.Persistence.cs").read_text(
            encoding="utf-8"
        )
        rules = (
            core / "Chummer.Contracts" / "Characters" / "CharacterWeaponFireRules.cs"
        ).read_text(encoding="utf-8")
        store = (core / "Chummer.Infrastructure" / "Workspaces" / "FileWorkspaceStore.cs").read_text(
            encoding="utf-8"
        )

        for token in (
            'AutomationId = $"career-weapon-fire-page-{token}"',
            '$"career-weapon-fire-ammo-{token}"',
            '$"career-weapon-fire-default-{token}"',
            'CharacterWeaponFireMode.SingleShot => "single-shot"',
            'CharacterWeaponFireMode.ShortBurst => "short-burst"',
            'CharacterWeaponFireMode.LongBurst => "long-burst"',
            'CharacterWeaponFireMode.FullBurst => "full-burst"',
            'CharacterWeaponFireMode.SuppressiveFire => "suppressive-fire"',
            "plan.RequiresPartialConfirmation",
            '"Fire remaining"',
        ):
            self.assertIn(token, page)
        self.assertIn('automationId: $"career-weapon-fire-open-{weaponId:N}"', editor)
        self.assertIn("new CareerWeaponFirePage", editor)
        self.assertIn("Coordinator.State.Profile?.Created != true", editor)
        self.assertIn("PrepareCareerWeaponFireAsync", coordinator + presenter)
        self.assertIn("ApplyCareerWeaponFireAsync", coordinator + presenter)
        self.assertIn("_presenter.SaveAsync", coordinator)
        fire_start = coordinator.index("public async Task ApplyCareerWeaponFireAsync")
        fire_end = coordinator.index(
            "public Task<VehicleWeaponFiringModeEditorState?>",
            fire_start,
        )
        fire = coordinator[fire_start:fire_end]
        for token in (
            "State.ContentRevision == request.ExpectedContentRevision + 1",
            "State.IsDirty",
            "State.SavedRevision == appliedContentRevision",
            "!State.IsDirty",
            "TryRefreshWorkspaceAuthorityAsync",
            "authority.Matches(State)",
            '_notice = persisted ? "Weapon ammo updated." : null',
        ):
            self.assertIn(token, fire)
        self.assertIn("CharacterWeaponFireIdentity Identity", request)
        self.assertIn("string ExpectedNodeRevision", request)
        self.assertIn("ExpectedContentRevision", request + presenter)
        self.assertIn(
            "ammoGearQuantity is decimal quantity && quantity != savedAmmoRemaining",
            request,
        )
        self.assertIn(
            "Linked Weapon ammo Gear quantity must exactly match the saved active clip count.",
            request,
        )
        self.assertIn("int ammoRemaining = savedAmmoRemaining;", request)
        self.assertNotIn("Math.Min", request)
        self.assertNotIn("DecimalToInt32", request)
        self.assertNotIn("decimal.ToInt32", request)
        self.assertIn("WorkspaceDocumentFormat.NativeXml", presenter)
        self.assertIn("ApplyWorkspaceXmlMutationAsync", presenter)
        self.assertIn("ApplyCareerWeaponFire", mutation)
        self.assertIn("CharacterWeaponFireRules.TryValidateMutation", mutation)
        self.assertIn('current.Clip.Elements("count").Single().Value', mutation)
        self.assertIn('current.AmmoGear.Elements("qty").Single().Value', mutation)
        self.assertIn("current.AmmoGear.Remove()", mutation)
        self.assertIn("TryBeginCaptureIntent", persistence)
        self.assertIn("WriteRecordAtomically", store)
        self.assertIn("CharacterWeaponFireIdentity", rules)
        self.assertIn("RequiresPartialConfirmation", rules)
        self.assertIn("DeleteAmmoGear", rules)
        self.assertNotIn("TabletBuildPage", page)

    @staticmethod
    def _png_header(path: Path) -> tuple[int, int, int]:
        data = path.read_bytes()[:33]
        if data[:8] != b"\x89PNG\r\n\x1a\n" or data[12:16] != b"IHDR":
            raise AssertionError(f"not a PNG: {path}")
        width, height, _depth, color_type, _compression, _filter, _interlace = struct.unpack(
            ">IIBBBBB", data[16:29]
        )
        return width, height, color_type


if __name__ == "__main__":
    unittest.main()
