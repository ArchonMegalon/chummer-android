"""Static UI/resource guards; these do not qualify a native Android build."""

from collections import Counter
from pathlib import Path
import re
import unittest
import xml.etree.ElementTree as ET


ROOT = Path(__file__).resolve().parents[1]
NATIVE = ROOT / "src/Chummer.Android/Native"
HOME = (NATIVE / "HomePage.cs").read_text(encoding="utf-8")
MAPPER = (NATIVE / "Sr5AmendReviewPresentation.cs").read_text(encoding="utf-8")
PAGE = HOME.split("internal sealed class RuleUpdateReviewPage", 1)[1].split("internal sealed class PortableRunnerReviewPage", 1)[0]


class Sr5AmendReviewContractTests(unittest.TestCase):
    def test_both_sr5_scopes_are_guarded_and_sr6_keeps_the_old_renderer(self):
        self.assertIn('string.Equals(ruleset, "sr5", StringComparison.Ordinal)', MAPPER)
        self.assertIn('Supports(review.Expected.Snapshot.Workspace.Document.RulesetId)', PAGE)
        self.assertIn('IsAmendOnly => _comparisonScope.IsAmendOnly', PAGE)
        self.assertIn('_sr5 && _comparison == 1', MAPPER)
        self.assertIn('CanConfirm => !_sr5 || _comparison == 0', MAPPER)
        self.assertIn('_comparisonScope.SelectComparison(_comparison.SelectedIndex)', PAGE)
        self.assertIn('_comparison.SelectedIndex = 0;', PAGE)
        self.assertIn('IsAmendOnly ? preview.AmendOnly : preview.Calculated', PAGE)
        self.assertIn('RuleUpdateReviewPresentation.Rows(preview, _view.SelectedIndex, section)', PAGE)
        self.assertIn('var rows = _visibleRows ??= (_sr5', PAGE)
        self.assertIn('Sr5AmendReviewPresentation.Rows(preview, _view.SelectedIndex, section, IsAmendOnly)', PAGE)
        self.assertIn('_summary.Text = _sr5 ? Sr5AmendReviewPresentation.Summary(preview, IsAmendOnly) : RuleUpdateReviewPresentation.Summary(preview)', PAGE)
        self.assertIn('_coverage.Text = _sr5 ? Sr5AmendReviewPresentation.SectionCoverage(preview, section, IsAmendOnly)', PAGE)
        self.assertIn(': RuleUpdateReviewPresentation.SectionCoverage(preview, section)', PAGE)
        self.assertIn('_sr5 ? Sr5AmendReviewPresentation.Revisions(preview) : RuleUpdateReviewPresentation.Revisions(preview)', PAGE)
        self.assertIn('if (!_sr5) body.Add(NativeTheme.Body(RuleUpdateReviewPresentation.Readable(preview.Explanation)))', PAGE)
        self.assertIn('amendOnly ? preview.AmendOnly : preview.Calculated', MAPPER)
        self.assertNotIn('with { Calculated', PAGE + MAPPER)
        self.assertNotIn('new CharacterRuleEffectComparisonDisplay', MAPPER)
        self.assertNotIn('new CharacterRuleEffectChange', MAPPER)
        self.assertIn('if (Comparison(preview, amendOnly) is not { } comparison)', MAPPER)
        self.assertIn('UnavailableReason(preview.AmendOnlyUnavailableReason)', MAPPER)

    def test_choice_and_stale_owner_guards_still_protect_every_entry(self):
        decision = HOME.split('internal sealed class RuleUpdateReviewDecision', 1)[1].split('internal sealed class RuleUpdateReviewPage', 1)[0]
        self.assertIn('explicitlyConfirmed && Review.IsDisplayCurrent && Review.CanConfirm', decision)
        self.assertIn('_confirm.IsEnabled = !_closing && _comparisonScope.CanConfirm && _decision.Review.CanConfirm', PAGE)
        self.assertIn('if (explicitlyConfirmed && confirmation is null) return;', PAGE)
        self.assertIn('keep.Clicked += async (_, _) => await FinishAsync(false)', PAGE)
        self.assertIn('confirm.Clicked += async (_, _) => await FinishAsync(true)', PAGE)
        self.assertIn('_decision.Choose(explicitlyConfirmed && _comparisonScope.IsConfirmationCurrent(confirmation) && (_portable?.IsCurrent ?? true))', ' '.join(PAGE.split()))
        self.assertIn('ReferenceEquals(selection, _selection)', MAPPER)
        self.assertIn('ReferenceEquals(Navigation.ModalStack.LastOrDefault(), this)', PAGE)
        self.assertIn('new RunnerReviewDisplay(review, page, () => page._decision.Choose(false), portable)', PAGE)
        self.assertIn('if (!_closing) _display?.Retire();', PAGE)
        self.assertIn('_ = FinishAsync(false);', PAGE)
        # Portable file, saved alternative, refused online review, confirmable online review.
        self.assertEqual(HOME.count('await RuleUpdateReviewPage.ShowAsync(Navigation,'), 4)
        for action in ('ConfirmAsync(', 'ConfirmOnlineAsync(', 'ConfirmPortableRunnerAsync(', 'RecoverAsync(', 'RetryAsync(', 'AdmissionDigest', 'SHA256', 'File.Write'):
            self.assertNotIn(action, MAPPER)
        self.assertNotIn('AmendOnly', decision)

    def test_switching_scope_discards_cached_rows_and_keeps_bounded_rendering(self):
        configure = PAGE.split('private void ConfigureComparison()', 1)[1].split('internal static async Task<bool> ShowAsync', 1)[0]
        self.assertIn('_page = 0;', configure)
        self.assertIn('_visibleRows = null;', configure)
        self.assertIn('_section.Items.Clear();', configure)
        handler = PAGE.split('_comparison.SelectedIndexChanged +=', 1)[1].split('_view.SelectedIndexChanged +=', 1)[0]
        self.assertIn('_portable?.IsCurrent ?? _decision.Review.IsDisplayCurrent', handler)
        self.assertIn('ConfigureComparison();', handler)
        self.assertIn('RenderRows();', handler)
        self.assertIn('RowsPerPage = 24', PAGE)
        self.assertIn('rows.Skip(start).Take(RowsPerPage)', PAGE)

    def test_typed_changes_unknowns_duplicates_and_equal_section_coverage(self):
        self.assertIn('comparison.Changes.Where(row => row.Section == section).Select(row => ChangeRow(row, amendOnly))', MAPPER)
        self.assertIn('change.AmbiguousIdentity', MAPPER)
        self.assertIn('value.Occurrence', MAPPER)
        self.assertIn('value.State != CharacterRuleEffectValueState.Known', MAPPER)
        self.assertIn('value.Number is { } number', MAPPER)
        self.assertIn('value.Flag is { } flag', MAPPER)
        self.assertIn('value.Text is { } text', MAPPER)
        self.assertIn('(comparison.Before, true), (comparison.After, false)', MAPPER)
        coverage = MAPPER.split('private static IEnumerable<RuleUpdateReviewRow> CoverageRows', 1)[1].split('internal static IEnumerable<RuleUpdateReviewRow> SourceRows', 1)[0]
        self.assertIn('foreach (var before in comparison.Before.Sections)', coverage)
        self.assertNotIn('.Changes', coverage)
        self.assertIn('section.Reasons.Count', coverage)
        self.assertNotIn('value.UnavailableReason', MAPPER)
        self.assertIn('index < projection.Reasons.Count', coverage)
        self.assertNotIn('projection.Reasons[index]', coverage)

    def test_complete_branch_inventory_keeps_identity_pairing_and_provenance(self):
        inventory = MAPPER.split('private static IEnumerable<RuleUpdateReviewRow> CompleteValueRows', 1)[1].split('private static IEnumerable<RuleUpdateReviewRow> CoverageRows', 1)[0]
        self.assertIn('(value.Entity, value.Metric, value.Qualifier)', inventory)
        self.assertIn('group.Select(value => value.Occurrence).Distinct().Skip(1).Any()', inventory)
        self.assertIn('!duplicateEntities.Contains(key.Item1) && oldRows.Length <= 1 && newRows.Length <= 1', inventory)
        self.assertIn('foreach (var row in oldRows)', inventory)
        self.assertIn('foreach (var row in newRows)', inventory)
        for field in ('ContentRevision', 'SavedRevision', 'ChosenRuleProfileId', 'SourceOrder', 'RequiredRulePacks', 'RequiredAssets', 'OrderedCustomSources'):
            self.assertIn('binding.' + field, MAPPER)
        self.assertIn('preview.NewLocalRevision', MAPPER)
        self.assertIn('calculated.Before.Binding.ContentRevision', MAPPER)
        self.assertIn('calculated.After.Binding.SavedRevision', MAPPER)
        self.assertIn('if (!amendOnly)\n            foreach (string effect in preview.Effects)', MAPPER)
        self.assertIn('() => DisplayName(effect)', MAPPER)
        self.assertIn('foreach (string source in comparison.SourceChanges)', MAPPER)
        self.assertIn('() => DisplayName(source)', MAPPER)

    def test_source_order_and_privacy_boundaries(self):
        sources = MAPPER.split('internal static IEnumerable<RuleUpdateReviewRow> SourceRows', 1)[1]
        self.assertIn('preview.Current', sources)
        self.assertIn('preview.Incoming', sources)
        self.assertIn('binding.OrderedCustomSources[index]', sources)
        self.assertIn('index + 1', sources)
        self.assertIn('source.Mode', sources)
        self.assertNotIn('OrderBy(', sources)
        for private_field in ('.OwnerId', '.WorkspaceId', '.Checksum', '.CharacterDigest', '.CaptureDigest', '.AdmissionDiagnostics'):
            self.assertNotIn(private_field, MAPPER)
        self.assertIn("relativePath.Split('/').Last()", MAPPER)
        self.assertIn('text.Any(char.IsControl)', MAPPER)
        self.assertIn('Text("HiddenDetail", "Detail unavailable")', MAPPER)
        self.assertIn('"amend-only-not-calculated" =>', MAPPER)
        self.assertNotRegex(MAPPER, r'_\s*=>\s*reason\b')

    def test_localization_keys_and_placeholders_match_in_all_three_catalogs(self):
        catalogs = []
        for suffix in ('', '.de', '.es'):
            path = ROOT / f'src/Chummer.Android/Resources/Localization/PhoneStrings{suffix}.resx'
            nodes = [node for node in ET.parse(path).getroot().findall('data') if node.attrib['name'].startswith('Sr5AmendReview')]
            names = [node.attrib['name'] for node in nodes]
            self.assertEqual(len(names), len(set(names)), suffix)
            catalogs.append({node.attrib['name']: node.findtext('value') for node in nodes})
        direct = set(re.findall(r'(?:Text|Format)\("(\w+)",', MAPPER))
        direct |= set(re.findall(r'Sr5AmendReviewPresentation\.(?:Text|Format)\("(\w+)",', PAGE))
        direct |= {'PhoneValue', 'IncomingValue', 'PhoneCopyValue', 'ChosenCopyValue'}
        sections = 'Attributes Skills Statistics Movement Traits Constraints Equipment Profile Metatypes Priorities Lifestyles Gear Qualities SkillCosts Traditions Streams Powers Spells ComplexForms Weapons Armor'.split()
        metrics = '''Total Unaugmented AllocatedBase AllocatedKarma AugmentedModifier Rating LearnedRating DicePool Attribute NativeLanguage SpecializationBonus
            Defense PhysicalLimit MentalLimit SocialLimit Essence Initiative InitiativeDice InitiativeBaseDice InitiativeModifier InitiativeDiceModifier InitiativeAdditiveDice
            WoundModifier PhysicalMaximum StunMaximum WoundThreshold PhysicalThreshold StunThreshold PhysicalRecovery StunRecovery OverflowModifier Pool
            Available Walk Run Sprint Selected SourceBook ParentMetatype SelectedMetatype Selection Modifier Condition Enabled Exclude AppliesToRating
            Minimum Maximum AugmentedMaximum PriorityCost KarmaCost RuleKarmaCost KarmaDelta BudgetTotal BudgetUsed BudgetRemaining Overspend
            PriorityNuyen KarmaInvestment NuyenFromKarma StartingNuyen PurchaseCost RemainingNuyen CarryoverLimit CarryoverExcess Quantity PackageQuantity UnitCost TotalCost Availability Legality
            PositiveKarma NegativeKarma KarmaRemaining KnowledgePoints KnowledgePointsUsed NativeLanguages PowerPoints RulePointCost Magic Resonance DrainPool FadePool
            ArmorRating ArmorCapacity CapacityUsed Encumbrance Accuracy Reach Damage AmmoRemaining RoundsPerAction'''.split()
        expected = {'Sr5AmendReview' + key for key in direct}
        expected |= {'Sr5AmendReviewSection' + key for key in sections}
        expected |= {'Sr5AmendReviewMetric' + key for key in metrics}
        for catalog in catalogs:
            self.assertEqual(expected, catalog.keys())
            for key, value in catalog.items():
                self.assertTrue(value and value.strip(), key)
                self.assertEqual(Counter(re.findall(r'\{\d+\}', value)), Counter(re.findall(r'\{\d+\}', catalogs[0][key])), key)
        self.assertIn('preview only', catalogs[0]['Sr5AmendReviewChoices'])
        self.assertIn('Saved rule alternatives', catalogs[0]['Sr5AmendReviewChoices'])


if __name__ == '__main__':
    unittest.main()
