from __future__ import annotations

import os
import runpy
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch


ROOT = Path(__file__).resolve().parents[1]
WORKSPACE = Path(os.environ.get("CHUMMER_COMPLETE_ROOT", ROOT.parent))
PRESENTATION_ROOT = WORKSPACE / "chummer-presentation"
PAGE = ROOT / "src/Chummer.Android/Native/CreationGearPage.cs"
RESOURCES_PAGE = ROOT / "src/Chummer.Android/Native/CreationResourcesPage.cs"
MAUI_PROGRAM = ROOT / "src/Chummer.Android/MauiProgram.cs"
BUILD_PAGE = ROOT / "src/Chummer.Android/Native/BuildPage.cs"
PRESENTER = PRESENTATION_ROOT / "Chummer.Presentation/Overview/CharacterCreationGearInteractionPresenter.cs"


def source(path: Path) -> str:
    return path.read_text(encoding="utf-8")


class CreationGearSourceContractTests(unittest.TestCase):
    def test_type_picker_returns_before_bounded_native_catalog_render(self) -> None:
        page = source(PAGE)
        selected = page.split("type.SelectedIndexChanged +=", 1)[1].split("};", 1)[0]
        self.assertNotIn("RenderCatalog(state)", selected)
        self.assertIn("RefreshCatalogAfterPickerAsync", selected)
        deferred = page.split("private async Task RefreshCatalogAfterPickerAsync", 1)[1].split("private bool IsCatalogCurrent", 1)[0]
        for guard in ("await Task.Yield()", "request != _catalogRefreshGeneration",
                      "IsCurrentAppearanceGeneration(appearance)", "ReferenceEquals(type.Parent, _body)",
                      "ReferenceEquals(state, _loaded?.State)", "IsCatalogCurrent()"):
            self.assertIn(guard, deferred)
        self.assertIn("CatalogPageSize = 12", page)

    def test_unchanged_saved_basket_continuation_does_not_purchase(self) -> None:
        coordinator = source(ROOT / "src/Chummer.Android/Native/RunnerSessionCoordinator.CreationPurchases.cs")
        continuation = coordinator.split("PrepareSavedCreationGearNextPageAsync(", 1)[1]
        continuation = continuation.split("internal Task<CharacterCreationGearInteractionConfirmResult>", 1)[0]
        self.assertNotIn(".Confirm(", continuation)
        for guard in ("LoadCreationGearForDisplayAsync", "current.Binding != issued.Binding",
                      "current.SnapshotDigest, issued.SnapshotDigest", "issued.PendingDraft is null",
                      "HasCurrentResourcesBinding(issued.PendingDraft, issued.Binding)",
                      "HasCurrentResourcesBinding(current.PendingDraft, current.Binding)"):
            self.assertIn(guard, continuation)
        page = source(PAGE)
        continuation = page.split("private async Task ContinueSavedAsync(", 1)[1].split("private void AddAuthority(", 1)[0]
        for guard in ("ReferenceEquals(next.Parent, _basketBody)", "IsCurrentAppearanceGeneration(appearance)",
                      "DiffersFromPersisted(_basket, state.PendingDraft)", "navigation.NavigationStack.SequenceEqual(stack)",
                      "HasCurrentResourcesBinding(state.PendingDraft, state.Binding)"):
            self.assertIn(guard, continuation)
        self.assertNotIn("ConfirmCreationGearPurchaseAsync", continuation)

    def test_changed_funding_keeps_basket_review_visible_and_localized(self) -> None:
        page = source(PAGE)
        basket = page.split("private void AddBasket(", 1)[1].split("private Border BasketLine(", 1)[0]
        self.assertIn("|| !CreationGearPhoneBasket.HasCurrentResourcesBinding(state.PendingDraft, state.Binding)", basket)
        self.assertIn("preview.IsEnabled = differs", basket)
        import xml.etree.ElementTree as ET
        for suffix in ("", ".de", ".es"):
            rows = ET.parse(ROOT / f"src/Chummer.Android/Resources/Localization/CreationFlowStrings{suffix}.resx").getroot()
            matches = [row.findtext("value") for row in rows.findall("data") if row.attrib["name"] == "Gear.BudgetChanged"]
            self.assertEqual(1, len(matches), suffix)
            self.assertTrue(matches[0].strip(), suffix)

    def test_saved_gear_continuation_is_read_only_and_uses_exact_contacts(self) -> None:
        coordinator = source(ROOT / "src/Chummer.Android/Native/RunnerSessionCoordinator.CreationPurchases.cs")
        continuation = coordinator.split("internal async Task<CreationGearContinuation?> PrepareCreationAfterGearPageAsync(", 1)[1]
        continuation = continuation.split("internal Task<CharacterCreationGearInteractionConfirmResult>", 1)[0]
        self.assertNotIn(".Confirm(", continuation)
        for guard in ("CreationGearPhoneAuthority.ReceiptMatches", "CreationGearPhoneAuthority.RefreshedStateMatches",
                      "CreationContactsPhoneAuthority.IsReady(state, display)", "IsCreationCatalogDisplayCurrent(display)",
                      "CharacterCreationFinalizationBlockers.SkillsDraftRequired", "LoadCreationSkillsForDisplay(display)",
                      "CreationSkillsPhoneAuthority.IsReady(requiredSkills, display)", "IsCreationSkillsStateCurrent(requiredSkills)"):
            self.assertIn(guard, continuation)
        page = source(PAGE)
        self.assertIn("await ContinueToNextAsync(appearance)", page)
        self.assertIn("navigation.NavigationStack.SequenceEqual(stack)", page)
        self.assertIn("navigation.RemovePage(this)", page)
        self.assertIn("_forwardLifetime?.Cancel()", page)
        self.assertNotIn('"creation-gear-reopen"', page)
        import xml.etree.ElementTree as ET
        for suffix in ("", ".de", ".es"):
            resource = ROOT / f"src/Chummer.Android/Resources/Localization/CreationFlowStrings{suffix}.resx"
            rows = list(ET.parse(resource).getroot().findall("data"))
            for key in ("Gear.ContinueNext", "Gear.OpeningNext", "Gear.NextUnavailable", "Gear.SkillsRequired"):
                matches = [row.findtext("value") for row in rows if row.attrib["name"] == key]
                self.assertEqual(1, len(matches), (suffix, key))
                self.assertTrue(matches[0].strip(), (suffix, key))

    def test_related_source_contracts_use_explicit_workspace_without_fallback(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            missing = Path(temporary) / "absent-workspace"
            for label, configured, expected in (
                ("explicit", str(WORKSPACE), WORKSPACE),
                ("explicit-missing", str(missing), missing),
                ("absent", None, ROOT.parent),
            ):
                with self.subTest(root=label), patch.dict(os.environ):
                    if configured is None:
                        os.environ.pop("CHUMMER_COMPLETE_ROOT", None)
                    else:
                        os.environ["CHUMMER_COMPLETE_ROOT"] = configured
                    for filename in (
                        "test_creation_gear_source_contract.py",
                        "test_creation_resources_source_contract.py",
                        "test_run_api36_sr5_before_run_edge_e2e_driver.py",
                    ):
                        with self.subTest(module=filename):
                            module = runpy.run_path(str(ROOT / "tests" / filename))
                            self.assertEqual(expected, module["WORKSPACE"])
                            if "PRESENTER" in module:
                                self.assertEqual(expected / "chummer-presentation", module["PRESENTATION_ROOT"])
                                if label == "explicit-missing":
                                    with self.assertRaises(FileNotFoundError):
                                        module["source"](module["PRESENTER"])
                            elif label != "absent":
                                hosted = module["driver"]
                                case = module["BeforeRunHostedDriverTests"](
                                    "test_source_graph_binds_typed_app_presentation_core_and_fixture"
                                )
                                with patch.object(hosted, "source_paths", wraps=hosted.source_paths) as paths:
                                    if label == "explicit-missing":
                                        with self.assertRaises(AssertionError):
                                            case.test_source_graph_binds_typed_app_presentation_core_and_fixture()
                                    else:
                                        case.test_source_graph_binds_typed_app_presentation_core_and_fixture()
                                paths.assert_called_once()
                                self.assertEqual(expected, paths.call_args.kwargs["workspace_root"])

    def test_catalog_render_does_not_reload_or_rehash_core(self) -> None:
        page = source(PAGE)
        render = page[page.index("protected override void Refresh()") : page.index("private void InitializeBasket(")]
        self.assertNotIn("_gear.Load(", render)
        self.assertNotIn("CreationGearPhoneAuthority.IsReady(", render)
        self.assertIn("await Coordinator.LoadCreationGearForDisplayAsync", page)
        self.assertIn("Coordinator.IsCreationCatalogDisplayCurrent(original)", render)
        self.assertIn('AutomationId = "creation-gear-loading"', render)

    def test_search_submission_releases_keyboard_before_filter_rebuild(self) -> None:
        page = source(PAGE)
        submit = page.split("search.SearchButtonPressed +=", 1)[1].split("};", 1)[0]
        self.assertLess(submit.index("search.Unfocus()"), submit.index("ApplyFilter(search.Text)"))

    def test_phone_consumes_typed_renderer_neutral_presenter(self) -> None:
        page = source(PAGE)
        presenter = source(PRESENTER)
        self.assertIn("interface ICharacterCreationGearInteractionPresenter", presenter)
        loader = source(ROOT / "src/Chummer.Android/Native/RunnerSessionCoordinator.cs")
        self.assertIn("var load = gear.Load(original)", loader)
        for call in (
            "Coordinator.LoadCreationGearForDisplayAsync(_gear, original, cancellationToken)",
            "gear.Prepare(original, reviewBasket)",
            "ConfirmCreationGearPurchaseAsync(_gear, _original, prepared)",
        ):
            self.assertIn(call, page)
        self.assertNotIn("XDocument", page)
        self.assertNotIn("XElement", page)
        self.assertNotIn("PackageCost *", page)
        self.assertNotIn("new CharacterCreationGearBudget", page)
        self.assertNotIn("new CharacterCreationGearLine", page)

    def test_catalog_shows_only_exact_core_eligible_rows(self) -> None:
        page = source(PAGE)
        for expression in (
            "state.Authority.Options",
            "option.IsSelectable",
            "option.PricingIsExact",
            "option.AvailabilityIsExact",
            "option.PackageCost",
            "option.PackageQuantity",
            "option.Availability",
            "option.Legality",
            "option.SourceBook",
            "option.Page",
            ".Where(IsCatalogOptionAvailable)",
            "option.Blockers.Count == 0",
        ):
            self.assertIn(expression, page)
        catalog = page.split("private void AddCatalog(", 1)[1].split("private void ApplyFilter(", 1)[0]
        self.assertNotIn("Gear.CatalogUnavailable", catalog)
        self.assertIn("Gear.AvailableCatalog", catalog)
        self.assertLess(catalog.index(".Where(IsCatalogOptionAvailable)"), catalog.index(".Skip(_catalogOffset)"))
        self.assertIn("return IsCatalogOptionAvailable(option)", page)
        for automation_id in (
            "creation-gear-page",
            "creation-gear-search",
            "creation-gear-catalog-range",
            "creation-gear-catalog-previous",
            "creation-gear-catalog-next",
            "-option-id",
            "-option-digest",
        ):
            self.assertIn(automation_id, page)

    def test_basket_is_stable_id_quantity_only_and_bounded(self) -> None:
        page = source(PAGE)
        self.assertIn("new CharacterCreationGearSelection(item.Key, item.Value)", page)
        self.assertIn("state.Authority.MaximumBasketLines", page)
        self.assertIn("state.Authority.MaximumQuantityPerLine", page)
        self.assertIn("current.Count <= maximumLines", page)
        self.assertIn("item.Value <= maximumQuantity", page)
        self.assertIn("OrderBy(item => item.Key, StringComparer.Ordinal)", page)

    def test_preview_and_explicit_confirm_are_separate_and_fail_closed(self) -> None:
        page = source(PAGE)
        for automation_id in (
            "creation-gear-preview",
            "creation-gear-preview-page",
            "creation-gear-preview-budget",
            "creation-gear-confirm",
            "creation-gear-confirm-authority",
            "creation-gear-confirm-receipt",
            "creation-gear-continue-next",
        ):
            self.assertIn(automation_id, page)
        coordinator = source(ROOT / "src/Chummer.Android/Native/RunnerSessionCoordinator.CreationPurchases.cs")
        self.assertIn("ExplicitlyConfirmed: true", coordinator)
        self.assertIn("CreationGearPhoneAuthority.PreparedMatches", page)
        self.assertIn("CreationGearPhoneAuthority.ReceiptMatches", page)
        after_gear = coordinator.split("PrepareCreationAfterGearPageAsync(", 1)[1].split(
            "PrepareSavedCreationGearNextPageAsync(", 1
        )[0]
        self.assertIn("CreationGearPhoneAuthority.RefreshedStateMatches(prepared, receipt, state)", after_gear)
        self.assertIn("await bound.LoadBeforeShellSyncAsync(owner, workspaceId, ct)", coordinator)
        self.assertEqual(1, coordinator.count("await SyncShellAsync(ct)"))
        self.assertNotIn("await _overview.LoadAsync(", page)
        self.assertIn("CharacterDocumentChanged", page)

    def test_physical_evidence_exposes_full_revision_and_digest_values(self) -> None:
        page = source(PAGE)
        for automation_id in (
            "creation-gear-binding-workspace-revision",
            "creation-gear-binding-content-revision",
            "creation-gear-binding-saved-revision",
            "creation-gear-binding-resources-draft-revision",
            "creation-gear-binding-raw-character-xml-digest",
            "creation-gear-binding-auxiliary-state-digest",
            "creation-gear-binding-resources-draft-digest",
            "creation-gear-binding-snapshot-digest",
            "creation-gear-preview-digest",
            "creation-gear-preview-state-snapshot-digest",
            "creation-gear-receipt-workspace-revision",
            "creation-gear-receipt-saved-revision",
            "creation-gear-receipt-resources-draft-revision",
            "creation-gear-receipt-raw-character-xml-digest",
            "creation-gear-receipt-command-digest",
            "creation-gear-receipt-draft-digest",
            "creation-gear-receipt-digest",
        ):
            self.assertIn(automation_id, page)

    def test_resources_entry_is_gated_by_confirmed_resources_and_typed_presenter(self) -> None:
        page = source(RESOURCES_PAGE)
        self.assertIn("state.PendingDraft is not null && _gear is not null", page)
        self.assertIn("Coordinator.PrepareSavedCreationResourcesNextPageAsync", page)
        coordinator = source(ROOT / "src/Chummer.Android/Native/RunnerSessionCoordinator.CreationPurchases.cs")
        continuation = coordinator.split("PrepareSavedCreationResourcesNextPageAsync(", 1)[1].split(
            "internal async Task<CreationGearContinuation?>", 1)[0]
        self.assertIn("CreationResourcesPhoneAuthority.IsReady(current, display)", continuation)
        self.assertIn("prepared.Ready", continuation)
        self.assertIn("new CreationGearPage(this, gear, _presenter, display, prepared.Load)", continuation)
        self.assertIn("creation-resources-open-gear", page)

    def test_dependency_injection_registers_real_typed_service(self) -> None:
        text = source(MAUI_PROGRAM)
        self.assertIn("AddSingleton<ICharacterCreationGearInteractionPresenter>", text)
        self.assertIn("provider.GetRequiredService<ICharacterCreationGearService>()", text)
        self.assertIn("provider.GetRequiredService<IOwnerBoundCharacterCreationGearService>()", text)
        self.assertNotIn("UnavailableCharacterCreationGear", text)

    def test_build_page_injects_gear_without_owning_another_navigation_stage(self) -> None:
        text = source(BUILD_PAGE)
        self.assertIn("ICharacterCreationGearInteractionPresenter? gearPresenter = null", text)
        self.assertIn("_gearPresenter = gearPresenter", text)
        self.assertRegex(
            text,
            r"new CreationResourcesPage\(\s*Coordinator,\s*_resourcesPresenter,"
            r"\s*_overviewPresenter,\s*_gearPresenter,\s*authority\)",
        )
        self.assertNotIn("CreationDashboardAuthorityPhase.Gear", text)

    def test_original_owner_background_read_and_known_commit_are_retained(self) -> None:
        page = source(PAGE)
        presenter = source(PRESENTER)
        coordinator = source(ROOT / "src/Chummer.Android/Native/RunnerSessionCoordinator.CreationPurchases.cs")
        preview = page.split("public sealed class CreationGearPreviewPage", 1)[1]
        read = preview.split("private sealed class BudgetRead", 1)[1].split("public CreationGearPreviewPage(", 1)[0]
        self.assertIn("new BudgetRead(Coordinator, _gear, _original, _prepared, _reviewState, _reviewBasket)", preview)
        self.assertLess(read.index("Completion = Task.Run("), read.index("coordinator.ReadCreationAuthority(original"))
        render = preview.split("protected override void Refresh()", 1)[1].split("private async Task ConfirmAsync()", 1)[0]
        self.assertNotIn("_gear.Load(", render)
        self.assertIn("!_submitted && !_loading && _ready && currentAuthority", render)
        self.assertIn("Coordinator.CanDisplayCreationPurchase(_original)", render)
        self.assertLess(preview.index("_receipt = receipt;"), preview.index("await ContinueToNextAsync(appearance);"))
        self.assertIn(
            "Coordinator.PrepareCreationAfterGearPageAsync(_gear,_original,prepared,_receipt!,lifetime.Token)",
            "".join(preview.split()),
        )
        self.assertIn("_preparedOwners.TryGetValue(prepared", presenter)
        self.assertIn("overview.DisplayOwnerContext != admitted.Stamp", presenter)
        self.assertIn("result.Outcome, prepared, receipt, null", presenter)
        self.assertIn("ConditionalWeakTable<object, CreationPurchaseAttempt>", coordinator)
        self.assertIn("Interlocked.CompareExchange(ref attempt.Started, 1, 0)", coordinator)
        self.assertIn("return NeedsReopen()", coordinator)


if __name__ == "__main__":
    unittest.main()
