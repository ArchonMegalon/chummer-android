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
