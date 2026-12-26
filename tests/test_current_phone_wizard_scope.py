from pathlib import Path
import xml.etree.ElementTree as ET
import unittest


ROOT = Path(__file__).resolve().parents[1]
NATIVE = ROOT / "src" / "Chummer.Android" / "Native"
SCOPE = NATIVE / "CurrentPhoneWizardScope.cs"
BUILD = NATIVE / "BuildPage.cs"
CAREER_PAGE = NATIVE / "Sr5CareerWizardPage.cs"
LOCALIZATION = ROOT / "src" / "Chummer.Android" / "Resources" / "Localization"
NATIVE_COMPILE_CHECK = (
    ROOT
    / "tests"
    / "Chummer.Android.Native.CompileCheck"
    / "Chummer.Android.Native.CompileCheck.csproj"
)


def resource(path: Path, key: str) -> str:
    root = ET.parse(path).getroot()
    values = {
        node.attrib["name"]: node.findtext("value", default="")
        for node in root.findall("data")
    }
    return values[key]


def route_block(source: str, automation_id: str) -> str:
    marker = f'automationId: "{automation_id}"'
    end = source.index(marker)
    start = source.rfind("NativeTheme.NavigationRow(", 0, end)
    assert start >= 0
    return source[start : end + len(marker)]


