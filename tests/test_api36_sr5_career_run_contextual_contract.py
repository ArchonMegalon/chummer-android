import json
import unittest
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]


class Sr5CareerRunContextualContractTests(unittest.TestCase):
    def test_career_navigation_does_not_load_catalogs_or_reconcile_checkpoints(self) -> None:
        native = ROOT / "src/Chummer.Android/Native"
        career = (native / "Sr5CareerWizardPage.cs").read_text(encoding="utf-8")
        commerce = (native / "Sr5CareerCommercePages.cs").read_text(encoding="utf-8")
        chooser = commerce.split("public sealed class Sr5CareerCyberwarePurchasePage", 1)[0]
        for source in (career, chooser):
            for lane in ("CyberwarePurchase", "CustomDrugRecipe", "VehicleWorkshop"):
                self.assertNotIn(f"Coordinator.LoadCareer{lane}()", source)
        self.assertIn("Coordinator.CanEnterCareerCommerce", career)
        for lane in ("CyberwarePurchase", "CustomDrugRecipe", "VehicleWorkshop"):
            self.assertIn(f"enabled: Coordinator.CanEnterCareer{lane}", chooser)

    def test_commerce_navigation_is_not_quote_or_mutation_authority(self) -> None:
        native = ROOT / "src/Chummer.Android/Native"
        coordinator = (native / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        navigation = coordinator.split("private bool HasSavedCareerCommerceContext", 1)[1]
        navigation = navigation.split("public Sr5CareerCyberwarePurchaseSnapshot LoadCareerCyberwarePurchase", 1)[0]
        for guard in ("State.WorkspaceId", "State.Profile?.Created == true",
                      "State.Rules?.GameEdition", "!State.IsDirty", "!IsBusy",
                      "State.ContentRevision > 0", "State.ContentRevision == State.SavedRevision",
                      "string.IsNullOrWhiteSpace(State.Error)"):
            self.assertIn(guard, navigation)
        for service in ("_careerCyberwarePurchaseService", "_careerCustomDrugRecipeService",
                        "_careerVehicleWorkshopService"):
            self.assertIn(f"{service} is not null", navigation)
        for call in (".Load(", ".Prepare(", ".Review(", ".Confirm(", ".Write(", ".Clear("):
            self.assertNotIn(call, navigation)
        for file, loader in (
            ("Sr5CareerCommercePages.cs", "CyberwarePurchase"),
            ("Sr5CareerCustomDrugRecipePages.cs", "CustomDrugRecipe"),
            ("Sr5CareerVehicleWorkshopPages.cs", "VehicleWorkshop"),
        ):
            page = (native / file).read_text(encoding="utf-8")
            if loader == "VehicleWorkshop":
                self.assertIn("Coordinator.LoadCareerVehicleWorkshop()", page)
            else:
                self.assertIn(f"Coordinator.LoadCareer{loader}Async(token, isCurrentPage)", page)
                self.assertNotIn(f"Coordinator.LoadCareer{loader}()", page)
                loading = (native / "RunnerSessionCoordinator.CommerceLoading.cs").read_text(
                    encoding="utf-8"
                )
                method = loading.split(f"LoadCareer{loader}Async(", 1)[1].split(";", 1)[0]
                self.assertIn("LoadCommerceAsync(", method)
                self.assertIn("cancellationToken, isCurrentPage)", method)
                self.assertIn("captured.ContentRevision == State.ContentRevision", method)
                self.assertIn("captured.SavedRevision == State.SavedRevision", method)
            self.assertIn("!snapshot.IsReady", page)
            self.assertIn("snapshot.Preparation is not", page)

    def test_table_load_preserves_ui_context_for_visual_refresh(self) -> None:
        table = (ROOT / "src/Chummer.Android/Native/Sr5TableWizardPage.cs").read_text(
            encoding="utf-8"
        )
        load_method = table.split(
            "private async Task LoadLatestAsync(", 1
        )[1].split("private void ClearBeforeRunConditionMonitor(", 1)[0]
        self.assertIn("return await _authority.LoadAsync(_lane, token);", load_method)
        self.assertRegex(load_method, r"await Coordinator\.ObserveTableWizardOpeningAsync\(\s*_lane, ReadOpeningAsync, cancellationToken\)")
        self.assertNotIn("ConfigureAwait(false)", load_method)
        cleanup = load_method.rsplit("finally", 1)[1]
        self.assertIn("if (version == Volatile.Read(ref _loadVersion))", cleanup)
        self.assertRegex(cleanup, r"_loading = false;\s+Refresh\(\);")

    def test_before_run_driver_semantics_are_typed_but_not_release_claimed(self) -> None:
        shell = (ROOT / "src/Chummer.Android/Native/PhoneShellPages.cs").read_text(
            encoding="utf-8"
        )
        table = (ROOT / "src/Chummer.Android/Native/Sr5TableWizardPage.cs").read_text(
            encoding="utf-8"
        )
        self.assertIn('automationId: "phone-table-before-run"', shell)
        self.assertIn("Sr5TableWizardLane.BeforeRun", shell)
        self.assertIn('"sr5-table-action-"', table)
        self.assertIn('"sr5-table-wizard-resume-review"', table)
        self.assertIn('"sr5-table-wizard-boundary"', table)

        inventory = json.loads(
            (
                ROOT
                / "docs/ANDROID_CHUMMER5_EDITABILITY_INVENTORY.generated.json"
            ).read_text(encoding="utf-8")
        )
        recognition = inventory["generationInputs"]["api36JourneyRecognition"]
        self.assertEqual("recognized", recognition["recognitionStatus"])
        self.assertEqual("not_executed", recognition["executionStatus"])
        self.assertEqual(
            [
                {
                    "route": "sr5-career/before-run",
                    "matrixJourney": "before-run-edge",
                    "gateStatus": "required",
                    "executionStatus": "not_executed",
                },
                {
                    "route": "sr5-career/playtime",
                    "matrixJourney": "playtime-short-burst",
                    "gateStatus": "required",
                    "executionStatus": "not_executed",
                },
            ],
            recognition["matrixJourneys"],
        )
        self.assertFalse(recognition["releaseClaim"])
        self.assertEqual(0, recognition["completionCountContribution"])

        workflow = (ROOT / ".github/workflows/api36-editing-e2e.yml").read_text(
            encoding="utf-8"
        )
        runner = (ROOT / "scripts/run-api36-editing-e2e-ci.sh").read_text(
            encoding="utf-8"
        )
        self.assertNotIn("phone-table-before-run", workflow)
        self.assertNotIn("phone-table-before-run", runner)
        self.assertIn("before-run-edge", workflow)
        self.assertIn("before-run-edge", runner)
        self.assertIn("playtime-short-burst", workflow)
        self.assertIn("playtime-short-burst", runner)
        self.assertIn("downtime-calendar", workflow)
        self.assertIn("downtime-calendar", runner)
        self.assertIn("after-run-settlement", workflow)
        self.assertIn("after-run-settlement", runner)

        after_run = inventory["generationInputs"]["afterRunSettlementJourneyRecognition"]
        self.assertEqual("sr5-after-run-settlement", after_run["journeyId"])
        self.assertEqual(
            [
                {
                    "route": "sr5-career/after-run/settlement",
                    "matrixJourney": "after-run-settlement",
                    "gateStatus": "required",
                    "executionStatus": "not_executed",
                }
            ],
            after_run["matrixJourneys"],
        )
        self.assertFalse(after_run["releaseClaim"])

    def test_contextual_scope_is_explicit_and_generic_mutation_is_absent(self) -> None:
        catalog = (
            ROOT / "src/Chummer.Android/Native/Sr5CareerRunCapabilityCatalog.cs"
        ).read_text(encoding="utf-8")
        for capability_id in (
            "before-run-edge",
            "before-run-loadout",
            "before-run-preparation",
            "before-run-contacts",
            "before-run-commitments",
            "after-run-karma",
            "after-run-nuyen",
            "after-run-heat",
            "after-run-notoriety",
            "after-run-public-awareness",
            "after-run-contacts",
            "after-run-injuries",
            "after-run-ammo",
            "after-run-loot",
            "after-run-expenses",
            "after-run-log",
        ):
            self.assertIn(f'"{capability_id}"', catalog)
        self.assertIn("Sr5CareerRunCapabilityStatus.ReadOnly", catalog)
        self.assertIn("no typed Core/Presentation mutation authority", catalog)
        self.assertIn("LabelKey", catalog)
        self.assertIn("AuthorityKey", catalog)
        self.assertIn("Sr5CareerFlowStrings.Text(LabelKey)", catalog)
        self.assertIn("Sr5CareerFlowStrings.Text(AuthorityKey)", catalog)
        self.assertNotIn("Dictionary<string, object", catalog)
        self.assertNotIn("generic edit", catalog.casefold())

    def test_career_commerce_follows_review_receipt_semantics_without_repin(self) -> None:
        page = (
            ROOT / "src/Chummer.Android/Native/Sr5CareerCommercePages.cs"
        ).read_text(encoding="utf-8")
        for automation_id in (
            "career-cyberware-purchase-source-route",
            "career-cyberware-purchase-grade-route",
            "career-cyberware-purchase-update-quote",
            "career-cyberware-purchase-review-diff",
            "career-cyberware-purchase-confirm",
            "career-cyberware-purchase-receipt",
            "career-cyberware-purchase-recovery-unknown",
        ):
            self.assertIn(f'"{automation_id}"', page)
        self.assertIn("Source availability", page)
        self.assertIn("Grade availability modifier", page)
        self.assertIn("No calendar entry is created and no time is advanced.", page)
        self.assertNotIn("BuildSectionPage", page)
        self.assertNotIn("OpenSectionAsync", page)
        self.assertIn("sr5-career-installed-gear-unavailable", page)
        self.assertIn("sr5-career-installed-implants-unavailable", page)

        workflow = (ROOT / ".github/workflows/api36-editing-e2e.yml").read_text(
            encoding="utf-8"
        )
        self.assertNotIn("career-cyberware-purchase-review-diff", workflow)

    def test_rated_cyberware_review_shows_player_facts_without_internal_identifiers(self) -> None:
        commerce = (
            ROOT / "src/Chummer.Android/Native/Sr5CareerCommercePages.cs"
        ).read_text(encoding="utf-8")
        purchase = commerce.split("public sealed class Sr5CareerCyberwarePurchasePage", 1)[1]
        purchase = purchase.split("public sealed class Sr5CareerCyberwareCatalogPage", 1)[0]
        for internal_value in (
            'Text("Saved revision")',
            "preparation.SettingsProfileId",
            "ShortDigest(preparation.",
            "ShortDigest(quote.",
            "ShortDigest(receipt.",
            "command.NewInstanceId",
            "command.NewExpenseId",
            "receipt.InstanceId",
            "receipt.ExpenseId",
        ):
            self.assertNotIn(internal_value, purchase)

        review = purchase.split("private void AddReviewDiff(", 1)[1]
        review = review.split("private void AddReceipt(", 1)[0]
        self.assertIn("PurchaseDescription(quote.Name, quote.Rating, quote.GradeName)", review)
        for fact in ("quote.ChargedCost", "preparation.AvailableNuyen + quote.NuyenDelta",
                     "quote.InstalledEssence", "quote.NewEssenceHoleRating", "command.ExpenseDate"):
            self.assertIn(fact, review)
        self.assertIn("Saves one implant and one nuyen expense together. Karma stays the same.", review)
        self.assertIn("No calendar entry is created and no time is advanced.", review)
        self.assertIn('Text("Review purchase")', purchase)
        self.assertIn("Coordinator.ReviewCareerCyberwarePurchase(snapshot)", purchase)
        self.assertIn("Buy {0} for {1}? Installed Essence: {2}.", purchase)
        self.assertIn("await Coordinator.RunOrdinaryCyberwarePurchaseAsync(snapshot)", purchase)
        # Core stores the hole in hundredths; show Essence units, not the storage rating.
        self.assertIn('(value.Value / 100m).ToString("0.##", CultureInfo.CurrentCulture)', purchase)

    def test_cyberware_receipt_uses_original_purchase_not_a_recomputed_quote(self) -> None:
        commerce = (
            ROOT / "src/Chummer.Android/Native/Sr5CareerCommercePages.cs"
        ).read_text(encoding="utf-8")
        receipt = commerce.split("private void AddReceipt(", 1)[1]
        receipt = receipt.split("private static string PurchaseDescription(", 1)[0]
        identity = commerce.split("private static string ReceiptPurchaseDescription(", 1)[1]
        identity = identity.split("private void AddRecoveryUnknown(", 1)[0]
        # Load can rebind the current selection and calculate a different quote.
        for current_purchase in ("snapshot.Quote", "snapshot.Selection"):
            self.assertNotIn(current_purchase, receipt + identity)
        for original_fact in (
            "preparation.CatalogDigest, receipt.CatalogDigest",
            "receipt.Selection.SourceId == receipt.SourceId",
            "receipt.Selection.GradeId == receipt.GradeId",
            "candidate.SourceId == receipt.SourceId",
            "candidate.Id == receipt.GradeId",
            "receipt.Selection.Rating",
            'Text("Grade unavailable")',
        ):
            self.assertIn(original_fact, identity)
        self.assertIn("receipt.PreviousAvailableNuyen + receipt.NuyenDelta", receipt)
        self.assertIn('Text("Not recorded on this receipt")', receipt)
        self.assertIn("preparation.ContentRevision == receipt.ContentRevision", receipt)
        self.assertIn("preparation.CharacterDigest, receipt.CharacterDigest", receipt)
        self.assertIn("A later saved change or starting another purchase ends this undo option.", receipt)
        self.assertIn("This closes the current receipt and ends undo for this purchase on this phone.", receipt)
        self.assertIn("Undo {0}? Remove the implant and its nuyen expense, refund {1}", receipt)
        for automation_id in ("career-cyberware-purchase-undo", "career-cyberware-purchase-reopen"):
            self.assertIn(f'"{automation_id}"', receipt)


if __name__ == "__main__":
    unittest.main()
