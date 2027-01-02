import re
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
NATIVE = ROOT / "src/Chummer.Android/Native"
LOCALIZATION = ROOT / "src/Chummer.Android/Resources/Localization"


class VehicleWorkshopCatalogSourceContractTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        source = (NATIVE / "Sr5CareerVehicleWorkshopPages.cs").read_text(encoding="utf-8")
        cls.catalogs = {
            "chassis": source.split("public sealed class Sr5CareerVehicleChassisPage", 1)[1]
            .split("public sealed class Sr5CareerVehicleModificationPage", 1)[0],
            "modifications": source.split("public sealed class Sr5CareerVehicleModificationPage", 1)[1]
            .split("public sealed class Sr5CareerVehicleWeaponMountsPage", 1)[0],
            "components": source.split("public sealed class Sr5CareerVehicleWeaponMountComponentPage", 1)[1],
        }

    def test_catalogs_never_render_engine_unsupported_diagnostics(self) -> None:
        for name, catalog in self.catalogs.items():
            with self.subTest(catalog=name):
                self.assertNotIn("UnsupportedReason", catalog)

    @staticmethod
    def block_after(source: str, marker: str) -> str:
        start = source.index("{", source.index(marker))
        depth = 1
        end = start + 1
        while depth:
            depth += (source[end] == "{") - (source[end] == "}")
            end += 1
        return source[start + 1:end - 1]

    def test_chassis_name_search_filters_the_whole_captured_catalog_without_rebuilding_input(self) -> None:
        chassis = self.catalogs["chassis"]
        captured = chassis.split("var catalog =", 1)[1].split("SearchBar search", 1)[0]
        self.assertIn("snapshot.Preparation.Chassis", captured)
        self.assertIn(".ToArray()", captured)
        self.assertNotIn("Take(", captured)
        results = self.block_after(chassis, "void RenderResults()")
        self.assertIn("search.Text?.Trim() ?? string.Empty", results)
        self.assertIn("candidate.Name.Contains(text, StringComparison.OrdinalIgnoreCase)", results)
        self.assertIn("catalog.Where(", results)
        self.assertNotIn("NativeTheme.SearchField", results)
        self.assertNotIn("_body.Clear()", results)
        self.assertNotIn("LoadCareerVehicleWorkshop", results)
        self.assertNotIn("LoadSelection", results)
        self.assertNotIn("Refresh()", results)
        changed = self.block_after(chassis, "search.TextChanged +=")
        self.assertIn("selectionPending || !CurrentCatalog()", changed)
        self.assertIn("args.NewTextValue ?? string.Empty, search.Text ?? string.Empty", changed)
        self.assertIn("RenderResults();", changed)
        self.assertIn("ScrollToAsync(0, 0, false)", changed)
        self.assertNotRegex(chassis, r"\.(?:Focus|Unfocus)\(")
        self.assertIn('SemanticProperties.SetDescription(search, Text("Search chassis by name"))', chassis)
        self.assertIn("layout.Add(_resultsScroll, 0, 1)", chassis)

    def test_chassis_batches_append_with_group_context_across_page_boundaries(self) -> None:
        chassis = self.catalogs["chassis"]
        size = int(re.search(r"const int ChassisBatchSize = (\d+);", chassis).group(1))
        self.assertTrue(1 <= size <= 30)
        batch = self.block_after(chassis, "void AppendBatch()")
        self.assertIn("Math.Min(shown + ChassisBatchSize, matches.Length)", batch)
        self.assertIn("for (; shown < end; ++shown)", batch)
        self.assertNotIn("_results.Clear()", batch)
        self.assertIn("shown == 0 ? null : matches[shown - 1]", batch)
        self.assertIn("previous.ProjectionStatus == CharacterVehicleWorkshopProjectionStatus.Exact", batch)
        self.assertIn("if (!exact && sectionStart)", batch)
        self.assertIn("if (sectionStart || previous!.Kind != chassis.Kind)", batch)
        self.assertIn('Text("No matching chassis.")', batch)
        self.assertIn('Format("Showing {0} of {1} chassis", shown, matches.Length)', batch)
        more = self.block_after(chassis, "more.Clicked +=")
        self.assertIn("!CurrentResults() || shown != expectedCount", more)
        self.assertIn("!ReferenceEquals(more.Parent, _results)", more)
        self.assertLess(more.index("return;"), more.index("_results.Remove(more)"))
        self.assertIn("AppendBatch();", more)

    def test_retained_chassis_callbacks_cannot_change_a_new_query_owner_or_admitted_selection(self) -> None:
        chassis = self.catalogs["chassis"]
        current = chassis.split("bool CurrentCatalog() =>", 1)[1].split("search.TextChanged +=", 1)[0]
        for check in (
            "render == _catalogRenderGeneration", "IsCurrentAppearanceGeneration(appearance)",
            "Navigation.ModalStack.Count == 0", "Navigation.NavigationStack.LastOrDefault(), this",
            "snapshot.WorkspaceId == entry.Runner.WorkspaceId", "Coordinator.IsCareerSocialEntryCurrent(entry)",
        ):
            self.assertIn(check, current)
        self.assertIn("!selectionPending && CurrentCatalog() && query == queryGeneration", chassis)
        self.assertLess(chassis.index("long query = ++queryGeneration"), chassis.index("_results.Clear();", chassis.index("void RenderResults()")))
        reset = self.block_after(chassis, "clearSearch = (_, _) =>")
        self.assertLess(reset.index("if (!CurrentResults()) return;"), reset.index("search.Text = string.Empty"))
        self.assertIn("clear.Clicked -= clearSearch", chassis)
        selection = self.block_after(chassis, "async () =>")
        self.assertLess(selection.index("if (!exact || !CurrentResults()) return;"), selection.index("selectionPending = true"))
        self.assertLess(selection.index("selectionPending = true"), selection.index("await runSelectionAction"))
        self.assertLess(selection.index("if (!CurrentCatalog() || query != queryGeneration) return;"),
                        selection.index("if (!updateSelection(snapshot.Selection with"))
        self.assertLess(selection.index("})) return;"), selection.index("await Navigation.PopAsync();"))
        self.assertEqual(chassis.count("CaptureSelectionAction(snapshot)"), 1)

    def test_selection_writes_carry_displayed_snapshot_and_page_guard_to_service(self) -> None:
        pages = (NATIVE / "Sr5CareerVehicleWorkshopPages.cs").read_text(encoding="utf-8")
        capture = self.block_after(pages, "CaptureSelectionAction(")
        self.assertIn("new Sr5CareerVehicleWorkshopSelectionAction(snapshot)", capture)
        check = capture.index("await Coordinator.CheckCareerVehicleSelectionAsync(entry, checking.Token)")
        recheck = capture.index("checking.IsCancellationRequested || !Current()", check)
        admit = capture.index("!admission.TryUse(current)", recheck)
        self.assertLess(admit, capture.index("if (Current()) await action(UpdateSelection)"))
        self.assertNotIn("LoadCareerVehicleWorkshop(", capture)
        self.assertEqual(pages.count("SetSelectionContent("), 6)
        self.assertIn("Coordinator.UpdateCareerVehicleWorkshopSelection(snapshot, selection, entry, Current)", capture)
        self.assertIn("await action(UpdateSelection)", capture)
        self.assertNotIn("Coordinator.UpdateCareerVehicleWorkshopSelection(snapshot.Selection", pages)
        coordinator = (NATIVE / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        bound = coordinator.split("internal Sr5CareerVehicleWorkshopSnapshot UpdateCareerVehicleWorkshopSelection(", 1)[1]
        bound = bound.split("public Sr5CareerVehicleWorkshopSnapshot ReviewCareerVehicleWorkshop()", 1)[0]
        self.assertIn("ApplyCareerVehicleWorkshopForm(displayed, entry, currentPage,", bound)
        self.assertIn("service => service.UpdateSelection(displayed, selection)", bound)
        self.assertNotIn("Task.Run", capture + bound)

    def test_chassis_search_preserves_source_identity_disabled_rows_and_core_gm_selection(self) -> None:
        chassis = self.catalogs["chassis"]
        self.assertIn(".OrderBy(candidate => candidate.ProjectionStatus != CharacterVehicleWorkshopProjectionStatus.Exact)", chassis)
        self.assertIn(".ThenBy(candidate => candidate.Kind)", chassis)
        self.assertIn(".ThenBy(candidate => candidate.Name, StringComparer.CurrentCultureIgnoreCase)", chassis)
        self.assertRegex(chassis, r'exact,\s*\$"career-vehicle-chassis-\{chassis.SourceId.Value:N\}"')
        for field in (
            "ChassisSourceId = chassis.SourceId", "CustomName = snapshot.Selection.CustomName",
            "GmAuthorityDigest = chassis.Posture == CharacterVehicleChassisPosture.GmApprovedCustom",
            "? chassis.GmAuthorityDigest", ": string.Empty", "Modifications = []", "WeaponMounts = []",
        ):
            self.assertIn(field, chassis)

    def test_catalog_copy_and_reasons_are_localized_with_matching_arguments(self) -> None:
        keys = set(re.findall(r'(?:Text|Format)\("([^"\n]+)"', "\n".join(self.catalogs.values())))
        reasons = {
            "This chassis is not available in the workshop.",
            "This modification is not available in the workshop.",
            "This component is not available in the workshop.",
            "Not compatible with the selected chassis",
            "Conflicts with another selected mount component",
        }
        self.assertTrue(reasons <= keys)
        for suffix in ("", ".de", ".es"):
            root = ET.parse(LOCALIZATION / f"Sr5CareerFlowStrings{suffix}.resx").getroot()
            entries = root.findall("data")
            values = {entry.get("name"): entry.findtext("value") for entry in entries}
            for key in keys:
                with self.subTest(locale=suffix or "en", key=key):
                    self.assertEqual(sum(entry.get("name") == key for entry in entries), 1)
                    self.assertTrue(values.get(key))
                    self.assertEqual(sorted(re.findall(r"\{\d+\}", key)),
                                     sorted(re.findall(r"\{\d+\}", values[key])))
            self.assertEqual(len({values[key] for key in reasons}), len(reasons))


if __name__ == "__main__":
    unittest.main()