class CurrentPhoneWizardScopeTests(unittest.TestCase):
    def test_scope_keeps_attribute_coverage_conditional_and_career_actions_explicit(self) -> None:
        source = SCOPE.read_text(encoding="utf-8")

        assert "CharacterCreationBuildMethods.Priority" in source
        assert "CharacterCreationBuildMethods.SumToTen" not in source
        assert "CharacterCreationBuildMethods.LifeModules" not in source
        # Only Resources is covered without the current attribute projection.
        _, ordinary, conditional = source.split("public static bool CoversCreationStage(")
        assert "CharacterCreationWizardStepIds.Resources" in ordinary
        assert "CharacterCreationWizardStepIds.Attributes" not in ordinary
        conditional = conditional.split("public static bool CoversCareerAction", 1)[0]
        for requirement in (
            "stepId == CharacterCreationWizardStepIds.Attributes",
            "rulesetId == RulesetDefaults.Sr5",
            "CoversCreationMethod(buildMethod)",
            "CanEdit: true",
            "Blockers.Count: 0",
            "HouseRules: null",
            "SeparateMagicPolicy: null",
            "BuildMethod: CharacterCreationBuildMethods.Priority",
            "HeritageSelection: { MetavariantSourceId: null }",
            "TalentSelection: { Magic: null, Resonance: null, Depth: null }",
        ):
            assert requirement in conditional
        for excluded_stage in (
            "Basics",
            "Foundation",
            "LifeModules",
            "Skills",
            "Qualities",
            "MagicResonance",
            "ContactsLifestyles",
            "IdentityStory",
        ):
            assert f"CharacterCreationWizardStepIds.{excluded_stage}" not in source

        covered_actions = {
            "AdvanceAttribute",
            "AdvanceActiveSkill",
            "BeforeRun",
            "Playtime",
            "ManageCalendarEntry",
        }
        actual_actions = {
            line.split("Sr5CareerWizardActionIds.", 1)[1].strip().rstrip(";")
            for line in source.splitlines()
            if "Sr5CareerWizardActionIds." in line
        }
        assert actual_actions == covered_actions


    def test_every_visible_uncovered_creation_route_is_marked_without_being_hidden(self) -> None:
        source = BUILD.read_text(encoding="utf-8")
        stages = source[source.index("private IReadOnlyDictionary<string, CreationBudgetRoute> AddWizardStages(") : source.index("private void AddCompletionBlockers(")]
        next_steps = source[source.index("private void AddLegalNextSteps(") : source.index("private static string? ProjectionStageBlocker(")]
        method = source[source.index("private CreationBudgetRoute AddCreationMethodRoute(") : source.index("private void AddFinalizationReviewAction(")]
        finalization = source[source.index("private void AddFinalizationReviewAction(") : source.index("private void AddCreationFinalizationStatus(")]

        assert (
            "canOpen&&!CurrentPhoneWizardScope.CoversCreationStage("
            "stage.StepId,snapshot.RulesetId,snapshot.BuildMethod,"
            "canOpenAttributes?attributes!.Value:null)"
        ) in "".join(stages.split())
        assert "detail = CurrentPhoneWizardScope.MarkExperimental(detail);" in stages
        assert "enabled: canOpen" in stages
        # Continue preserves the already-labelled exact stage/method route;
        # it must not calculate a second, conflicting scope/admission table.
        # Continue has already rejected null/non-admitted routes here.
        assert "route.Detail" in next_steps
        assert "routes.GetValueOrDefault(stepId)" in next_steps
        assert "? methodRoute" in next_steps
        assert "if (route?.CanOpen != true) continue;" in next_steps
        assert "canOpen && !CurrentPhoneWizardScope.CoversCreationMethod(snapshot.BuildMethod)" in method
        assert "detail = CurrentPhoneWizardScope.MarkExperimental(detail);" in method
        assert 'CurrentPhoneWizardScope.MarkExperimental(PhoneStrings.Get("CreationFinish", "Review and finish creation"))' in finalization


    def test_every_visible_uncovered_career_route_is_marked_without_being_hidden(self) -> None:
        build = BUILD.read_text(encoding="utf-8")
        for automation_id in (
            "build-career-quality",
            "build-career-skill-group",
            "build-career-specialization",
            "build-career-commerce",
            "build-career-vehicle-workshop",
        ):
            block = route_block(build, automation_id)
            assert "CurrentPhoneWizardScope.MarkExperimental(" in block

        page = CAREER_PAGE.read_text(encoding="utf-8")
        assert "!CurrentPhoneWizardScope.CoversCareerAction(action.ActionId)" in page
        assert "detail = CurrentPhoneWizardScope.MarkExperimental(detail);" in page
        family = page[page.index("void AddFamily(") : page.index("AddFamily(Sr5CareerWizardPhoneCatalog.RequireFamily(")]
        assert "Sr5CareerWizardPhoneCatalog.Actions.Any(" in family
        assert "action.FamilyId == family.FamilyId && !CurrentPhoneWizardScope.CoversCareerAction(action.ActionId)" in family
        assert "familyDetail = CurrentPhoneWizardScope.ContainsExperimentalRoutes(familyDetail)" in family
        assert "familyDetail," in family and "automationId: family.RouteId" in family
        assert "!CurrentPhoneWizardScope.CoversCareerAction(route.ActionId)" in page
        commerce = page[
            page.index("View commerceRoute = NativeTheme.NavigationRow(") :
            page.index("_body.Add(commerceRoute);")
        ]
        assert "CurrentPhoneWizardScope.MarkExperimental(" in commerce
        assert "enabled: canOpenCommerce" in commerce


    def test_experimental_route_marker_is_explicit_in_all_supported_languages(self) -> None:
        expected = {
            "WizardStrings.resx": "Experimental — not fully tested",
            "WizardStrings.de.resx": "Experimentell — noch nicht vollständig geprüft",
            "WizardStrings.es.resx": "Experimental — aún no verificado por completo",
        }
        for filename, phrase in expected.items():
            value = resource(LOCALIZATION / filename, "CurrentPhoneWizard.ExperimentalRoute")
            assert phrase in value
            # Compact, never clipped: keep the complete caller-supplied budget,
            # route explanation and the explicit experimental qualification.
            assert value == "{0} · " + phrase + "."
            assert len(value) <= 55
            assert "\n" not in value

    def test_family_marker_keeps_the_original_detail_and_is_brief(self) -> None:
        for locale, marker in (("", "experimental"), (".de", "experimentelle"), (".es", "experimentales")):
            value = resource(LOCALIZATION / f"WizardStrings{locale}.resx", "CurrentPhoneWizard.ContainsExperimentalRoutes")
            assert value.startswith("{0} · ") and value.count("{0}") == 1
            assert marker in value.lower() and len(value) <= 55

    def test_locked_method_copy_keeps_the_reason_and_next_action_concise(self) -> None:
        expected = {
            "CreationFlowStrings.resx": ("Attributes", "Locked", "next step"),
            "CreationFlowStrings.de.resx": ("Attribute", "gesperrt", "nächsten Schritt"),
            "CreationFlowStrings.es.resx": ("atributos", "Bloqueado", "siguiente paso"),
        }
        for filename, required in expected.items():
            value = resource(LOCALIZATION / filename, "Dashboard.MethodLocked")
            assert all(part in value for part in required)
            assert len(value) <= 80
            assert "\n" not in value

        source = (NATIVE / "CreationFlowStrings.cs").read_text(encoding="utf-8")
        assert '"creation-prerequisite-dependent-attributes-draft-exists"' in source
        assert resource(LOCALIZATION / "CreationFlowStrings.resx", "Dashboard.MethodLocked") in source
        assert resource(LOCALIZATION / "WizardStrings.resx", "CurrentPhoneWizard.ExperimentalRoute") in SCOPE.read_text(encoding="utf-8")

    def test_native_interaction_gate_embeds_wizard_localizations(self) -> None:
        project = NATIVE_COMPILE_CHECK.read_text(encoding="utf-8")
        for filename in (
            "WizardStrings.resx",
            "WizardStrings.de.resx",
            "WizardStrings.es.resx",
        ):
            assert (
                f'EmbeddedResource Include="../../src/Chummer.Android/'
                f'Resources/Localization/{filename}"' in project
            )


if __name__ == "__main__":
    unittest.main()
