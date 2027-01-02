global using Microsoft.Maui;

using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Rulesets;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Files;

using Chummer.Infrastructure.Workspaces;
using Chummer.Infrastructure.Xml;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static class Program
{
    private static async Task Main(string[] args)
    {
        // Start in player mode. Later disclosure tests deliberately exercise
        // the additional automation controls used by instrumented builds.
        var diagnostics = NativeTheme.TechnicalDetails(NativeTheme.Body("private id"), "player-details");
        if (diagnostics.IsVisible || diagnostics.Children.Count != 0)
            throw new InvalidOperationException("Player mode must omit the technical details button and content.");
        if (args is ["--first-saved-rest-page", var restContentRoot])
        {
            await AfterRunAuthorityHarness.RunFirstSavedRestPageRouteAsync(restContentRoot);
            return;
        }

        if (args is ["--rest-preview-progress", var progressRoot])
        {
            await AfterRunAuthorityHarness.RunRestPreviewProgressAsync(progressRoot);
            return;
        }

        if (args is ["--output-cancellation", var outputRoot])
        {
            await AfterRunAuthorityHarness.RunOutputCancellationAsync(outputRoot);
            return;
        }

        if (args is ["--direct-live-rest-page", var liveRestContentRoot])
        {
            await AfterRunAuthorityHarness.RunDirectLiveRestPageChainAsync(liveRestContentRoot);
            return;
        }

        if (args is ["--first-saved-rest-after-restart-page", var restartedRestContentRoot])
        {
            await AfterRunAuthorityHarness.RunFirstSavedRestAfterRestartPageRouteAsync(restartedRestContentRoot);
            return;
        }

        NativeTheme.TechnicalDetailsEnabled = true;

        if (args is ["--career-vehicle-workshop"])
        {
            await VehicleWorkshopOrdinaryConfirmationAsync();
            Console.WriteLine($"PASS {nameof(VehicleWorkshopOrdinaryConfirmationAsync)}");
            await VehicleWorkshopPresenterRecoveryAsync();
            Console.WriteLine($"PASS {nameof(VehicleWorkshopPresenterRecoveryAsync)}");
            await VehicleWorkshopPresenterRecoveryPageAsync();
            Console.WriteLine($"PASS {nameof(VehicleWorkshopPresenterRecoveryPageAsync)}");
            return;
        }

        if (args is ["--career-autosoft-same-name-reload", var autosoftReloadContentRoot, var autosoftReloadEvidence])
        {
            await AfterRunAuthorityHarness.RunCareerAutosoftSameNameReloadAsync(autosoftReloadContentRoot,
                autosoftReloadEvidence);
            return;
        }
        if (args is ["--career-custom-dose-feedback", var doseContentRoot])
        {
            await AfterRunAuthorityHarness.RunCustomDosePurchaseAsync(doseContentRoot);
            return;
        }
        if (args is ["--career-spirit-fettering-close", var fetteringContentRoot])
        {
            await AfterRunAuthorityHarness.RunCareerSpiritFetteringRuntimeAsync(fetteringContentRoot);
            return;
        }
        if (args is ["--career-free-sprite-return", var spriteReturnContentRoot])
        {
            await AfterRunAuthorityHarness.RunCareerFreeSpriteConversionAsync(spriteReturnContentRoot);
            return;
        }
        if (args is ["--career-focus-wait-feedback", var focusContentRoot])
        {
            await AfterRunAuthorityHarness.RunCareerFocusWaitFeedbackAsync(focusContentRoot);
            return;
        }
        if (args is ["--career-martial-wait-feedback", var martialContentRoot])
        {
            await AfterRunAuthorityHarness.RunCareerMartialWaitFeedbackAsync(martialContentRoot);
            return;
        }
        if (args is ["--sr5-career-adapsin", var adapsinRoot])
        {
            await AfterRunAuthorityHarness.RunCareerAdapsinAsync(adapsinRoot);
            return;
        }
        if (args is ["--sr6-career-attribute-content-root", _])
        {
            await AfterRunAuthorityHarness.RunSr6CareerAttributeAsync(args[1]);
            return;
        }
        if (args is ["--sr6-knowledge-content-root", _])
        {
            await AfterRunAuthorityHarness.RunSr6KnowledgeAsync(args[1]);
            return;
        }

        if (args is ["--career-magic-structured-casting", var structuredCastingContentRoot, var structuredCastingCaseDirectory])
        {
            await AfterRunAuthorityHarness.RunCareerMagicStructuredCastingAsync(structuredCastingContentRoot,
                structuredCastingCaseDirectory);
            return;
        }

        if (args is ["--career-magic-imported-grade" or "--career-magic-imported-grade-reopen"
            or "--career-magic-imported-grade-recover",
            var importedGradeContentRoot, var privateGradeCaseDirectory])
        {
            await AfterRunAuthorityHarness.RunCareerMagicImportedGradeAsync(importedGradeContentRoot, privateGradeCaseDirectory,
                reopen: args[0] == "--career-magic-imported-grade-reopen",
                recover: args[0] == "--career-magic-imported-grade-recover");
            return;
        }

        if (args is ["--career-magic-owned-effects", var effectsContentRoot])
        {
            await AfterRunAuthorityHarness.RunCareerMagicOwnedEffectsAsync(effectsContentRoot);
            return;
        }

        if (args is ["--rook-subjects"])
        {
            RookSubjectTests.Run();
            return;
        }
        if (args is ["--collection-toggle-labels"])
        {
            CollectionToggleLabelRuntimeTests.Run();
            return;
        }
        if (args is ["--spirit-fettered-save-feedback", var spiritContentRoot])
        {
            await AfterRunAuthorityHarness.RunSpiritFetteredSaveFeedbackAsync(spiritContentRoot);
            return;
        }
        if (args is ["--spirit-fettered-save-feedback", var filteredSpiritRoot, var spiritCase])
        {
            await AfterRunAuthorityHarness.RunSpiritFetteredSaveFeedbackAsync(filteredSpiritRoot, spiritCase);
            return;
        }
        if (args is ["--sr5-modular-mount-review", _])
        {
            await AfterRunAuthorityHarness.RunModularMountReviewAsync(args[1]);
            return;
        }
        if (args is ["--local-play-ammunition-departure"])
        {
            await AfterRunAuthorityHarness.RunAmmunitionPreviewDepartureAsync();
            return;
        }
        if (args is ["--local-play-armed-native", _])
        {
            await AfterRunAuthorityHarness.RunLocalNativeArmedPlayAsync(args[1]);
            return;
        }
        if (args is ["--local-play-armed-reviewed", _])
        {
            await AfterRunAuthorityHarness.RunLocalReviewedArmedPlayAsync(args[1]);
            return;
        }
        if (args is ["--local-play-armed-cancel-preview", _])
        {
            await AfterRunAuthorityHarness.RunLocalArmedCancelPreviewAsync(args[1]);
            return;
        }
        if (args is ["--local-play-armed-manual", _])
        {
            await AfterRunAuthorityHarness.RunLocalManualArmedPlayAsync(args[1]);
            return;
        }
        if (args is ["--local-play-armed-mixed", _])
        {
            await AfterRunAuthorityHarness.RunLocalManualArmedPlayAsync(args[1], mixedGear: true);
            return;
        }
        if (args is ["--local-play-armed-stun", _])
        {
            await AfterRunAuthorityHarness.RunLocalManualArmedPlayAsync(args[1], mixedGear: true, stunCondition: true);
            return;
        }
        if (args is ["--local-play-armed-import-refusal", _, _])
        {
            await AfterRunAuthorityHarness.RunArmedPlayImportRefusalAsync(args[1], File.ReadAllText(args[2]));
            return;
        }
        if (args is ["--local-play-hot-reentry", _, _])
        {
            await AfterRunAuthorityHarness.RunLocalPlayHotReentryAsync(args[1], args[2]);
            return;
        }
        if (args is ["--local-play-restart", _, _])
        {
            await AfterRunAuthorityHarness.RunLocalPlayRestartAsync(args[1], args[2]);
            return;
        }
        if (args is ["--local-play-restart-phase", _, _, _])
        {
            await AfterRunAuthorityHarness.RunLocalPlayRestartPhaseAsync(args[1], args[2], args[3]);
            return;
        }
        if (args is ["--sr6-life-path-reopen", _, _, _, _])
        {
            await AfterRunAuthorityHarness.RunSr6LifePathReopenAsync(args[1], args[2], args[3], args[4]);
            return;
        }

        if (args is ["--sr6-life-path-chapters", _])
        {
            await AfterRunAuthorityHarness.RunSr6LifePathChaptersAsync(args[1]);
            return;
        }
        if (args is ["--sr6-life-path-story", _])
        {
            await AfterRunAuthorityHarness.RunSr6LifePathStoryAsync(args[1]);
            return;
        }
        if (args is ["--local-play-no-effect", _])
        {
            await AfterRunAuthorityHarness.RunLocalPlayNoEffectAsync(args[1]);
            return;
        }
        if (args is ["--rcc-play-entry", _])
        {
            await AfterRunAuthorityHarness.RunRccPlayEntryAsync(args[1]);
            return;
        }
        if (args is ["--rcc-independent-setups"])
        {
            await RccIndependentSetupTests.RunAsync();
            return;
        }
        if (args is ["--loaded-drone-attack", _, _, "stock" or "amended" or "empty", _])
        {
            await LoadedDroneAttackRuntimeTests.RunAsync(args[1], args[2], typeof(Program).Assembly, args[3], args[4]);
            return;
        }
        if (args.Length == 3 && args[0] == "--drone-preview-content-root")
        {
            await DroneAttackPreviewRuntimeTests.RunAsync(args[1], File.ReadAllText(args[2]), typeof(Program).Assembly);
            return;
        }
        if (args is ["--action-button-styles"])
        {
            using var resources = new ProductionApplicationResources();
            ProductionApplicationResources.Verify();
            return;
        }
        if (args.Length == 2 && args[0] == "--before-run-rcc-saved-copy-content-root")
        {
            await AfterRunAuthorityHarness.RunBeforeRunRccSavedCopyPickerAsync(args[1]);
            return;
        }
        if (args.Length == 1 && args[0] == "--after-run-manual-proposal-progress")
        {
            await AfterRunAuthorityHarness.RunManualProposalProgressAsync();
            return;
        }
        if (args is ["--after-run-manual-contact-removal"])
        {
            await AfterRunAuthorityHarness.RunManualProposalProgressAsync(contactsOnly: true);
            return;
        }
        if (args.Length == 2 && args[0] == "--condition-receipt5412-content-root")
        {
            await AfterRunAuthorityHarness.RunConditionReceipt5412Async(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--automatic-saved-runner-sync")
        {
            await AfterRunAuthorityHarness.RunAutomaticSavedRunnerSyncAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--career-create-expense-outcomes-content-root")
        {
            await AfterRunAuthorityHarness.RunCareerCreateExpenseOutcomesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--career-numeric-input-content-root")
        {
            await AfterRunAuthorityHarness.RunCareerNumericInputAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--completion-source-recovery")
        {
            await AfterRunAuthorityHarness.RunCompletionSourceRecoveryAsync(args[1]);
            return;
        }

        if (args.Length == 6 && args[0] == "--native-import-feedback")
        {
            await AfterRunAuthorityHarness.RunNativeImportFeedback10865Async(args[1..]);
            return;
        }
        if (args.Length is 2 or 3 && args[0] == "--before-run-gear-copies-content-root")
        {
            await AfterRunAuthorityHarness.RunBeforeRunGearCopiesAsync(args[1], args.Length == 3 ? File.ReadAllText(args[2]) : null);
            return;
        }
        if (args.Length == 2 && args[0] == "--owned-gear-revision-content-root")
        {
            await AfterRunAuthorityHarness.RunOwnedGearRevisionAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--loadout-revision-refresh-content-root")
        {
            await AfterRunAuthorityHarness.RunLoadoutRevisionRefresh10819Async(args[1]);
            return;
        }
        if (args is ["--before-run-weapon-swap", var swapContentRoot, var swapFixture])
        {
            await AfterRunAuthorityHarness.RunOwnedWeaponSwap10858Async(swapContentRoot, File.ReadAllText(swapFixture));
            return;
        }
        if (args is ["--before-run-drone-autosoft", var autosoftContentRoot, var autosoftFixture])
        {
            await AfterRunAuthorityHarness.RunDroneAutosoft10888Async(autosoftContentRoot, File.ReadAllText(autosoftFixture));
            return;
        }
        if (args is ["--before-run-drone-autosoft-loadout", var loadoutContentRoot, var loadoutFixture])
        {
            await AfterRunAuthorityHarness.RunDroneAutosoftLoadout10928Async(loadoutContentRoot, File.ReadAllText(loadoutFixture));
            return;
        }
        if (args is ["--before-run-gear-recovery"])
        {
            BeforeRunGearRecoveryTests.Run();
            return;
        }
        if (args.Length == 4 && args[0] == "--before-run-rigger-read-content-root")
        {
            await AfterRunAuthorityHarness.RunBeforeRunRiggerReadsAsync(args[1],
                File.ReadAllText(args[2]), File.ReadAllText(args[3]));
            return;
        }
        if (args.Length == 2 && args[0] == "--life-module-centaur10691")
        {
            await AfterRunAuthorityHarness.RunLifeModuleMetatypeCoverageAsync(args[1], caseFilter: "Centaur", includeCentaur10691: true);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-augmentation-loadout-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationAugmentationLoadoutEntryAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-augmentation-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationAugmentationAsync(args[1]);
            return;
        }
        if (args.Length == 1 && args[0] == "--workspace-origin-trust10037")
        {
            WorkspaceOriginTrustBootstrap10037Tests.Run();
            return;
        }
        if (args.Length == 1 && args[0] == "--startup-timing9730")
        {
            AfterRunAuthorityHarness.RunStartupTimingDiagnostics9730();
            return;
        }
        if (args.Length == 2 && args[0] == "--life-module-suggestions9714-content-root")
        {
            await LifeModuleSuggestionTests.RunAsync();
            await AccountAiPreferenceTests.RunAsync();
            await AfterRunAuthorityHarness.RunLifeModuleSuggestionHttp9694Async();
            await AfterRunAuthorityHarness.RunAiPreferenceHttp9714Async();
            OriginDossierBookRuntimeTests.RunSuggestionProjection9694(args[1]);
            await OriginDossierBookRuntimeTests.RunSuggestionAcceptedTurn9714Async(args[1]);
            await AfterRunAuthorityHarness.RunSuggestionNationality9714Async(args[1]);
            await OriginDossierBookRuntimeTests.RunSuggestionUi9694Async(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--gear-return9645-content-root")
        {
            await AfterRunAuthorityHarness.RunGearReturn9645Async(args[1]);
            return;
        }
        if (args.Length == 5 && args[0] == "--gear-read9605-content-root")
        {
            await AfterRunAuthorityHarness.RunGearRead9605Async(args[1], args[2], args[3], args[4]);
            return;
        }
        if (args.Length == 2 && args[0] == "--gear-cancellation9605-content-root")
        {
            await AfterRunAuthorityHarness.RunGearCancellation9605Async(args[1]);
            return;
        }
        if (args.Length == 4 && args[0] == "--current-condition-client-content-root")
        {
            await AfterRunAuthorityHarness.RunCurrentConditionClient9590Async(args[1], args[2], args[3]);
            return;
        }
        if (args.Length == 4 && args[0] == "--current-condition-scope-content-root")
        {
            await AfterRunAuthorityHarness.RunCurrentConditionScope9600Async(args[1], args[2], args[3]);
            return;
        }
        if (args.Length == 2 && args[0] == "--before-run-lazy-catalog-content-root")
        {
            await AfterRunAuthorityHarness.RunBeforeRunLazyCatalog9590Async(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--before-run-edge-confirm-progress-content-root")
        {
            await AfterRunAuthorityHarness.RunBeforeRunEdgeConfirmProgressAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--before-run-navigation-content-root")
        {
            await AfterRunAuthorityHarness.RunBeforeRunNavigation9597Async(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--career-owner-unavailable-content-root")
        {
            await AfterRunAuthorityHarness.RunCareerOwnerUnavailableAsync(args[1]);
            return;
        }
        if (args.Length == 1 && args[0] == "--career-durable-save-feedback")
        {
            await CareerDurableSaveFeedbackTests.RunAsync();
            return;
        }
        if (args.Length == 2 && args[0] == "--implant-recovery-content-root")
        {
            await AfterRunAuthorityHarness.RunImplantRecoveryAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--before-run-purchase-content-root")
        {
            await AfterRunAuthorityHarness.RunBeforeRunPurchaseEntryAsync(args[1]);
            return;
        }
if (args is ["--first-saved-rest", var firstRestRoot])
{
    await AfterRunAuthorityHarness.RunFirstSavedRestAsync(firstRestRoot);
    return;
}

if (args is ["--pdf-runner-retry", var pdfRunnerRoot])
{
    await AfterRunAuthorityHarness.RunPdfRunnerRetryAsync(pdfRunnerRoot);
    return;
}

if (args is ["--saved-healing-outcome", var healingRoot])
{
    await AfterRunAuthorityHarness.RunSavedHealingOutcomeAsync(healingRoot);
    await AfterRunAuthorityHarness.RunReservationProofFeedbackAsync(healingRoot);
    return;
}

if (args is ["--reservation-proof-feedback", var reservationRoot])
{
    await AfterRunAuthorityHarness.RunReservationProofFeedbackAsync(reservationRoot);
    return;
}

if (args is ["--saved-drug-dose-retry-contract"])
{
    AfterRunAuthorityHarness.RunSavedDrugDoseRetryContract();
    return;
}
if (args is ["--saved-drug-dose-retry-content-root", _])
{
    AfterRunAuthorityHarness.RunSavedDrugDoseRetryContract();
    await AfterRunAuthorityHarness.RunSavedDrugDoseRetryPageAsync(args[1]);
    return;
}
if (args.Length == 2 && args[0] == "--saved-drug-dose-content-root")
{
    await AfterRunAuthorityHarness.RunSavedDrugDosePageAsync(args[1]);
    return;
}
if (args.Length == 2 && args[0] == "--career-contact-return-content-root")
{
    await AfterRunAuthorityHarness.RunCareerContactReturnAsync(args[1]);
    return;
}
if (args.Length == 2 && args[0] == "--before-run-contacts-content-root")
{
    await AfterRunAuthorityHarness.RunBeforeRunContactSelectionAsync(args[1]);
    return;
}
if (args.Length == 3 && args[0] == "--before-run-contacts-cloned-local")
{
    await AfterRunAuthorityHarness.RunBeforeRunContactSelectionAsync(args[1], args[2]);
    return;
}
        if (args.Length == 2 && args[0] == "--sustained-cancellation-content-root")
        {
            await AfterRunAuthorityHarness.RunSustainedCancellation9590Async(args[1]);
            return;
        }
        if (args.Length == 3 && args[0] == "--export-assassin-language-unread")
        {
            await AfterRunAuthorityHarness.ExportAssassinLanguageUnreadAsync(args[1], args[2]);
            return;
        }
        if (args.Length == 1 && args[0] == "--completion-profile-comparison")
        {
            AfterRunAuthorityHarness.RunProfileComparison8559();
            return;
        }
        if (args.Length == 2 && args[0] == "--completion-equipment-apply-content-root")
        {
            await AfterRunAuthorityHarness.RunCompletionAmmunition8547Async(args[1], verifyApply: true);
            return;
        }
        if (args.Length == 8 && args[0] == "--completion-equipment-reopen")
        {
            await AfterRunAuthorityHarness.ReopenEquipmentCareer8552Async(args[1], args[2], args[3], args[4], args[5], args[6], args[7]);
            return;
        }
        if (args.Length == 2 && args[0] == "--completion-ammunition-career-content-root")
        {
            await AfterRunAuthorityHarness.RunCompletionAmmunition8547Async(args[1], verifyCareer: true);
            return;
        }
        if (args.Length == 2 && args[0] == "--completion-ammunition-content-root")
        {
            await AfterRunAuthorityHarness.RunCompletionAmmunition8547Async(args[1]);
            return;
        }
        if (args.Length == 1 && args[0] == "--completion-identity-preservation")
        {
            AfterRunAuthorityHarness.RunIdentityPreservation8546();
            return;
        }
        if (args is ["--completion-face-native-content-root", var faceRoot])
        {
            await AfterRunAuthorityHarness.RunCompletionQualityFaceAsync(faceRoot);
            return;
        }
        if (args is ["--completion-grants-native-content-root", var grantsRoot])
        {
            await AfterRunAuthorityHarness.RunCompletionMagicFoundationCasesAsync(grantsRoot);
            return;
        }
        if (args is ["--completion-samurai-native-content-root", var samuraiRoot])
        {
            await AfterRunAuthorityHarness.RunCompletionQualitySamuraiAsync(samuraiRoot);
            return;
        }
        if (args is ["--completion-mage-native-content-root", var mageRoot])
        {
            await AfterRunAuthorityHarness.RunCompletionQualityMageAsync(mageRoot);
            return;
        }
        if (args is ["--completion-adept-native-content-root", var adeptRoot])
        {
            await AfterRunAuthorityHarness.RunCompletionQualityAdeptAsync(adeptRoot);
            return;
        }
        if (args is ["--completion-technomancer-native-content-root", var technomancerRoot])
        {
            await AfterRunAuthorityHarness.RunCompletionQualityTechnomancerAsync(technomancerRoot);
            return;
        }
        if (args is ["--completion-quality-native-content-root", var qualityRoot, var qualityCase] &&
            qualityCase is AfterRunAuthorityHarness.CompletionQualityEquippedSaveFlag
                or AfterRunAuthorityHarness.CompletionQualityApplyExpiryFlag
                or AfterRunAuthorityHarness.CompletionQualityPreparationExpiryFlag)
        {
            await AfterRunAuthorityHarness.RunCompletionQualityNative8539Async(qualityRoot, verifyDiagnostics: false,
                singleEquippedCase: qualityCase);
            return;
        }
        if ((args.Length == 2 || args.Length == 3 && args[2] is "--reuse-diagnostic-proof" or "--profile-source-accounting" or AfterRunAuthorityHarness.CompletionQualityEquippedOnlyFlag)
            && args[0] == "--completion-quality-native-content-root")
        {
            await AfterRunAuthorityHarness.RunCompletionQualityNative8539Async(args[1], verifyDiagnostics: args.Length == 2,
                profileSources: args.Length == 3 && args[2] == "--profile-source-accounting",
                equippedOnly: args.Length == 3 && args[2] == AfterRunAuthorityHarness.CompletionQualityEquippedOnlyFlag);
            return;
        }
        if (args.Length == 2 && args[0] == "--completion-quality-final-content-root")
        {
            await AfterRunAuthorityHarness.RunCompletionQualityFinal8535Async(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--career-journal729-recovery-content-root")
        {
            await AfterRunAuthorityHarness.RunCareerJournal729RecoveryCasesAsync(args[1]);
            return;
        }
        if (args.Length == 1 && args[0] == "--career-journal729-codec")
        {
            AfterRunAuthorityHarness.RunCareerJournal729CodecCases();
            AfterRunAuthorityHarness.RunCareerJournal729StrictWireCases();
            return;
        }
        if (args.Length == 2 && args[0] == "--career-magic721-content-root")
        {
            await AfterRunAuthorityHarness.RunCareerMagic721NativeAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--career-magic-core-persistence-content-root")
        {
            await AfterRunAuthorityHarness.RunCareerMagicCorePersistenceAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--career-deferred-echo-content-root")
        {
            await AfterRunAuthorityHarness.RunCareerDeferredEchoCorePersistenceAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--career-magic-content-root")
        {
            await AfterRunAuthorityHarness.RunCareerMagicNativeAsync(args[1]);
            return;
        }
        if (args.Length == 1 && args[0] == "--completion-round-retirement")
        {
            AfterRunAuthorityHarness.RunCompletionRoundRetirementCases();
            AfterRunAuthorityHarness.RunCompletionDraftCustodyCases();
            await AfterRunAuthorityHarness.RunIssuedPageUiTimerCasesAsync();
            return;
        }
        if (args is ["--completion-custody-cold-content-root", var coldRoot, "terminal"])
        {
            await AfterRunAuthorityHarness.RunCompletionTerminalRecoveryColdAsync(coldRoot);
            return;
        }
        if (args is ["--completion-custody-cold-content-root", var custodyRoot])
        {
            await AfterRunAuthorityHarness.RunCreationCompletionPaidDraftColdAsync(custodyRoot);
            await AfterRunAuthorityHarness.RunCompletionTerminalRecoveryColdAsync(custodyRoot);
            return;
        }
        if (args.Length == 1 && args[0] == "--native-completion-lifetime")
        {
            await AfterRunAuthorityHarness.RunNativeCompletionLifetime1494Async();
            return;
        }
        if (args.Length == 2 && args[0] == "--native-completion-intent-roundtrip-content-root")
        {
            await AfterRunAuthorityHarness.RunNativeIntentRoundtrip1480Async(args[1]);
            return;
        }
        if (args.Length == 3 && args[0] == "--native-completion-case-content-root")
        {
            await AfterRunAuthorityHarness.RunNativeCompletionCase577Async(args[1], args[2]);
            return;
        }
        if (args.Length == 2 && args[0] == "--native-completion-historical-content-root")
        {
            Console.WriteLine("START native577:historical-cold-comparisons");
            await AfterRunAuthorityHarness.RunNativeCompletionHistorical577Async(args[1]);
            Console.WriteLine("PASS native577:historical-cold-comparisons");
            return;
        }
        if (args.Length == 1 && args[0] == "--native-completion-result-transport")
        {
            Console.WriteLine("START native577:result-transport");
            await AfterRunAuthorityHarness.Native1349ResultTransportAsync();
            Console.WriteLine("PASS native577:result-transport");
            return;
        }
        if (args.Length == 3 && args[0] == "--creation-completion-hosted-draft-content-root"
            && args[2] == "--preview-custody-only")
        {
            await AfterRunAuthorityHarness.RunPreviewCustodyRecoveryAsync(args[1]);
            return;
        }
        if (args.Length == 3 && args[0] == "--creation-completion-hosted-draft-content-root"
            && args[2] == "--campaign-refusal-only")
        {
            await AfterRunAuthorityHarness.RunHostedCampaignRefusalAsync(args[1]);
            return;
        }
        if (args is ["--verify-troll-starter" or "--verify-troll-starter-albinism", var trollRoot])
        {
            await AfterRunAuthorityHarness.RunCreationStarterBuildAsync(
                trollRoot, albinism: args[0] == "--verify-troll-starter-albinism");
            return;
        }
        if (args is ["--verify-troll-albinism-ii-refusal", var albinismRoot])
        {
            await AfterRunAuthorityHarness.VerifyUnsupportedAlbinismPredicateAsync(albinismRoot);
            return;
        }
        if (args is ["--starter-plan-edits", var editedPlanRoot])
        {
            await AfterRunAuthorityHarness.RunStarterPlanEditsAsync(editedPlanRoot);
            return;
        }
        if (args is ["--starter-plan-comparison", var starterPlanRoot])
        {
            await AfterRunAuthorityHarness.RunStarterPlanComparisonAsync(starterPlanRoot);
            return;
        }

        if (args is ["--verify-rigger-preferences", var riggerRoot])
        {
            await AfterRunAuthorityHarness.RunRiggerPreferencesAsync(riggerRoot);
            return;
        }
        if (args is ["--verify-ownership-cold", var coldOwnerRoot])
        {
            await AfterRunAuthorityHarness.RunHostedColdPageOwnerChangeAsync(coldOwnerRoot);
            return;
        }

        if (args.Length == 2 && args[0] == "--creation-completion-hosted-draft-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationCompletionHostedDraftReopenAsync(args[1]);
            return;
        }

        if (args.Length == 2 && args[0] == "--native-completion-post-execution-content-root")
        {
            Console.WriteLine("START native completion post-execution checks");
            await AfterRunAuthorityHarness.RunNativeCompletionPostExecutionCasesAsync(args[1]);
            Console.WriteLine("PASS native completion post-execution checks");
            return;
        }
        if (args.Length == 2 && args[0] == "--native-completion-ai-content-root")
        {
            await AfterRunAuthorityHarness.RunNativeCompletionAiCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--native-completion-sourcebooks-content-root")
        {
            await AfterRunAuthorityHarness.RunNativeCompletionSourcebooks1408Async(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--native-completion-ai-recovery-content-root")
        {
            await AfterRunAuthorityHarness.RunNativeCompletionAiRecoveryAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--career-reputation-finish-content-root")
        {
            await AfterRunAuthorityHarness.RunReputationFinishAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--career-reputation-content-root")
        {
            foreach (var (name, run) in Chummer.Android.Sr5AfterRunReward.Tests.ReputationTests.Cases
                .Concat(Chummer.Android.Sr5AfterRunReward.Tests.ReputationTests.ViewCases))
            {
                await run();
                Console.WriteLine("PASS " + name);
            }
            await AfterRunAuthorityHarness.RunNativeReputationCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--after-run-reward-wizard-content-root")
        {
            await AfterRunAuthorityHarness.RunRewardWizardStagesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--career-calendar-wizard-content-root")
        {
            await AfterRunAuthorityHarness.RunCalendarWizardAsync(args[1]);
            await AfterRunAuthorityHarness.RunCalendarStaleReviewAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--downtime-training-read-retry-content-root")
        {
            await AfterRunAuthorityHarness.CheckTrainingReadRetryAsync(args[1]);
            await AfterRunAuthorityHarness.CheckTrainingRecoveryAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--career-learning-recovery-content-root")
        {
            await AfterRunAuthorityHarness.RunCareerLearningRecoveryAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--career-calendar-recovery-content-root")
        {
            await AfterRunAuthorityHarness.RunCalendarStaleReviewAsync(args[1]);
            return;
        }
        if (args.Length == 3 && args[0] == "--career-expense-feedback-content-root")
        {
            await AfterRunAuthorityHarness.RunCareerExpenseFeedbackAsync(args[1], args[2]);
            return;
        }
        if (args.Length == 3 && args[0] == "--career-economy-feedback-content-root")
        {
            await AfterRunAuthorityHarness.RunCareerEconomyFeedbackAsync(args[1], args[2]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-completion-recovery-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationCompletionRecoveryAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-completion-ui-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationCompletionPageAsync(args[1]);
            return;
        }
        if (args.Length == 3 && args[0] == "--creation-manual-loadout-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationCompletionPageAsync(args[1], args[2]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-completion-optional-karma-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationCompletionPageAsync(args[1], "optional-karma");
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-completion-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationCompletionCoordinatorAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-catalog-filters-content-root")
        {
            await AfterRunAuthorityHarness.RunCatalogFiltersAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--qualities-after-attributes-content-root")
        {
            await AfterRunAuthorityHarness.RunQualitiesAfterAttributesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-autosave-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationAutosaveAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-attribute-review-content-root")
        {
            await AfterRunAuthorityHarness.RunCompactAttributeReviewAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-basics-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationBasicsAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-reload-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationReloadAsync(args[1]);
            await CreationNavigationRefreshDefersUntilSuccessfulDepartureAsync();
            await CreationReleasedCleanupIsDeferredAndClickedPromotionWinsAsync();
            await RejectedCreationReleasePostRetainsLeaseForClickedAsync();
            await StaleCreationReleaseGenerationCannotCancelNewerPressAsync();
            await CancelledCreationNavigationPressFlushesExactlyOnceAsync();
            await FailedCreationNavigationFlushesExactlyOnceAsync();
            await ThrowingCreationNavigationIsContainedAndFlushesOnceAsync();
            await ThrowingCreationDepartureObservationCannotStrandLeaseAsync();
            await DuplicateCreationNavigationClickIsRejectedAsync();
            await CreationNavigationRefreshCoalescesTypedAndFinalizationCompletionsAsync();
            Console.WriteLine("PASS 10 existing Creation navigation lease regressions");
            return;
        }
        if (args.Length == 1 && args[0] == "--display-denial10780")
        {
            await DisplayDenial10780Tests.RunAsync();
            return;
        }
        if (args.Length == 1 && args[0] == "--native-problem-log")
        {
            await NativeProblemLogTests.RunAsync();
            await NativeProblemOutboxTests.RunAsync();
            await NativeProblemHttpTransportTests.RunAsync();
            await NativeProblemReporterTests.RunAsync();
            return;
        }
        if (args.Length == 2 && args[0] == "--origin-suggestions9653-content-root")
        {
            await OriginDossierBookRuntimeTests.RunSuggestedAnswers9653Async(args[1]);
            return;
        }
        if (args.Length == 1 && args[0] == "--origin-decision-guidance")
        {
            await OriginDossierBookRuntimeTests.RunDecisionGuidanceAsync();
            return;
        }
        if (args.Length == 1 && args[0] == "--phone-locale")
        {
            PhoneLocaleRuntimeTests.Run();
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-specialization-picker-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationSpecializationPickerAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-rank-correction-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationRankCorrectionAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-heritage-choices-content-root")
        {
            RookSubjectTests.Run();
            await AfterRunAuthorityHarness.RunPriorityChoiceGuidanceAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--private-stories-content-root")
        {
            await AfterRunAuthorityHarness.RunPrivateStoriesNavigationAsync(args[1]);
            return;
        }
        if (args.Length is 2 or 3 && args[0] == "--life-dashboard-guidance-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModuleDashboardGuidanceAsync(args[1], args.Length == 3 ? args[2] : null);
            return;
        }
        if (args is ["--local-adoption-startup", var startupContentRoot])
        {
            await AfterRunAuthorityHarness.RunLocalAdoptionRecoveryDisplayAsync(startupContentRoot);
            return;
        }

        if (args.Length == 2 && args[0] == "--local-runner-adoption-content-root")
        {
            await AfterRunAuthorityHarness.RunLocalRunnerAdoptionAsync(args[1]);
            return;
        }
        if (args is ["--after-run-page-cases"])
        {
            await AfterRunAuthorityHarness.RunNativePageCasesAsync();
            return;
        }
        if (args.Length == 1 && args[0] == "--settlement-apply-feedback")
        {
            await AfterRunAuthorityHarness.RunSettlementApplyFeedbackAsync();
            return;
        }
        if (args.Length == 1 && args[0] == "--settlement-review-result-check")
        {
            await AfterRunAuthorityHarness.RunSettlementReviewResultCheckAsync();
            // The final case permanently fences preferences in this process.
            await AfterRunAuthorityHarness.RunSettlementStorageFailureAsync();
            return;
        }
        if (args.Length == 1 && args[0] == "--native-action-departure")
        {
            await AfterRunAuthorityHarness.RunNativeActionDepartureAsync();
            return;
        }
        if (args.Length is 2 or 3 && args[0] == "--runner-deletion-content-root")
        {
            await AfterRunAuthorityHarness.RunRunnerDeletionAsync(args[1], args.Length == 3 ? args[2] : null);
            return;
        }
        if (args.Length == 1 && args[0] == "--origin-story-flow")
        {
            await OriginDossierBookRuntimeTests.RunStoryFlowAsync();
            return;
        }
        if (args.Length == 2 && args[0] == "--life-module-language-content-root")
        {
            await OriginDossierBookRuntimeTests.RunCanonicalLanguageFollowUpsAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--magic-budget-focus-content-root")
        {
            CreationMagicNativeRuntimeTests.RunBudgetFocus(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-attribute-save-feedback-content-root")
        {
            await AfterRunAuthorityHarness.RunAttributeSaveFeedbackAsync(args[1]);
            return;
        }
        if (args.Length is 2 or 3 && args[0] == "--creation-special-attributes-content-root")
        {
            await AfterRunAuthorityHarness.RunSpecialAttributesAsync(args[1], args.Length == 3 ? args[2] : null);
            return;
        }
        if (args.Length is 2 or 3 && args[0] == "--creation-quality-details-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationQualityDetailsAsync(args[1], args.Length == 3 ? args[2] : null);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-quality-methods-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationQualityMethodsAsync(args[1]);
            await AfterRunAuthorityHarness.RunCareerQualityChoicesAsync(args[1]);
            await AfterRunAuthorityHarness.RunCareerQualityAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--career-specialization-retry-content-root")
        {
            await AfterRunAuthorityHarness.RunSpecializationReadRetryAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--career-quality-slow-recovery")
        {
            await AfterRunAuthorityHarness.RunCareerQualitySlowRecoveryAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--career-quality-choices-content-root")
        {
            await AfterRunAuthorityHarness.RunCareerQualityChoicesAsync(args[1]);
            await AfterRunAuthorityHarness.RunCareerQualityAsync(args[1]);
            return;
        }
        if (args.Length is 2 or 3 && args[0] == "--creation-racial-quality-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationQualityDetailsAsync(args[1], args.Length == 3 ? args[2] : null,
                racialVision: true);
            return;
        }
        if (args.Length == 2 && args[0] == "--minimal-ui-content-root")
        {
            await AfterRunAuthorityHarness.RunMinimalUiAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--career-minimal-ui-content-root")
        {
            await AfterRunAuthorityHarness.RunCareerMinimalUiAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--career-entry-failure-content-root")
        {
            await AfterRunAuthorityHarness.RunCareerEntryFailureAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--career-quality-content-root")
        {
            await AfterRunAuthorityHarness.RunCareerQualityAsync(args[1]);
            return;
        }
        if (args.Length == 1 && args[0] == "--career-attribute-recovery")
        {
            await AfterRunAuthorityHarness.RunSr5AttributeRecoveryPageAsync();
            return;
        }
        if (args.Length == 1 && args[0] == "--career-knowledge-recovery")
        {
            await AfterRunAuthorityHarness.RunSr5KnowledgeRecoveryPageAsync();
            return;
        }
        if ((args.Length is 2 or 3) && args[0] == "--career-skill-discard-content-root")
        {
            await AfterRunAuthorityHarness.RunCareerSkillDiscardAsync(args[1], args.Length == 3 ? args[2] : null);
            return;
        }
        if ((args.Length is 2 or 3) && args[0] == "--career-group-discard-content-root")
        {
            await AfterRunAuthorityHarness.RunCareerSkillGroupDiscardAsync(args[1], args.Length == 3 ? args[2] : null);
            return;
        }
        if ((args.Length is 2 or 3) && args[0] == "--career-saved-profile-content-root")
        {
            await AfterRunAuthorityHarness.RunCareerSavedProfileAsync(args[1], args.Length == 3 ? args[2] : null);
            return;
        }
        if (args.Length == 2 && args[0] == "--mystic-readable-content-root")
        {
            CreationMagicNativeRuntimeTests.RunMysticReadability(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-gear-basket-render-content-root")
        {
            await AfterRunAuthorityHarness.RunGearBasketRenderingAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-dashboard-save-contention-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationDashboardSaveContentionAsync(args[1]);
            return;
        }
        if (args.Length == 5 && args[0] == "--creation-resources-saved-reopen-record")
        {
            await AfterRunAuthorityHarness.CheckSavedResourcesDashboardRecordAsync(args[1], args[2], args[3], args[4]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-resources-composite-save-content-root")
        {
            await AfterRunAuthorityHarness.RunCompositeResourcesSaveAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-resources-save-feedback-content-root")
        {
            await AfterRunAuthorityHarness.RunResourcesSaveFeedbackAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-resources-forward-content-root")
        {
            await AfterRunAuthorityHarness.RunResourcesForwardAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-gear-save-feedback-content-root")
        {
            await AfterRunAuthorityHarness.RunGearSaveFeedbackAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-gear-forward-content-root")
        {
            await AfterRunAuthorityHarness.RunGearForwardAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-continue-routes-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationContinueRoutesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-review-routes-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationReviewRoutesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-budget-ribbon-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationBudgetRibbonAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-skills-review-feedback-content-root")
        {
            await AfterRunAuthorityHarness.RunSkillGroupInlineFeedbackAsync(args[1]);
            await AfterRunAuthorityHarness.RunCreationSkillsReviewFeedbackAsync(args[1]);
            await AfterRunAuthorityHarness.RunCreationNativeLanguageEntryAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--life-module-completion-review-names-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModuleCompletionAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-final-review-names-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationFinalReviewNamesAsync(args[1]);
            return;
        }
        if (args.Length == 1 && args[0] == "--priority-rank-reasons")
        {
            await PriorityRankReasonsAreReadableAsync();
            await CanonicalPriorityAuthorityIsPhoneReadyAsync();
            Console.WriteLine("Priority rank reasons and admission regression passed.");
            return;
        }
        if (args.Length == 1 && args[0] == "--linked-character-journal")
        {
            await LinkedCharacterIntentJournalTests.RunAsync();
            await LinkedCharacterBindingTests.RunRecoveryHistoryReadCasesAsync();
            return;
        }
        if (args.Length == 1 && args[0] == "--linked-recovery-readability")
        {
            LinkedCharacterBindingTests.RunRecoveryReadabilityCases();
            return;
        }
        if (args.Length == 2 && args[0] == "--origin-editorial-refresh-content-root")
        {
            await AfterRunAuthorityHarness.RunOriginEditorialRefreshAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--origin-chapter-two-continue-content-root")
        {
            await AfterRunAuthorityHarness.RunOriginChapterTwoContinue9683Async(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--origin-language-reuse9682-content-root")
        {
            await OriginDossierBookRuntimeTests.RunMixedLanguageReuse9682Async(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--origin-choice-clarity9663-content-root")
        {
            await OriginDossierBookRuntimeTests.RunChoiceClarity9663Async(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--origin-illustration-acceptance-content-root")
        {
            await AfterRunAuthorityHarness.RunOriginIllustrationAcceptanceAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--origin-illustration-after-decision-content-root")
        {
            await AfterRunAuthorityHarness.RunOriginIllustrationAfterDecisionAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--origin-illustration-lost-ack-content-root")
        {
            await AfterRunAuthorityHarness.RunOriginIllustrationAcceptanceAsync(args[1], lostAcceptanceAfterCommit: true);
            return;
        }
        if (args.Length == 2 && args[0] == "--origin-illustration-legacy-consent-content-root")
        {
            await AfterRunAuthorityHarness.RunOriginIllustrationAcceptanceAsync(args[1], legacyConsent: true);
            return;
        }
        if (args.Length == 2 && args[0] == "--origin-illustration-read-recovery-content-root")
        {
            await AfterRunAuthorityHarness.RunOriginIllustrationAcceptanceAsync(args[1], transientReadBeforeCreation: true);
            await AfterRunAuthorityHarness.RunOriginIllustrationAcceptanceAsync(args[1], lostResultAfterCreation: true);
            await AfterRunAuthorityHarness.RunOriginIllustrationAcceptanceAsync(args[1], existingRemoteAdmission: true);
            return;
        }
        if (args.Length == 2 && args[0] == "--origin-successor-acceptance-content-root")
        {
            await AfterRunAuthorityHarness.RunOriginSuccessorAcceptanceAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--origin-reader-chapter-images-content-root")
        {
            await AfterRunAuthorityHarness.RunOriginReaderChapterImagesAsync(args[1]);
            return;
        }
        if (args.Length is 2 or 3 && args[0] == "--origin-reader-local-text-content-root")
        {
            await AfterRunAuthorityHarness.RunOriginReaderLocalTextAsync(args[1], args.Length == 3 ? args[2] : null);
            return;
        }
        if (args.Length == 2 && args[0] == "--origin-reader-automatic-content-root")
        {
            await AfterRunAuthorityHarness.RunOriginReaderLocalTextAsync(args[1], automatic: true);
            return;
        }
        if (args.Length == 2 && args[0] == "--origin-reader-recovered-sequence-content-root")
        {
            await AfterRunAuthorityHarness.RunOriginReaderLocalTextAsync(args[1], recoverUnreadSequence: true);
            return;
        }
        if (args.Length is 2 or 3 && args[0] == "--origin-reader-next-module-content-root")
        {
            await AfterRunAuthorityHarness.RunOriginReaderNextModuleAsync(args[1], args.Length == 3 ? args[2] : null);
            return;
        }
        if (args.Length == 2 && args[0] == "--life-module-linked-owner-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModuleLinkedOwnerStartAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--life-module-save-boundaries-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModuleToolbarSaveBoundariesAsync(args[1]);
            return;
        }
        if (args.Length == 1 && args[0] == "--origin-chapter-notifications")
        {
            await OriginChapterNotificationTests.RunAsync();
            await AfterRunAuthorityHarness.RunOriginChapterNotificationHttpCasesAsync();
            return;
        }
        if (args.Length == 1 && args[0] == "--origin-chapter-http")
        {
            await AfterRunAuthorityHarness.RunOriginChapterHttpCasesAsync();
            return;
        }
        if (args.Length == 1 && args[0] == "--origin-scene-http")
        {
            await AfterRunAuthorityHarness.RunOriginSceneHttpCasesAsync();
            return;
        }
        if (args.Length is 2 or 3 && args[0] == "--life-module-story-gate-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModuleCompletionStoryGateAsync(args[1], args.Length == 3 ? args[2] : null);
            return;
        }
        if (args.Length == 2 && args[0] == "--life-module-input-return-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModuleInputReturnAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--life-module-cyclopean-eye-effects-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModuleCyclopeanEyeEffects8583Async(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--life-module-variant-source-drift-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModuleVariantSourceDrift8618Async(args[1]);
            return;
        }
        if (args.Length is 2 or 3 && args[0] == "--life-module-racial-grants-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModuleRacialGrants8590Async(args[1], args.Length == 3 ? args[2] : null);
            return;
        }
        if (args.Length is 2 or 3 && args[0] == "--life-module-variant-coverage-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModuleVariantCoverage8589Async(args[1], args.Length == 3 ? args[2] : null);
            return;
        }
        if (args.Length == 2 && args[0] == "--life-module-pixie-profile-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModulePixieRoute10679Async(args[1], "Mundane", profilesOnly10679: true);
            return;
        }

        if (args.Length == 3 && args[0] == "--pixie-quality-source-probe10679")
        {
            await AfterRunAuthorityHarness.RunPixieQualitySourceProbe10679Async(args[1], args[2]);
            return;
        }

        if (args.Length == 3 && args[0] == "--life-module-pixie-route-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModulePixieRoute10679Async(args[1], args[2]);
            return;
        }

        if (args.Length == 2 && args[0] == "--life-module-pixie-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModulePixie9115Async(args[1]);
            return;
        }

        if (args.Length is 2 or 3 && args[0] == "--life-module-metatype-coverage-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModuleMetatypeCoverageAsync(args[1], caseFilter: args.Length == 3 ? args[2] : null);
            return;
        }
        if (args.Length == 2 && args[0] == "--life-module-wizard-flow-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModuleWizardFlowAsync(args[1]);
            return;
        }
        if (args.Length is 2 or 3 && args[0] == "--life-module-forward-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModuleCompletionForwardAsync(args[1], args.Length == 3 ? args[2] : null);
            return;
        }
        if (args.Length == 2 && args[0] == "--life-module-pages-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModuleCompletionPagesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--life-module-apprentice-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModuleApprenticePagesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--life-module-apprentice-career-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModuleApprenticePagesAsync(args[1], finishCareer: true);
            return;
        }
        if (args.Length == 2 && args[0] == "--life-module-exotic-skills-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModuleExoticSkillsAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--life-module-completion-content-root")
        {
            await AfterRunAuthorityHarness.RunLifeModuleCompletionAsync(args[1]);
            await AfterRunAuthorityHarness.RunLifeModuleCompletionPagesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--sr6-finalization-content-root")
        {
            await AfterRunAuthorityHarness.RunSr6FoundationAsync(args[1], finalizationOnly: true);
            return;
        }
        if (args.Length == 2 && args[0] == "--sr6-foundation-content-root")
        {
            await AfterRunAuthorityHarness.RunSr6FoundationAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--origin-illustrated-book-reopen")
        {
            OriginDossierBookRuntimeTests.ReopenIllustratedBook(args[1]);
            return;
        }
        if (args.Length == 1 && args[0] == "--origin-illustrated-book")
        {
            OriginDossierBookRuntimeTests.RunIllustratedBookStorage();
            return;
        }
        if (args.Length == 1 && args[0] == "--origin-draft-durability")
        {
            await OriginDossierBookRuntimeTests.RunDraftDurabilityAsync();
            return;
        }
        if (args.Length == 1 && args[0] == "--origin-book-continuity")
        {
            await OriginDossierBookRuntimeTests.RunAsync();
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-starting-cash-content-root")
        {
            await AfterRunAuthorityHarness.RunStartingCashPhonePagesAsync(args[1]);
            return;
        }
        if (args.Length == 3 && args[0] == "--creation-starting-cash-seed")
        {
            await AfterRunAuthorityHarness.ExportStartingCashSeedAsync(args[1], args[2]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-attributes-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationAttributesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-sum-to-ten-content-root")
        {
            await CreationProjectionSchedulingPrioritizesWizardAllocationAsync();
            await AfterRunAuthorityHarness.RunSumToTenFinalizationAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-priority-racial-content-root")
        {
            await AfterRunAuthorityHarness.RunPriorityRacialFinalizationAsync(args[1]);
            return;
        }
        if (args.Length is 2 or 3 && args[0] == "--creation-karma-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationKarmaAsync(args[1], args.Length == 3 ? args[2] : null);
            return;
        }
        if (args.Length == 1 && args[0] == "--creation-dashboard-render")
        {
            await CreationDashboardReadinessIsRenderScopedAsync();
            await ExactContactsEntryDoesNotRequireLifestyleReadinessAsync();
            await ExactTypedCreationAuthorityCanEnterItsUnstartedFinalizationDraftAsync();
            await ExactTypedCompletedStageEntryRequiresConsistentCompletionAsync();
            await ExactTypedCreationAuthorityCannotSelectAnotherDomainAsync();
            await ExactResourcesEditorCanReopenForCompositeRevalidationAsync();
            await ResourcesStageRehydrationRejectsEveryHostileAuthorityShapeAsync();
            Console.WriteLine("PASS creation dashboard render scope and exact typed entry guards");
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-purchase-refresh-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationPurchaseRefreshAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-entry-gear-content-root")
        {
            await ExactTypedCreationAuthorityCanEnterItsUnstartedFinalizationDraftAsync();
            await ExactTypedCompletedStageEntryRequiresConsistentCompletionAsync();
            await ExactTypedCreationAuthorityCannotSelectAnotherDomainAsync();
            await AfterRunAuthorityHarness.RunCreationEntryGearCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--native-build-method-content-root")
        {
            await AfterRunAuthorityHarness.RunNativeBuildMethodSelectionAsync(args[1]);
            return;
        }
        if (args.Length == 1 && args[0] == "--commerce-owner-stores")
        {
            CommerceSelectionRuntimeTests.VerifyProductionOwnerStores();
            await CommerceSelectionRuntimeTests.RunOwnerActionsAsync();
            return;
        }
        if (args.Length == 1 && args[0] == "--commerce-background")
        {
            await CommerceSelectionRuntimeTests.RunBackgroundAsync();
            return;
        }
        if (args.Length == 1 && args[0] == "--commerce-selection")
        {
            await CommerceSelectionRuntimeTests.RunAsync();
            return;
        }
        if (args.Length == 1 && args[0] == "--wizard-metric-layout")
        {
            await WizardMetricsReserveSpaceForLabelsAndWrapExactValuesAsync();
            Console.WriteLine("Wizard metric layout regression passed.");
            return;
        }
        if (args.Length == 1 && args[0] == "--career-commerce-navigation")
        {
            await CareerCommerceNavigationDoesNotLoadAuthoritiesAsync();
            Console.WriteLine("Career commerce navigation regression passed.");
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-bootstrap-production-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationBootstrapProductionOverviewAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-prerequisite-owner-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationPrerequisiteOwnerCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-prerequisite-parent-readiness-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationPrerequisiteParentReadinessCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-prerequisite-forward-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationPrerequisiteForwardCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-attribute-forward-content-root")
        {
            await AfterRunAuthorityHarness.RunAttributeForwardAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-draft-sliders-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationDraftSlidersAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-skills-forward-content-root")
        {
            await AfterRunAuthorityHarness.RunSkillsForwardAsync(args[1]);
            return;
        }
        if (args.Length == 3 && args[0] == "--creation-magic-forward-seed")
        {
            await AfterRunAuthorityHarness.RunMagicForwardAsync(args[1], "adept", args[2]);
            return;
        }
        if (args.Length is 2 or 3 && args[0] == "--creation-magic-forward-content-root")
        {
            await AfterRunAuthorityHarness.RunMagicForwardAsync(args[1], args.Length == 3 ? args[2] : null);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-qualities-forward-content-root")
        {
            await AfterRunAuthorityHarness.RunQualitiesForwardAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-prerequisite-proof-capture-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationPrerequisiteProofCaptureCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-resources-prerequisite-rebind-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationResourcesPrerequisiteRebindCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-finalization-admission-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationFinalizationAdmissionCasesAsync(args[1]);
            return;
        }
        if (args.Length == 1 && args[0] == "--creation-bootstrap-timing")
        {
            await CreationBootstrapObservationsAreOneShotAndRequireSuccessfulStateAsync();
            await AuthoritativeCreateReusesExactlyOnePresenterShellSyncAsync();
            await AmbiguousOrFailedCreateRetainsFullAndroidShellSyncAsync();
            Console.WriteLine("Creation bootstrap timing observation tests passed: 3");
            return;
        }
        if (args.Length == 2 && args[0] == "--issued-arm-condition-pages-content-root")
        {
            await AfterRunAuthorityHarness.RunIssuedArmConditionPageCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--arm-condition-owner-diagnostic-content-root")
        {
            await AfterRunAuthorityHarness.RunArmConditionOwnerDiagnosticAsync(args[1]);
            return;
        }
        if (args.Length == 1 && args[0] == "--native-dialog-busy")
        {
            await AfterRunAuthorityHarness.RunNativeDialogBusyCaseAsync();
            return;
        }
        if (args.Length == 2 && args[0] == "--android-catalog-sequencing-content-root")
        {
            await AfterRunAuthorityHarness.RunAndroidCatalogSequencingCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--android-online-review-content-root")
        {
            await AfterRunAuthorityHarness.RunOnlineRunnerReviewCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--android-continuation-native-content-root")
        {
            await AfterRunAuthorityHarness.RunAndroidContinuationNativeCasesAsync(args[1]);
            return;
        }
        if (args.Length == 1 && args[0] == "--completion-round-transport")
        {
            await AfterRunAuthorityHarness.RunCompletionRoundHttpCasesAsync();
            return;
        }

        if (args is ["--sr5-runner-changes"])
        {
            Chummer.Android.Native.InteractionTests.Sr5AmendReviewTests.Run();
            await Sr5RunnerHistoryTests.RunAsync();
            return;
        }
        if (args.Length == 1 && args[0] == "--android-continuation-transport")
        {
            await AfterRunAuthorityHarness.RunAndroidContinuationTransportCasesAsync();
            return;
        }
        if (args.Length == 1 && args[0] == "--android-continuation-roaming")
        {
            await AfterRunAuthorityHarness.RunAndroidContinuationRoamingCasesAsync();
            return;
        }
        if (args.Length == 2 && args[0] == "--shell-inbound-owner-admission-content-root")
        {
            await AfterRunAuthorityHarness.RunShellInboundOwnerAdmission9852Async(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--account-resume-admission-content-root")
        {
            await AfterRunAuthorityHarness.RunAccountResumeAdmissionCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--android-account-owner-content-root")
        {
            await AfterRunAuthorityHarness.RunAndroidAccountOwnerCasesAsync(args[1]);
            await AfterRunAuthorityHarness.RunInitialPhoneRouteCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--local-roster-metadata-content-root")
        {
            await AfterRunAuthorityHarness.RunLocalRosterMetadataStartupAsync(args[1]);
            await AfterRunAuthorityHarness.RunLocalRosterMetadataRestartAsync(args[1]);
            return;
        }
        if (args.Length == 4 && args[0] == "--startup-saved-roster-content-root")
        {
            await AfterRunAuthorityHarness.RunSavedRosterStartupAsync(args[1], args[2], args[3]);
            return;
        }
        if (args.Length == 2 && args[0] == "--startup-shell-reuse-content-root")
        {
            await AfterRunAuthorityHarness.RunStartupShellReuseAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--home-startup-feedback-content-root")
        {
            await AfterRunAuthorityHarness.RunHomeStartupFeedbackAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--home-startup-recovery-content-root")
        {
            await AfterRunAuthorityHarness.RunHomeStartupRecoveryAsync(args[1]);
            await AfterRunAuthorityHarness.RunHomeStartupFeedbackAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--home-transition-feedback-content-root")
        {
            await AfterRunAuthorityHarness.RunHomeRunnerActionAsync(args[1]);
            await AfterRunAuthorityHarness.RunHomeSavedRosterLayoutAsync(args[1]);
            await AfterRunAuthorityHarness.RunHomeStartupFeedbackAsync(args[1]);
            await AfterRunAuthorityHarness.RunHomeTransitionFeedbackAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--startup-owner-recovery-content-root")
        {
            await AfterRunAuthorityHarness.RunStartupOwnerRecoveryAsync(args[1]);
            return;
        }
        if (args is ["--sr5-amended-attribute"])
        {
            await AfterRunAuthorityHarness.RunSr5AmendedAttributeRouteAsync();
            return;
        }
        if (args is ["--empty-runner-create", var emptyRunnerRoot])
        {
            await AfterRunAuthorityHarness.RunEmptyRunnerCreateGuardsAsync(emptyRunnerRoot);
            await AfterRunAuthorityHarness.RunEmptyLocalFirstSaveOfflineReopenAsync(emptyRunnerRoot);
            return;
        }
        if (args.Length == 2 && args[0] == "--initial-phone-route-content-root")
        {
            await AfterRunAuthorityHarness.RunInitialPhoneRouteCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--account-erasure-owner-content-root")
        {
            await AfterRunAuthorityHarness.RunAccountErasureOwnerCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--persistence-owner-content-root")
        {
            await AfterRunAuthorityHarness.RunPersistenceOwnerCasesAsync(args[1]);
            await AfterRunAuthorityHarness.RunArmConditionOwnerDiagnosticAsync(args[1]);
            await AfterRunAuthorityHarness.RunIssuedArmConditionPageCasesAsync(args[1]);
            await AfterRunAuthorityHarness.RunDamageJournalAccountCasesAsync(args[1]);
            await AfterRunAuthorityHarness.RunDamageReviewOwnerDispatchCasesAsync(args[1]);
            await AfterRunAuthorityHarness.RunDamageSaveReceiptCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--damage-picker-refresh-content-root")
        {
            await AfterRunAuthorityHarness.RunDamagePickerRefresh10813Async(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--damage-correction-contract-content-root")
        {
            await AfterRunAuthorityHarness.RunDamageCorrectionContractAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--damage-journal-account-content-root")
        {
            await AfterRunAuthorityHarness.RunDamageJournalAccountCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--damage-overflow-authority-content-root")
        {
            await AfterRunAuthorityHarness.RunDamageOverflowAuthorityCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--damage-review-owner-dispatch-content-root")
        {
            await AfterRunAuthorityHarness.RunDamageReviewOwnerDispatchCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--damage-save-receipt-content-root")
        {
            await AfterRunAuthorityHarness.RunDamageSaveReceiptCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-bootstrap-owner-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationBootstrapOwnerCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-contacts-readable-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationContactsReadabilityAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-contacts-owner-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationContactsOwnerCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-contacts-forward-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationContactsForwardAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-contacts-bootstrap-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationContactsBootstrapCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-contacts-readiness-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationContactsReadinessCasesAsync(args[1]);
            return;
        }
        if (args.Length == 3 && args[0] == "--export-contacts-pending-seed")
        {
            await AfterRunAuthorityHarness.ExportStartingCashSeedAsync(args[1], args[2], contactsPending: true);
            return;
        }
        if (args.Length == 3 && args[0] == "--export-contacts-resources-pending-seed")
        {
            await AfterRunAuthorityHarness.ExportStartingCashSeedAsync(args[1], args[2], resourcesPending: true);
            return;
        }
        if (args.Length == 2 && args[0] == "--collection-owner-content-root")
        {
            await AfterRunAuthorityHarness.RunCollectionOwnerCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-finalization-owner-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationFinalizationOwnerCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-finalization-forward-content-root")
        {
            await AfterRunAuthorityHarness.RunCreationFinalizationForwardAsync(args[1]);
            return;
        }
        if (args.Length == 1 && args[0] == "--tablet-inspector-binding")
        {
            await TabletInspectorBindingTests.RunAsync();
            return;
        }
        if (args.Length == 2 && args[0] == "--linked-character-runtime-content-root")
        {
            await AfterRunAuthorityHarness.RunLinkedCharacterNativeRuntimeCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--linked-owner-aba-publication-content-root")
        {
            await AfterRunAuthorityHarness.RunLinkedOwnerAbaPublicationCasesAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--linked-stale-display-owner-content-root")
        {
            await AfterRunAuthorityHarness.RunLinkedStaleDisplayOwnerCaptureCaseAsync(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--magic-rereview-runtime-content-root")
        {
            CreationMagicNativeRuntimeTests.RunMagicReReview(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--skills-rereview-runtime-content-root")
        {
            CreationMagicNativeRuntimeTests.RunSkillsReReview(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-magic-runtime-content-root")
        {
            CreationMagicNativeRuntimeTests.Run(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-magic-checkpoint-content-root")
        {
            CreationMagicNativeRuntimeTests.RunCheckpointRecovery(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--creation-sum-to-ten-magic-content-root")
        {
            CreationMagicNativeRuntimeTests.RunSumToTen(args[1]);
            return;
        }
        if (args.Length is 2 or 3 && args[0] == "--creation-sum-to-ten-career-content-root")
        {
            CreationMagicNativeRuntimeTests.RunSumToTen(args[1], finishCareer: true,
                onlyTalent: args.Length == 3 ? args[2] : null);
            return;
        }
        if (args.Length == 3 && args[0] == "--creation-sum-to-ten-magic-seed")
        {
            CreationMagicNativeRuntimeTests.ExportSumToTenMagicSeed(args[1], args[2]);
            return;
        }
        if (args.Length == 3 && args[0] == "--creation-mystic-magic-seed")
        {
            CreationMagicNativeRuntimeTests.ExportMysticMagicSeed(args[1], args[2]);
            return;
        }
        if (args.Length != 0 && (args.Length != 2 || args[0] != "--after-run-runtime-content-root"))
            throw new ArgumentException("Expected --after-run-runtime-content-root followed by an explicit Core content directory.");
        (string Name, Func<Task> Run)[] tests =
        [
            (nameof(CollectionToggleLabelRuntimeTests.Run), () =>
            {
                CollectionToggleLabelRuntimeTests.Run();
                return Task.CompletedTask;
            }),
            (nameof(AfterRunAuthorityHarness.RunNativeActionDepartureAsync), AfterRunAuthorityHarness.RunNativeActionDepartureAsync),
            (nameof(WizardMetricsReserveSpaceForLabelsAndWrapExactValuesAsync), WizardMetricsReserveSpaceForLabelsAndWrapExactValuesAsync),
            (nameof(TabletInspectorBindingTests.RunAsync), TabletInspectorBindingTests.RunAsync),
            (nameof(SettlementRecoveryUsesActualNativeAndCoreAssembliesAsync), SettlementRecoveryUsesActualNativeAndCoreAssembliesAsync),
            (nameof(AfterRunAuthorityHarness.RunNativePageCasesAsync), AfterRunAuthorityHarness.RunNativePageCasesAsync),
            (nameof(AfterRunAuthorityHarness.RunSettlementReviewResultCheckAsync), AfterRunAuthorityHarness.RunSettlementReviewResultCheckAsync),
            (nameof(AfterRunAuthorityHarness.RunNativeDialogBusyCaseAsync), AfterRunAuthorityHarness.RunNativeDialogBusyCaseAsync),
            (nameof(QueuedOlderUnfocusedCannotOverwriteActionInputAsync), QueuedOlderUnfocusedCannotOverwriteActionInputAsync),
            (nameof(StaleGenerationAndSameIdShapeChangesFailClosedAsync), StaleGenerationAndSameIdShapeChangesFailClosedAsync),
            (nameof(ReadOnlyTransitionFailsClosedAsync), ReadOnlyTransitionFailsClosedAsync),
            (nameof(DoubleTapExecutesExactlyOnceAsync), DoubleTapExecutesExactlyOnceAsync),
            (nameof(CloseWaitsForClaimedActionAsync), CloseWaitsForClaimedActionAsync),
            (nameof(FailureRerendersBeforeQueueAdvancesAsync), FailureRerendersBeforeQueueAdvancesAsync),
            (nameof(CanonicalDigestPrefixIsTwelveLowerHexAsync), CanonicalDigestPrefixIsTwelveLowerHexAsync),
            (nameof(CanonicalPriorityAuthorityIsPhoneReadyAsync), CanonicalPriorityAuthorityIsPhoneReadyAsync),
            (nameof(PriorityRankReasonsAreReadableAsync), PriorityRankReasonsAreReadableAsync),
            (nameof(TalentGrantSelectionsRemainExactAndExoticChoicesFailClosedAsync), TalentGrantSelectionsRemainExactAndExoticChoicesFailClosedAsync),
            (nameof(PreAuthorityCreationSnapshotCanScheduleBootstrapAsync), PreAuthorityCreationSnapshotCanScheduleBootstrapAsync),
            (nameof(BuildPageProjectsExactlyOneLifecycleRouteAsync), BuildPageProjectsExactlyOneLifecycleRouteAsync),
            (nameof(CreationIdentityGapFailsClosedAsync), CreationIdentityGapFailsClosedAsync),
            (nameof(DurableSaveNoticeFailsClosedAcrossStateChangesAsync), DurableSaveNoticeFailsClosedAcrossStateChangesAsync),
            (nameof(CoordinatorRefreshBurstsRenderOnlyLatestStateAsync), CoordinatorRefreshBurstsRenderOnlyLatestStateAsync),
            (nameof(PageActionGateRejectsOverlappingActionsAsync), PageActionGateRejectsOverlappingActionsAsync),
            (nameof(CharacterSettingsScopeIsExactAndFailClosedAsync), CharacterSettingsScopeIsExactAndFailClosedAsync),
            (nameof(CharacterSettingsAccessibilityAndLocalizationAreExactAsync), CharacterSettingsAccessibilityAndLocalizationAreExactAsync),
            (nameof(ExactWorkspaceAuthoritySnapshotRejectsEveryHostileBindingAsync), ExactWorkspaceAuthoritySnapshotRejectsEveryHostileBindingAsync),
#if DEBUG
            (nameof(HomeAppearanceAuthorityRefreshFailsClosedForEveryHostileBindingAsync), HomeAppearanceAuthorityRefreshFailsClosedForEveryHostileBindingAsync),
#endif
            (nameof(CreationBootstrapObservationsAreOneShotAndRequireSuccessfulStateAsync), CreationBootstrapObservationsAreOneShotAndRequireSuccessfulStateAsync),
            (nameof(AuthoritativeCreateReusesExactlyOnePresenterShellSyncAsync), AuthoritativeCreateReusesExactlyOnePresenterShellSyncAsync),
            (nameof(AmbiguousOrFailedCreateRetainsFullAndroidShellSyncAsync), AmbiguousOrFailedCreateRetainsFullAndroidShellSyncAsync),
            (nameof(PlayReviewPolicyEnforcesUsageVersionAndCooldownAsync), PlayReviewPolicyEnforcesUsageVersionAndCooldownAsync),
            (nameof(PlayReviewSafetyRejectsEveryMutationBoundaryAsync), PlayReviewSafetyRejectsEveryMutationBoundaryAsync),
            (nameof(PlayReviewInstallGateAndBackupBindingFailClosedAsync), PlayReviewInstallGateAndBackupBindingFailClosedAsync),
            (nameof(PlayReviewForegroundAccountingIsMonotonicAndSessionSafeAsync), PlayReviewForegroundAccountingIsMonotonicAndSessionSafeAsync),
            (nameof(PlayReviewFakeLauncherAndSilentFailureAreInjectableAsync), PlayReviewFakeLauncherAndSilentFailureAreInjectableAsync),
            (nameof(PlayReviewFileStateRoundTripsOnlyLocalPolicyDataAsync), PlayReviewFileStateRoundTripsOnlyLocalPolicyDataAsync),
            (nameof(SlowCreationDashboardProjectionDoesNotBlockCallerAsync), SlowCreationDashboardProjectionDoesNotBlockCallerAsync),
            (nameof(CreationDashboardReadinessIsRenderScopedAsync), CreationDashboardReadinessIsRenderScopedAsync),
            (nameof(CapturedCreationAuthorityAvoidsUiThreadReloadAsync), CapturedCreationAuthorityAvoidsUiThreadReloadAsync),
            (nameof(CreationProjectionSchedulingPrioritizesWizardAllocationAsync), CreationProjectionSchedulingPrioritizesWizardAllocationAsync),
            (nameof(CreationSkillsCatalogPagingBoundsNativeControlMaterializationAsync), CreationSkillsCatalogPagingBoundsNativeControlMaterializationAsync),
            (nameof(PrerequisiteAuthorityPublishesBeforeSlowLaterPhasesAsync), PrerequisiteAuthorityPublishesBeforeSlowLaterPhasesAsync),
            (nameof(CreationAuthorityPhaseMergesAreIndependentAndDeterministicAsync), CreationAuthorityPhaseMergesAreIndependentAndDeterministicAsync),
            (nameof(CreationNavigationRefreshDefersUntilSuccessfulDepartureAsync), CreationNavigationRefreshDefersUntilSuccessfulDepartureAsync),
            (nameof(CreationReleasedCleanupIsDeferredAndClickedPromotionWinsAsync), CreationReleasedCleanupIsDeferredAndClickedPromotionWinsAsync),
            (nameof(RejectedCreationReleasePostRetainsLeaseForClickedAsync), RejectedCreationReleasePostRetainsLeaseForClickedAsync),
            (nameof(StaleCreationReleaseGenerationCannotCancelNewerPressAsync), StaleCreationReleaseGenerationCannotCancelNewerPressAsync),
            (nameof(CancelledCreationNavigationPressFlushesExactlyOnceAsync), CancelledCreationNavigationPressFlushesExactlyOnceAsync),
            (nameof(FailedCreationNavigationFlushesExactlyOnceAsync), FailedCreationNavigationFlushesExactlyOnceAsync),
            (nameof(ThrowingCreationNavigationIsContainedAndFlushesOnceAsync), ThrowingCreationNavigationIsContainedAndFlushesOnceAsync),
            (nameof(ThrowingCreationDepartureObservationCannotStrandLeaseAsync), ThrowingCreationDepartureObservationCannotStrandLeaseAsync),
            (nameof(DuplicateCreationNavigationClickIsRejectedAsync), DuplicateCreationNavigationClickIsRejectedAsync),
            (nameof(CreationNavigationRefreshCoalescesTypedAndFinalizationCompletionsAsync), CreationNavigationRefreshCoalescesTypedAndFinalizationCompletionsAsync),
            (nameof(TerminalCreationFailureDoesNotBlockUnrelatedReadyRouteAsync), TerminalCreationFailureDoesNotBlockUnrelatedReadyRouteAsync),
            (nameof(CreationDashboardReadyMarkerRequiresCurrentTerminalAuthorityAsync), CreationDashboardReadyMarkerRequiresCurrentTerminalAuthorityAsync),
            (nameof(ExactTypedCreationAuthorityRehydratesConservativeStageAsync), ExactTypedCreationAuthorityRehydratesConservativeStageAsync),
            (nameof(ExactContactsEntryDoesNotRequireLifestyleReadinessAsync), ExactContactsEntryDoesNotRequireLifestyleReadinessAsync),
            (nameof(ExactTypedCreationAuthorityCanEnterItsUnstartedFinalizationDraftAsync), ExactTypedCreationAuthorityCanEnterItsUnstartedFinalizationDraftAsync),
            (nameof(ExactTypedResourcesAuthorityCanReopenItsCompletedStageAsync), ExactTypedResourcesAuthorityCanReopenItsCompletedStageAsync),
            (nameof(ExactResourcesEditorCanReopenForCompositeRevalidationAsync), ExactResourcesEditorCanReopenForCompositeRevalidationAsync),
            (nameof(ExactTypedCompletedStageEntryRequiresConsistentCompletionAsync), ExactTypedCompletedStageEntryRequiresConsistentCompletionAsync),
            (nameof(ExactTypedCreationAuthorityCannotSelectAnotherDomainAsync), ExactTypedCreationAuthorityCannotSelectAnotherDomainAsync),
            (nameof(ResourcesAuxiliaryStateDigestUsesRawLowerSha256Async), ResourcesAuxiliaryStateDigestUsesRawLowerSha256Async),
            (nameof(ResourcesTechnicalDisclosureIsReadOnlyAndLocalizedAsync), ResourcesTechnicalDisclosureIsReadOnlyAndLocalizedAsync),
            (nameof(CareerCommerceNavigationDoesNotLoadAuthoritiesAsync), CareerCommerceNavigationDoesNotLoadAuthoritiesAsync),
            (nameof(VehicleWorkshopPresenterRecoveryAsync), VehicleWorkshopPresenterRecoveryAsync),
            (nameof(VehicleWorkshopOrdinaryConfirmationAsync), VehicleWorkshopOrdinaryConfirmationAsync),
            (nameof(VehicleWorkshopPresenterRecoveryPageAsync), VehicleWorkshopPresenterRecoveryPageAsync),
            (nameof(CommerceSelectionRuntimeTests), CommerceSelectionRuntimeTests.RunAsync),
            (nameof(ResourcesRawCharacterXmlDigestNormalizationFailsClosedAsync), ResourcesRawCharacterXmlDigestNormalizationFailsClosedAsync),
            (nameof(ResourcesStageRehydrationRejectsEveryHostileAuthorityShapeAsync), ResourcesStageRehydrationRejectsEveryHostileAuthorityShapeAsync),
            (nameof(CompletedCreationProjectionSurvivesADeferredUiConsumerAsync), CompletedCreationProjectionSurvivesADeferredUiConsumerAsync),
            (nameof(RejectedCreationProjectionForcesCurrentBindingRefreshAsync), RejectedCreationProjectionForcesCurrentBindingRefreshAsync),
            (nameof(LateCreationDashboardProjectionCannotOverwriteNewerBindingAsync), LateCreationDashboardProjectionCannotOverwriteNewerBindingAsync),
            (nameof(CancelledOrFaultedCreationDashboardProjectionIsObservedAsync), CancelledOrFaultedCreationDashboardProjectionIsObservedAsync),
            (nameof(AttributesPreviewAdoptionRequiresCanonicalSuccessAsync), AttributesPreviewAdoptionRequiresCanonicalSuccessAsync),
            (nameof(AttributesBodPreviewCannotConfirmAgiDraftAsync), AttributesBodPreviewCannotConfirmAgiDraftAsync),
            (nameof(AttributesReceiptMustMatchCommittedWorkspaceBeforeActivationAsync), AttributesReceiptMustMatchCommittedWorkspaceBeforeActivationAsync),
            (nameof(SkillsPreviewAdoptionPreservesOnlyCoreProjectionAsync), SkillsPreviewAdoptionPreservesOnlyCoreProjectionAsync),
            (nameof(TalentGrantedSkillsFlowFromCoreToNativeDraftAsync), TalentGrantedSkillsFlowFromCoreToNativeDraftAsync),
            (nameof(SkillsCommittedRefreshFailureRemainsCommittedAsync), SkillsCommittedRefreshFailureRemainsCommittedAsync)
        ];

        foreach ((string name, Func<Task> run) in tests)
        {
            await run();
            Console.WriteLine($"PASS {name}");
        }

        Console.WriteLine($"Native dialog interaction tests passed: {tests.Length}");
        if (args.Length == 2)
        {
            await AfterRunAuthorityHarness.RunNativeRuntimeCasesAsync(args[1]);
            CreationMagicNativeRuntimeTests.Run(args[1]);
        }
        else
            Console.WriteLine("Native runtime/file-store integration not run: supply --after-run-runtime-content-root explicitly.");
    }

    private static async Task SettlementRecoveryUsesActualNativeAndCoreAssembliesAsync()
    {
        Require(typeof(Sr5AfterRunSettlementCheckpointStore).Assembly != typeof(Program).Assembly,
            "Settlement implementation was substituted by test source.");
        Require(typeof(CharacterAfterRunSettlementRules).Assembly != typeof(Program).Assembly,
            "Core settlement rules were substituted by test source.");
        Require(await AfterRunAuthorityHarness.RunAsync() == 0,
            "Settlement recovery cases failed against the actual native/Core assemblies.");
    }

    private static Task CoordinatorRefreshBurstsRenderOnlyLatestStateAsync()
    {
        var coalescer = new NativeRefreshCoalescer();
        Require(coalescer.Request(), "The first refresh request did not acquire dispatcher ownership.");
        for (int index = 0; index < 128; index++)
        {
            Require(!coalescer.Request(), "A refresh burst scheduled more than one dispatcher owner.");
        }
        Require(coalescer.TryTakePending(), "The refresh burst did not retain its latest state.");
        Require(!coalescer.TryTakePending(), "One refresh burst was consumed more than once.");

        for (int index = 0; index < 128; index++)
        {
            Require(!coalescer.Request(), "A request during rendering bypassed the active owner.");
        }
        Require(
            coalescer.Complete(allowReschedule: true),
            "A state change during rendering did not reserve exactly one follow-up pass.");
        Require(coalescer.TryTakePending(), "The follow-up pass lost the newest state.");
        coalescer.DiscardPending();
        Require(
            !coalescer.Complete(allowReschedule: true),
            "A completed refresh with no pending state scheduled an empty pass.");

        Require(coalescer.Request(), "The coalescer did not accept a later independent burst.");
        coalescer.DiscardPending();
        Require(
            !coalescer.Complete(allowReschedule: false),
            "A disappearing page retained dispatcher ownership.");
        return Task.CompletedTask;
    }

    private static Task PageActionGateRejectsOverlappingActionsAsync()
    {
        var gate = new NativePageActionGate();
        Require(!gate.IsClaimed, "A new page action gate started claimed.");
        Require(gate.TryClaim(), "The first page action did not acquire ownership.");
        Require(gate.IsClaimed, "The page action claim was not observable.");
        for (int index = 0; index < 128; index++)
        {
            Require(!gate.TryClaim(), "An overlapping page action acquired ownership.");
        }

        gate.Release();
        Require(!gate.IsClaimed, "The completed page action retained ownership.");
        Require(gate.TryClaim(), "A later independent page action was rejected.");
        gate.Release();
        return Task.CompletedTask;
    }

    private static Task CharacterSettingsScopeIsExactAndFailClosedAsync()
    {
        DesktopDialogFieldOption[] sectionOptions =
        [
            new("ware", "Ware, armor, and vehicles"),
            new("sourcebooks", "Sourcebooks"),
            new("rules", "Rules and options"),
            new("formulas", "Formulas and formatting"),
            new("karma", "Karma costs"),
            new("custom-data", "Custom data"),
            new("limits", "Limits and initiative"),
            new("build", "Build method"),
            new("future-desktop-scope", "Future desktop scope")
        ];
        DesktopDialogField section = new(
            AndroidDialogSettingsScope.SectionFieldId,
            "Settings section",
            "custom-data",
            "build",
            InputType: "select",
            Options: sectionOptions);
        DesktopDialogField customData = new(
            AndroidDialogSettingsScope.CustomDataFieldId,
            "Custom data directories (ordered)",
            "desktop-pack\ntrue\n0",
            string.Empty,
            IsMultiline: true);
        DesktopDialogState customDataDialog = new(
            AndroidDialogSettingsScope.CharacterSettingsDialogId,
            "Character Settings",
            string.Empty,
            [section, customData],
            []);

        NativeDialogScopedField projectedSection = AndroidDialogSettingsScope.Project(
            customDataDialog,
            section);
        Require(projectedSection.IsVisible, "The exact Character Settings section picker was hidden.");
        Require(
            projectedSection.Options is not null
            && projectedSection.Options.Select(option => option.Value).SequenceEqual(
                ["ware", "rules", "karma", "limits", "build"]),
            "The phone exposed a desktop-only or unknown Character Settings section identity.");
        NativeDialogScopedField germanSection = AndroidDialogSettingsScope.Project(
            customDataDialog,
            section,
            new System.Globalization.CultureInfo("de-DE"));
        Require(
            germanSection.Label == "Einstellungsbereich"
            && germanSection.Options?.Single(option => option.Value == "build").Label == "Erschaffung",
            "The phone Character Settings section did not use the requested native locale.");

        NativeDialogScopedField projectedCustomData = AndroidDialogSettingsScope.Project(
            customDataDialog,
            customData);
        Require(!projectedCustomData.IsVisible, "A desktop-only custom-data field was exposed on Android.");
        Require(
            customData.Id == AndroidDialogSettingsScope.CustomDataFieldId
            && customData.Value == "desktop-pack\ntrue\n0",
            "Phone scope projection changed persisted Character Settings identity or value.");
        Require(
            AndroidDialogSettingsScope.Detail(customDataDialog)?.StartsWith(
                "Custom data directories are desktop-only",
                StringComparison.Ordinal) == true,
            "The custom-data section did not explain the Android capability boundary.");

        DesktopDialogField malformedCustomData = new(
            AndroidDialogSettingsScope.CustomDataFieldId,
            customData.Label,
            customData.Value,
            string.Empty,
            IsMultiline: false);
        Require(
            !AndroidDialogSettingsScope.Project(customDataDialog, malformedCustomData).IsVisible,
            "A drifted custom-data field shape was exposed on Android.");

        CharacterSettingsPhoneCapabilityInventoryEntry[] inventory =
            CharacterSettingsPhoneCapabilityInventoryGenerated.Entries.ToArray();
        Require(inventory.Length == 150, "The exhaustive phone settings inventory did not cover 150 value controls.");
        Require(
            inventory.Select(entry => entry.FieldId).Distinct(StringComparer.Ordinal).Count() == inventory.Length,
            "The exhaustive phone settings inventory contains duplicate field identities.");
        Require(
            inventory.Count(entry => entry.IsVisible) == 17
            && inventory.Count(entry => !entry.IsVisible) == 133,
            "The phone settings inventory did not retain the exact 17-visible/133-hidden boundary.");
        Require(
            AndroidCharacterSettingsPhoneCapabilities.Supported.Count == 17,
            "The runtime phone capability catalog did not retain exactly 17 supported controls.");

        foreach (CharacterSettingsPhoneCapabilityInventoryEntry entry in inventory)
        {
            IReadOnlyList<DesktopDialogFieldOption>? options =
                string.Equals(entry.InputType, "select", StringComparison.Ordinal)
                    ? [new DesktopDialogFieldOption("choice", "Choice")]
                    : null;
            string originalValue = entry.InputType switch
            {
                "checkbox" => "true",
                "number" => "19",
                "select" => "choice",
                _ => $"preserve::{entry.LegacyControl}"
            };
            DesktopDialogField control = new(
                entry.FieldId,
                $"Desktop label::{entry.LegacyControl}",
                originalValue,
                "desktop placeholder",
                IsMultiline: entry.IsMultiline,
                InputType: entry.InputType,
                Options: options);
            DesktopDialogField selectedSection = section with { Value = entry.SectionId };
            DesktopDialogState dialog = customDataDialog with
            {
                Fields = [selectedSection, control]
            };

            NativeDialogScopedField projected = AndroidDialogSettingsScope.Project(dialog, control);
            Require(
                projected.IsVisible == entry.IsVisible,
                $"Phone capability drifted for {entry.LegacyControl}.");
            Require(
                control.Id == entry.FieldId
                && control.Value == originalValue
                && control.InputType == entry.InputType
                && control.IsMultiline == entry.IsMultiline
                && ReferenceEquals(control.Options, options),
                $"Phone projection changed the imported value or shape for {entry.LegacyControl}.");

            bool runtimeSupported = AndroidCharacterSettingsPhoneCapabilities.TryGet(
                entry.FieldId,
                out AndroidCharacterSettingCapability capability);
            Require(
                runtimeSupported == entry.IsVisible,
                $"Runtime capability classification disagreed with the inventory for {entry.LegacyControl}.");
            if (entry.IsVisible)
            {
                Require(
                    !string.IsNullOrWhiteSpace(entry.AndroidBehavior)
                    && string.Equals(
                        capability.AndroidBehavior,
                        entry.AndroidBehavior,
                        StringComparison.Ordinal),
                    $"Visible phone setting {entry.LegacyControl} has no exact Android behavior receipt.");
                DesktopDialogState wrongSection = dialog with
                {
                    Fields = [selectedSection with { Value = "future-desktop-scope" }, control]
                };
                Require(
                    !AndroidDialogSettingsScope.Project(wrongSection, control).IsVisible,
                    $"Supported setting {entry.LegacyControl} escaped its exact section binding.");
            }
            else
            {
                Require(
                    projected.Label == control.Label
                    && ReferenceEquals(projected.Options, control.Options),
                    $"Hidden phone setting {entry.LegacyControl} did not preserve its source projection.");
            }
        }

        AndroidCharacterSettingCapability buildMethod =
            AndroidCharacterSettingsPhoneCapabilities.Supported.Single(
                capability => capability.LegacyControl == "cboBuildMethod");
        DesktopDialogField malformedSupportedControl = new(
            buildMethod.FieldId,
            buildMethod.EnglishLabel,
            "Priority",
            string.Empty,
            InputType: "text");
        DesktopDialogState malformedSupportedDialog = customDataDialog with
        {
            Fields = [section with { Value = buildMethod.SectionId }, malformedSupportedControl]
        };
        Require(
            !AndroidDialogSettingsScope.Project(
                malformedSupportedDialog,
                malformedSupportedControl).IsVisible,
            "A supported control with a drifted field shape was exposed on Android.");

        foreach (string transportFieldId in new[]
                 {
                     AndroidDialogSettingsScope.LoadedProfileFieldId,
                     AndroidDialogSettingsScope.DraftXmlFieldId
                 })
        {
            DesktopDialogField transport = new(
                transportFieldId,
                "Desktop transport",
                $"preserve::{transportFieldId}",
                string.Empty,
                IsMultiline: transportFieldId == AndroidDialogSettingsScope.DraftXmlFieldId,
                IsReadOnly: true);
            Require(
                !AndroidDialogSettingsScope.Project(customDataDialog, transport).IsVisible
                && transport.Value == $"preserve::{transportFieldId}",
                $"Internal settings transport {transportFieldId} became visible or lost its value.");
        }

        DesktopDialogField profile = new(
            AndroidDialogSettingsScope.ProfileFieldId,
            "Settings profile",
            "standard",
            "standard",
            InputType: "select",
            Options: [new DesktopDialogFieldOption("standard", "Standard")]);
        DesktopDialogField profileName = new(
            AndroidDialogSettingsScope.ProfileNameFieldId,
            "Profile name",
            "Standard",
            "Standard");
        Require(
            AndroidDialogSettingsScope.Project(customDataDialog, profile).IsVisible
            && AndroidDialogSettingsScope.Project(customDataDialog, profileName).IsVisible,
            "Functional phone profile selection or naming was hidden.");
        Require(
            !AndroidDialogSettingsScope.Project(
                customDataDialog,
                profile with { InputType = "text" }).IsVisible,
            "A malformed profile selector was exposed on Android.");

        string phoneMessage = AndroidDialogSettingsScope.Message(
            customDataDialog,
            new System.Globalization.CultureInfo("es-ES"));
        Require(
            phoneMessage.Contains("asistentes actuales de Android", StringComparison.Ordinal)
            && phoneMessage.Contains("ocultos", StringComparison.Ordinal)
            && phoneMessage.Contains(
                "Experimental — aún no verificado por completo",
                StringComparison.Ordinal),
            "The phone-only settings scope and experimental status were not explained in Spanish.");

        DesktopDialogField unknownSection = new(
            AndroidDialogSettingsScope.SectionFieldId,
            section.Label,
            "future-desktop-scope",
            section.Placeholder,
            InputType: "select",
            Options: sectionOptions);
        DesktopDialogField unknownControl = new(
            $"{AndroidDialogSettingsScope.ControlFieldPrefix}futureDesktopControl",
            "Future desktop control",
            "enabled",
            string.Empty);
        DesktopDialogState unknownDialog = new(
            AndroidDialogSettingsScope.CharacterSettingsDialogId,
            "Character Settings",
            string.Empty,
            [unknownSection, unknownControl],
            []);
        Require(
            !AndroidDialogSettingsScope.Project(unknownDialog, unknownControl).IsVisible,
            "An unclassified Character Settings section exposed its controls on Android.");
        Require(
            AndroidDialogSettingsScope.Detail(unknownDialog)?.Contains(
                "not available on Android",
                StringComparison.Ordinal) == true,
            "An unclassified section did not explain that its persisted values remain unavailable.");

        DesktopDialogField malformedSection = new(
            AndroidDialogSettingsScope.SectionFieldId,
            section.Label,
            "rules",
            section.Placeholder,
            InputType: "text",
            Options: sectionOptions);
        DesktopDialogField malformedRulesControl = new(
            $"{AndroidDialogSettingsScope.ControlFieldPrefix}chkRulesEnabled",
            "Rules enabled",
            "true",
            string.Empty,
            InputType: "checkbox");
        DesktopDialogState malformedSectionDialog = new(
            AndroidDialogSettingsScope.CharacterSettingsDialogId,
            "Character Settings",
            string.Empty,
            [malformedSection, malformedRulesControl],
            []);
        Require(
            !AndroidDialogSettingsScope.Project(malformedSectionDialog, malformedRulesControl).IsVisible,
            "A malformed section selector exposed a rules control on Android.");
        Require(
            AndroidDialogSettingsScope.Detail(malformedSectionDialog)?.Contains(
                "not available on Android",
                StringComparison.Ordinal) == true,
            "A malformed section selector received a trusted rules explanation.");

        DesktopDialogField wizardField = new(
            "wizardFutureField",
            "Future wizard field",
            "value",
            string.Empty,
            Options: [new DesktopDialogFieldOption("exact-value", "Exact value")]);
        DesktopDialogState wizard = new(
            "dialog.creation_wizard",
            "Creation Wizard",
            string.Empty,
            [wizardField],
            []);
        NativeDialogScopedField projectedWizard = AndroidDialogSettingsScope.Project(wizard, wizardField);
        Require(
            projectedWizard.IsVisible
            && ReferenceEquals(projectedWizard.Options, wizardField.Options)
            && AndroidDialogSettingsScope.Detail(wizard) is null
            && AndroidDialogSettingsScope.Message(wizard) == wizard.Message,
            "Character Settings scope changed an unrelated wizard projection.");
        return Task.CompletedTask;
    }

    private static Task CharacterSettingsAccessibilityAndLocalizationAreExactAsync()
    {
        string accessibleLabel = PhoneStrings.Get(
            "CharacterSettingsSection",
            "Settings section",
            new System.Globalization.CultureInfo("de-DE"));
        VisualElement[] inputs = [new Picker(), new Switch(), new Entry(), new Editor()];
        foreach (VisualElement input in inputs)
        {
            Label decorativeLabel = new() { Text = accessibleLabel };
            NativeDialogAccessibility.BindFieldLabel(decorativeLabel, input, accessibleLabel);
            Require(
                SemanticProperties.GetDescription(input) == accessibleLabel,
                $"{input.GetType().Name} did not receive the localized semantic field label.");
            Require(
                ReferenceEquals(AutomationProperties.GetLabeledBy(input), decorativeLabel),
                $"{input.GetType().Name} was not associated with its visible field label.");
            Require(
                AutomationProperties.GetIsInAccessibleTree(decorativeLabel) == false,
                $"{input.GetType().Name} retained a duplicate decorative label announcement.");
        }

        DesktopDialogAction[] actions =
        [
            new("save", "Save"),
            new("save_and_close", "Save & Close", true),
            new("save_as", "Save As"),
            new("rename", "Rename"),
            new("delete", "Delete"),
            new("restore_defaults", "Restore Defaults"),
            new("cancel", "Cancel")
        ];
        DesktopDialogState settings = new(
            AndroidDialogSettingsScope.CharacterSettingsDialogId,
            "Character Settings",
            string.Empty,
            [],
            actions);
        var german = new System.Globalization.CultureInfo("de-DE");
        var spanish = new System.Globalization.CultureInfo("es-ES");
        Require(
            AndroidDialogSettingsScope.Title(settings, german) == "Charaktereinstellungen"
            && AndroidDialogSettingsScope.Title(settings, spanish) == "Ajustes del personaje",
            "The Character Settings page title was not localized exactly.");

        string[] expectedGerman =
        [
            "Speichern",
            "Speichern und schließen",
            "Speichern unter",
            "Umbenennen",
            "Löschen",
            "Standardwerte wiederherstellen",
            "Abbrechen"
        ];
        string[] expectedSpanish =
        [
            "Guardar",
            "Guardar y cerrar",
            "Guardar como",
            "Renombrar",
            "Eliminar",
            "Restaurar valores predeterminados",
            "Cancelar"
        ];
        Require(
            actions.Select(action => AndroidDialogSettingsScope.ActionLabel(settings, action, german))
                .SequenceEqual(expectedGerman)
            && actions.Select(action => AndroidDialogSettingsScope.ActionLabel(settings, action, spanish))
                .SequenceEqual(expectedSpanish),
            "The stable Character Settings action IDs were not localized exactly.");

        DesktopDialogAction unknown = new("future_action", "Future action");
        DesktopDialogState unrelated = settings with { Id = "dialog.unrelated", Title = "Unrelated" };
        Require(
            AndroidDialogSettingsScope.ActionLabel(settings, unknown, german) == unknown.Label
            && AndroidDialogSettingsScope.Title(unrelated, german) == unrelated.Title
            && AndroidDialogSettingsScope.ActionLabel(unrelated, actions[0], german) == actions[0].Label,
            "Settings localization leaked into an unknown action or unrelated dialog.");

        return Task.CompletedTask;
    }

    private static Task BuildPageProjectsExactlyOneLifecycleRouteAsync()
    {
        var workspaceId = new CharacterWorkspaceId("phone-route-projection");
        CharacterOverviewState creation = NewCreationOverview(workspaceId, 7, 7);
        CharacterOverviewState career = creation with
        {
            Profile = creation.Profile! with { Created = true }
        };

        BuildPageRouteMarker[] projected =
        [
            BuildPageUiProjection.RouteMarker(null),
            BuildPageUiProjection.RouteMarker(creation.Profile),
            BuildPageUiProjection.RouteMarker(career.Profile)
        ];
        Require(
            projected.Select(marker => marker.AutomationId).SequenceEqual(
            ["phone-runner-empty", "phone-runner-create", "phone-runner-sheet"]),
            "Each lifecycle must project exactly its one route marker.");
        Require(
            projected.All(marker => !string.IsNullOrWhiteSpace(marker.Label)),
            "Every projected route marker must retain an accessible label.");
        Require(
            projected.Select(marker => marker.AutomationId).Distinct(StringComparer.Ordinal).Count() == 3,
            "Empty, creation, and career route identities must remain disjoint.");
        return Task.CompletedTask;
    }

    private static Task CreationIdentityGapFailsClosedAsync()
    {
        CreationIdentityRouteState projected = BuildPageUiProjection.CreationIdentityRoute(
            ["core-identity-draft-blocked"]);
        Require(!projected.IsEnabled, "A missing typed Creation Identity draft contract enabled a route.");
        Require(
            projected.Blocker == "core-identity-draft-blocked",
            "The exact Core Identity blocker was replaced by presentation text.");

        CreationIdentityRouteState missing = BuildPageUiProjection.CreationIdentityRoute([]);
        Require(!missing.IsEnabled, "An Identity stage without a Core blocker enabled a fallback route.");
        Require(
            missing.Blocker == BuildPageUiProjection.CreationIdentityDraftContractUnavailable,
            "The missing Creation Identity contract was not exposed explicitly.");
        return Task.CompletedTask;
    }

    private static Task ExactWorkspaceAuthoritySnapshotRejectsEveryHostileBindingAsync()
    {
        var workspaceId = new CharacterWorkspaceId("proof-workspace");
        CharacterOverviewState state = NewCreationOverview(workspaceId, 17, 17);
        string payloadSha256 = new('a', 64);
        var authority = new NativeWorkspaceAuthoritySnapshot(
            workspaceId.Value,
            state.ContentRevision,
            state.SavedRevision,
            payloadSha256,
            new string('b', 64));
        Require(
            RunnerSessionCoordinator.ExactWorkspaceAuthoritySnapshotMatches(
                authority,
                state,
                workspaceId,
                17,
                17,
                payloadSha256),
            "The exact current workspace authority was rejected.");

        (string Name, NativeWorkspaceAuthoritySnapshot? Authority)[] hostile =
        [
            ("null", null),
            ("workspace", authority with { WorkspaceId = "other-workspace" }),
            ("content revision", authority with { ContentRevision = 18 }),
            ("saved revision", authority with { SavedRevision = 16 }),
            ("payload", authority with { PayloadSha256 = new string('c', 64) })
        ];
        foreach ((string name, NativeWorkspaceAuthoritySnapshot? candidate) in hostile)
        {
            Require(
                !RunnerSessionCoordinator.ExactWorkspaceAuthoritySnapshotMatches(
                    candidate,
                    state,
                    workspaceId,
                    17,
                    17,
                    payloadSha256),
                $"Hostile {name} authority matched the exact workspace binding.");
        }

        (string Name, CharacterOverviewState State)[] stateDrift =
        [
            ("workspace", NewCreationOverview(
                new CharacterWorkspaceId("other-workspace"), 17, 17)),
            ("content revision", NewCreationOverview(workspaceId, 18, 17)),
            ("saved revision", NewCreationOverview(workspaceId, 17, 16))
        ];
        foreach ((string name, CharacterOverviewState candidate) in stateDrift)
        {
            Require(
                !RunnerSessionCoordinator.ExactWorkspaceAuthoritySnapshotMatches(
                    authority,
                    candidate,
                    workspaceId,
                    17,
                    17,
                    payloadSha256),
                $"Hostile state-side {name} drift matched the exact workspace binding.");
        }
        return Task.CompletedTask;
    }

#if DEBUG
    private static Task HomeAppearanceAuthorityRefreshFailsClosedForEveryHostileBindingAsync()
    {
        var workspaceId = new CharacterWorkspaceId("home-appearance-workspace");
        CharacterOverviewState state = NewCreationOverview(workspaceId, 23, 23);
        var current = new NativeWorkspaceAuthoritySnapshot(
            workspaceId.Value,
            state.ContentRevision,
            state.SavedRevision,
            new string('a', 64),
            new string('b', 64));

        Require(
            !RunnerSessionCoordinator.ShouldRefreshWorkspaceAuthorityForPageAppearance(
                debugE2EAuthorityEnabled: false,
                state,
                authority: null),
            "A normal product appearance attempted to activate the debug E2E authority surface.");
        Require(
            !RunnerSessionCoordinator.ShouldRefreshWorkspaceAuthorityForPageAppearance(
                debugE2EAuthorityEnabled: true,
                state,
                current),
            "An exact current authority scheduled a redundant page-appearance read.");
        Require(
            RunnerSessionCoordinator.ShouldRefreshWorkspaceAuthorityForPageAppearance(
                debugE2EAuthorityEnabled: true,
                state,
                authority: null),
            "A missing E2E authority was not reacquired for the appearing Runners page.");

        NativeWorkspaceAuthoritySnapshot[] hostile =
        [
            current with { WorkspaceId = "foreign-workspace" },
            current with { ContentRevision = 24 },
            current with { SavedRevision = 22 }
        ];
        foreach (NativeWorkspaceAuthoritySnapshot authority in hostile)
        {
            Require(
                RunnerSessionCoordinator.ShouldRefreshWorkspaceAuthorityForPageAppearance(
                    debugE2EAuthorityEnabled: true,
                    state,
                    authority),
                "A stale or foreign cached authority suppressed the exact appearance refresh.");
        }

        CharacterOverviewState noWorkspace = state with { WorkspaceId = null };
        Require(
            !RunnerSessionCoordinator.ShouldRefreshWorkspaceAuthorityForPageAppearance(
                debugE2EAuthorityEnabled: true,
                noWorkspace,
                authority: null),
            "An appearance without an active workspace attempted an authority read.");
        return Task.CompletedTask;
    }
#endif

    private static Task ExactTypedCreationAuthorityRehydratesConservativeStageAsync()
    {
        CharacterCreationWizardStageState resources = ConservativeStage(
            CharacterCreationWizardStepIds.Resources);
        string[] admitted =
        [
            CharacterCreationWizardStepIds.Attributes,
            CharacterCreationWizardStepIds.Skills,
            CharacterCreationWizardStepIds.Qualities,
            CharacterCreationWizardStepIds.MagicResonance,
            CharacterCreationWizardStepIds.ContactsLifestyles,
            CharacterCreationWizardStepIds.Resources
        ];
        string[] rejected =
        [
            CharacterCreationWizardStepIds.IdentityStory,
            CharacterCreationWizardStepIds.Review,
            "unknown-created-stage"
        ];

        Require(
            BuildPageUiProjection.CanOpenExactTypedCreationStage(
                resources,
                CharacterCreationWizardStepIds.Resources,
                exactTypedAuthorityReady: true),
            "An exact typed Resources projection did not rehydrate its conservative generic stage after reopen.");
        Require(
            !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                resources,
                CharacterCreationWizardStepIds.Resources,
                exactTypedAuthorityReady: false),
            "A generic Resources placeholder opened without exact typed authority.");
        foreach (string stepId in admitted)
        {
            Require(
                BuildPageUiProjection.CanOpenExactTypedCreationStage(
                    ConservativeStage(stepId),
                    stepId,
                    exactTypedAuthorityReady: true),
                $"The exact typed {stepId} route was omitted from the closed rehydration set.");
            Require(
                !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                    ConservativeStage(stepId) with { IsAvailable = true },
                    stepId,
                    exactTypedAuthorityReady: false),
                $"The generic {stepId} flag opened without exact typed authority.");
        }
        foreach (string stepId in rejected)
        {
            Require(
                !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                    ConservativeStage(stepId),
                    stepId,
                    exactTypedAuthorityReady: true),
                $"Typed route rehydration escaped to non-owned stage {stepId}.");
        }
        Require(
            !resources.IsAvailable
            && resources.Blockers.SequenceEqual(
                ["creation-wizard-legal-options-authority-unavailable"],
                StringComparer.Ordinal),
            "Typed route rehydration mutated or discarded the immutable generic snapshot evidence.");
        Require(
            !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                resources with
                {
                    Blockers = ["creation-stage-prerequisite-incomplete"]
                },
                CharacterCreationWizardStepIds.Resources,
                exactTypedAuthorityReady: true),
            "Exact typed authority overrode a generic blocker that was not the conservative legal-options placeholder.");
        Require(
            !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                resources with
                {
                    IsAvailable = true,
                    Blockers = ["creation-stage-prerequisite-incomplete"]
                },
                CharacterCreationWizardStepIds.Resources,
                exactTypedAuthorityReady: true),
            "Exact typed authority trusted a contradictory generic available flag with a semantic blocker.");
        return Task.CompletedTask;
    }

    private static Task CreationDashboardReadinessIsRenderScopedAsync()
    {
        int[] calls = new int[6];
        bool[] authority = [true, false, true, false, true, false];
        bool Evaluate(int domain) { calls[domain]++; return authority[domain]; }
        CreationDashboardRenderReadiness NewRender() => new(
            () => Evaluate(0), () => Evaluate(1), () => Evaluate(2),
            () => Evaluate(3), () => Evaluate(4), () => Evaluate(5));
        static bool[] Read(CreationDashboardRenderReadiness render) =>
            [render.Attributes, render.Skills, render.Qualities, render.MagicResonance, render.Contacts, render.Resources];
        var first = NewRender();
        Require(calls.All(count => count == 0), "Creating a render eagerly validated unused domains.");
        for (int row = 0; row < 40; row++)
            Require(Read(first).SequenceEqual(authority), "Render reused another domain's readiness.");
        Require(calls.All(count => count == 1), "Dashboard rows repeatedly validated the same domain packet.");
        authority = authority.Select(value => !value).ToArray();
        var next = NewRender();
        Require(Read(next).SequenceEqual(authority) && calls.All(count => count == 2),
            "A later render reused readiness from the previous state.");

        int failedCalls = 0;
        var failure = new CreationDashboardRenderReadiness(
            () => { failedCalls++; throw new InvalidOperationException("invalid packet"); },
            () => false, () => false, () => false, () => false, () => false);
        for (int row = 0; row < 2; row++)
        {
            bool failedClosed = false;
            try { _ = failure.Attributes; }
            catch (InvalidOperationException) { failedClosed = true; }
            Require(failedClosed, "A validator exception became a ready editor.");
        }
        Require(failedCalls == 1 && !failure.Skills, "Failure was retried per row or leaked into another domain.");
        return Task.CompletedTask;
    }

    private static Task ExactTypedCreationAuthorityCanEnterItsUnstartedFinalizationDraftAsync()
    {
        // This uses the existing phone-authority fixture, not a claimed capture of
        // the hosted device's unretained Resources typed result.
        ResourcesFixture fixture = NewResourcesFixture();
        var resourcesStage = ConservativeStage(CharacterCreationWizardStepIds.Resources) with
        {
            Blockers = ["creation-finalization-resources-draft-required"]
        };
        CharacterOverviewState overview = fixture.Overview with
        {
            CreationWizard = fixture.Overview.CreationWizard! with
            {
                Steps = [resourcesStage]
            }
        };
        Require(
            fixture.State.PendingDraft is null
            && fixture.Load.State == fixture.State
            && fixture.State.CanEdit
            && fixture.State.Blockers.Count == 0,
            "The Resources editor-entry regression must begin before a Resources draft is authored.");
        bool exactResourcesReady = BuildPageUiProjection.HasExactTypedResourcesAuthority(
            fixture.Load,
            overview);
        Require(
            exactResourcesReady,
            "The existing exact Resources phone fixture did not satisfy real typed readiness.");
        Require(
            BuildPageUiProjection.CanOpenExactTypedCreationStage(
                resourcesStage, CharacterCreationWizardStepIds.Resources, exactResourcesReady),
            "An exact Resources editor could not open to author its own missing finalization draft.");
        Require(
            !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                resourcesStage, CharacterCreationWizardStepIds.Resources, exactTypedAuthorityReady: false),
            "A missing Resources finalization draft bypassed mandatory exact typed authority.");
        foreach (CharacterCreationResourcesInteractionLoadResult hostile in new[]
        {
            fixture.Load with { State = null },
            fixture.Load with { Outcome = CharacterCreationResourcesOutcomes.Blocked },
            fixture.Load with { State = fixture.State with { CanEdit = false } },
            fixture.Load with
            {
                State = fixture.State with
                {
                    Binding = fixture.State.Binding with
                    {
                        ContentRevision = fixture.State.Binding.ContentRevision + 1
                    }
                }
            },
            fixture.Load with
            {
                State = fixture.State with
                {
                    Blockers = [CharacterCreationResourcesBlockers.AuthorityUnavailable]
                }
            }
        })
        {
            bool ready = BuildPageUiProjection.HasExactTypedResourcesAuthority(hostile, overview);
            Require(
                !ready && !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                    resourcesStage, CharacterCreationWizardStepIds.Resources, ready),
                "An unavailable, stale, or blocked Resources result opened through the missing-draft case.");
        }

        // These mapping cases isolate the shared entry policy. The Resources
        // case above additionally executes its real typed-readiness predicate.
        (string StepId, string OwnDraftRequired)[] mappings =
        [
            (CharacterCreationWizardStepIds.Attributes, "creation-finalization-attributes-draft-required"),
            (CharacterCreationWizardStepIds.Skills, "creation-finalization-skills-draft-required"),
            (CharacterCreationWizardStepIds.Qualities, "creation-finalization-qualities-draft-required"),
            (CharacterCreationWizardStepIds.MagicResonance, "creation-finalization-magic-resonance-draft-required"),
            (CharacterCreationWizardStepIds.Resources, "creation-finalization-resources-draft-required")
        ];
        foreach ((string stepId, string ownDraftRequired) in mappings)
        {
            CharacterCreationWizardStageState own = ConservativeStage(stepId) with
            {
                Blockers = [ownDraftRequired]
            };
            Require(
                BuildPageUiProjection.CanOpenExactTypedCreationStage(own, stepId, exactTypedAuthorityReady: true)
                && !BuildPageUiProjection.CanOpenExactTypedCreationStage(own, stepId, exactTypedAuthorityReady: false),
                $"The {stepId} missing-draft entry mapping did not require exact typed readiness.");
            Require(
                !own.IsAvailable && !own.IsComplete
                && own.Blockers.SequenceEqual([ownDraftRequired], StringComparer.Ordinal),
                $"Opening the {stepId} editor changed its retained finalization/completion evidence.");

            string[][] rejectedBlockers =
            [
                ["creation-stage-prerequisite-incomplete"],
                ["creation-finalization-binding-mismatch"],
                [ownDraftRequired, "creation-stage-prerequisite-incomplete"],
                [ownDraftRequired, "creation-wizard-legal-options-authority-unavailable"],
                [ownDraftRequired, ownDraftRequired],
                [ownDraftRequired.ToUpperInvariant()]
            ];
            foreach (string[] blockers in rejectedBlockers)
            {
                Require(
                    !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                        own with { Blockers = blockers },
                        stepId,
                        exactTypedAuthorityReady: true),
                    $"The {stepId} entry mapping discarded an unrelated, multiple, or malformed blocker.");
            }
            foreach ((string foreignStepId, string foreignDraftRequired) in mappings)
            {
                if (foreignStepId == stepId)
                    continue;
                Require(
                    !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                        own with { Blockers = [foreignDraftRequired] },
                        stepId,
                        exactTypedAuthorityReady: true),
                    $"The {stepId} editor bypassed the {foreignStepId} missing-draft boundary.");
            }
            Require(
                BuildPageUiProjection.CanOpenExactTypedCreationStage(
                    own with { IsAvailable = true },
                    stepId,
                    exactTypedAuthorityReady: true) == (stepId is CharacterCreationWizardStepIds.Qualities
                        or CharacterCreationWizardStepIds.MagicResonance),
                $"The {stepId} entry mapping did not preserve the domain's available/missing-draft contract.");
            foreach (string unownedStepId in new[]
            {
                CharacterCreationWizardStepIds.ContactsLifestyles,
                CharacterCreationWizardStepIds.Review,
                "unknown-created-stage"
            })
            {
                Require(
                    !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                        own with { StepId = unownedStepId },
                        unownedStepId,
                        exactTypedAuthorityReady: true),
                    $"The missing-draft exception escaped to the unowned {unownedStepId} stage.");
            }
        }
        return Task.CompletedTask;
    }

    private static Task ExactResourcesEditorCanReopenForCompositeRevalidationAsync()
    {
        ResourcesFixture fixture = NewResourcesFixture();
        bool ready = BuildPageUiProjection.HasExactTypedResourcesAuthority(fixture.Load, fixture.Overview);
        Require(ready, "The Resources revalidation fixture lost exact typed authority.");
        CharacterCreationWizardStageState stage = ConservativeStage(CharacterCreationWizardStepIds.Resources) with
        {
            Blockers = ["creation-composite-stage-rebase-required", CharacterCreationFinalizationBlockers.ResourcesDraftRequired]
        };
        string before = System.Text.Json.JsonSerializer.Serialize(stage);
        Require(BuildPageUiProjection.CanOpenExactTypedCreationStage(stage, stage.StepId, ready)
            && BuildPageUiProjection.CanOpenExactTypedCreationStage(
                stage with { Blockers = stage.Blockers.Reverse().ToArray() }, stage.StepId, ready),
            "Current Resources editing was stranded behind composite finalization revalidation.");
        Require(!BuildPageUiProjection.CanOpenExactTypedCreationStage(stage, stage.StepId, false)
            && !BuildPageUiProjection.CanOpenExactTypedCreationStage(stage, CharacterCreationWizardStepIds.Skills, ready),
            "Resources revalidation bypassed exact typed authority or domain identity.");
        foreach (CharacterCreationWizardStageState invalid in new[]
        {
            stage with { IsComplete = true },
            stage with { Status = CharacterCreationWizardStepStatuses.Complete },
            stage with { IsComplete = true, Status = CharacterCreationWizardStepStatuses.Complete },
            stage with { Blockers = [.. stage.Blockers, "creation-stage-prerequisite-incomplete"] },
            stage with { Blockers = ["creation-composite-stage-rebase-required", CharacterCreationFinalizationBlockers.SkillsDraftRequired] },
            stage with { Blockers = ["creation-composite-stage-rebase-required", "creation-composite-stage-rebase-required"] }
        })
            Require(!BuildPageUiProjection.CanOpenExactTypedCreationStage(invalid, invalid.StepId, ready),
                "Resources revalidation discarded another blocker or an invalid completion state.");
        Require(!stage.IsComplete && before == System.Text.Json.JsonSerializer.Serialize(stage),
            "Opening Resources changed its finalization/completion evidence.");
        return Task.CompletedTask;
    }

    private static Task ExactTypedResourcesAuthorityCanReopenItsCompletedStageAsync()
    {
        // The shared wizard projector retains Resources IsAvailable=false when
        // finalization marks the stage complete and removes its blockers. This
        // is a policy fixture, not the hosted device's unretained typed state.
        ResourcesFixture fixture = NewResourcesFixture();
        CharacterCreationWizardStageState completed = ConservativeStage(
            CharacterCreationWizardStepIds.Resources) with
        {
            Status = CharacterCreationWizardStepStatuses.Complete,
            IsComplete = true,
            Blockers = []
        };
        CharacterOverviewState overview = fixture.Overview with
        {
            CreationWizard = fixture.Overview.CreationWizard! with
            {
                Steps = [completed],
                CompletionBlockers = ["creation-finalization-skills-draft-required"],
                CanFinalize = false
            }
        };
        string snapshotBefore = System.Text.Json.JsonSerializer.Serialize(overview.CreationWizard);
        bool exactResourcesReady = BuildPageUiProjection.HasExactTypedResourcesAuthority(
            fixture.Load, overview);
        Require(exactResourcesReady,
            "The completed-stage regression did not retain valid exact typed Resources authority.");
        Require(
            BuildPageUiProjection.CanOpenExactTypedCreationStage(
                completed, CharacterCreationWizardStepIds.Resources, exactResourcesReady),
            "An exact typed Resources editor could not reopen its blocker-free completed generic stage.");
        Require(
            !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                completed, CharacterCreationWizardStepIds.Resources, exactTypedAuthorityReady: false),
            "A completed Resources stage opened without current exact typed authority.");
        foreach (CharacterCreationResourcesInteractionLoadResult? unavailable in new[]
        {
            null,
            fixture.Load with { State = null },
            fixture.Load with { Outcome = CharacterCreationResourcesOutcomes.Blocked },
            fixture.Load with { State = fixture.State with { CanEdit = false } },
            fixture.Load with
            {
                State = fixture.State with
                {
                    Binding = fixture.State.Binding with
                    {
                        ContentRevision = fixture.State.Binding.ContentRevision + 1
                    }
                }
            },
            fixture.Load with
            {
                State = fixture.State with
                {
                    Blockers = [CharacterCreationResourcesBlockers.AuthorityUnavailable]
                }
            }
        })
        {
            bool ready = BuildPageUiProjection.HasExactTypedResourcesAuthority(unavailable, overview);
            Require(!ready && !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                    completed, CharacterCreationWizardStepIds.Resources, ready),
                "Missing, stale, or blocked typed Resources authority reopened a completed stage.");
        }
        foreach (string? foreignAuthority in new string?[]
        {
            CharacterCreationWizardStepIds.Attributes,
            CharacterCreationWizardStepIds.Skills,
            CharacterCreationWizardStepIds.ContactsLifestyles,
            null, string.Empty, "unknown-created-stage"
        })
        {
            Require(!BuildPageUiProjection.CanOpenExactTypedCreationStage(
                    completed, foreignAuthority!, exactTypedAuthorityReady: true),
                "A completed Resources stage admitted another or missing typed domain.");
        }
        (string Name, CharacterCreationWizardStageState Stage)[] rejected =
        [
            ("incomplete", completed with { Status = CharacterCreationWizardStepStatuses.Blocked, IsComplete = false }),
            ("complete status only", completed with { IsComplete = false }),
            ("complete flag only", completed with { Status = CharacterCreationWizardStepStatuses.Blocked }),
            ("noncanonical complete status", completed with { Status = CharacterCreationWizardStepStatuses.Complete.ToUpperInvariant() }),
            ("prerequisite blocker", completed with { Blockers = ["creation-stage-prerequisite-incomplete"] }),
            ("own missing draft", completed with { Blockers = ["creation-finalization-resources-draft-required"] }),
            ("foreign missing draft", completed with { Blockers = ["creation-finalization-skills-draft-required"] }),
            ("legal options placeholder", completed with { Blockers = ["creation-wizard-legal-options-authority-unavailable"] }),
            ("multiple blockers", completed with { Blockers = ["creation-finalization-resources-draft-required", "creation-stage-prerequisite-incomplete"] }),
            ("unowned stage", completed with { StepId = CharacterCreationWizardStepIds.Review })
        ];
        foreach ((string name, CharacterCreationWizardStageState stage) in rejected)
        {
            Require(!BuildPageUiProjection.CanOpenExactTypedCreationStage(
                    stage, stage.StepId, exactTypedAuthorityReady: true),
                $"The completed-stage entry path admitted {name} instead of an exact blocker-free completion.");
        }
        Require(
            !completed.IsAvailable && completed.IsComplete
            && completed.Status == CharacterCreationWizardStepStatuses.Complete
            && completed.Blockers.Count == 0
            && snapshotBefore == System.Text.Json.JsonSerializer.Serialize(overview.CreationWizard)
            && overview.CreationWizard!.CanFinalize == false,
            "Reopening Resources changed the retained completion snapshot or bypassed whole-build finalization.");
        return Task.CompletedTask;
    }

    private static Task ExactContactsEntryDoesNotRequireLifestyleReadinessAsync()
    {
        CharacterCreationWizardStageState stage = ConservativeStage(
            CharacterCreationWizardStepIds.ContactsLifestyles) with
        {
            Status = CharacterCreationWizardStepStatuses.InProgress,
            IsAvailable = true,
            Blockers = [CharacterCreationWizardProjector.LifestylesAuthorityUnavailable]
        };
        string before = System.Text.Json.JsonSerializer.Serialize(stage);
        Require(BuildPageUiProjection.CanOpenExactTypedCreationStage(
                stage, stage.StepId, exactTypedAuthorityReady: true),
            "A missing Lifestyle projection blocked the independently ready Contacts editor.");
        Require(!BuildPageUiProjection.CanOpenExactTypedCreationStage(
                stage, stage.StepId, exactTypedAuthorityReady: false),
            "Contacts opened without its exact typed authority.");
        Require(!BuildPageUiProjection.CanOpenExactTypedCreationStage(
                stage, CharacterCreationWizardStepIds.Resources, exactTypedAuthorityReady: true),
            "Lifestyle readiness granted entry to a different domain.");
        CharacterCreationWizardStageState[] rejected =
        [
            stage with { IsAvailable = false },
            stage with { IsComplete = true },
            stage with { Status = CharacterCreationWizardStepStatuses.Complete },
            stage with { Blockers = [CharacterCreationWizardProjector.ContactsAuthorityUnavailable] },
            stage with
            {
                Blockers = [CharacterCreationWizardProjector.LifestylesAuthorityUnavailable,
                    CharacterCreationWizardProjector.ContactsAuthorityUnavailable]
            },
            stage with { Blockers = [CharacterCreationFinalizationBlockers.ResourcesDraftRequired] }
        ];
        foreach (CharacterCreationWizardStageState invalid in rejected)
            Require(!BuildPageUiProjection.CanOpenExactTypedCreationStage(
                    invalid, invalid.StepId, exactTypedAuthorityReady: true),
                "Contacts entry ignored a conflicting stage or domain blocker.");
        Require(before == System.Text.Json.JsonSerializer.Serialize(stage)
                && !stage.IsComplete && stage.Blockers.Count == 1,
            "Opening Contacts changed the shared stage's finalization evidence.");
        return Task.CompletedTask;
    }

    private static Task ExactTypedCompletedStageEntryRequiresConsistentCompletionAsync()
    {
        // Shared entry-policy cases, not substitutes for each domain's typed
        // readiness validator. Resources above additionally runs its validator.
        foreach (string stepId in new[]
        {
            CharacterCreationWizardStepIds.Attributes,
            CharacterCreationWizardStepIds.Skills,
            CharacterCreationWizardStepIds.ContactsLifestyles,
            CharacterCreationWizardStepIds.Qualities,
            CharacterCreationWizardStepIds.MagicResonance,
            CharacterCreationWizardStepIds.Resources
        })
        {
            foreach (bool available in new[] { false, true })
            {
                CharacterCreationWizardStageState completed = ConservativeStage(stepId) with
                {
                    Status = CharacterCreationWizardStepStatuses.Complete,
                    IsComplete = true,
                    IsAvailable = available,
                    Blockers = []
                };
                string before = System.Text.Json.JsonSerializer.Serialize(completed);
                Require(
                    BuildPageUiProjection.CanOpenExactTypedCreationStage(
                        completed, stepId, exactTypedAuthorityReady: true)
                    && !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                        completed, stepId, exactTypedAuthorityReady: false),
                    $"Completed {stepId} entry did not require exact typed authority (available={available}).");

                CharacterCreationWizardStageState[] contradictory =
                [
                    completed with { IsComplete = false },
                    completed with { Status = CharacterCreationWizardStepStatuses.Blocked },
                    completed with { Status = CharacterCreationWizardStepStatuses.Complete.ToUpperInvariant() },
                    completed with { Blockers = ["creation-wizard-legal-options-authority-unavailable"] },
                    completed with { Blockers = ["creation-finalization-attributes-draft-required"] },
                    completed with { Blockers = ["creation-finalization-skills-draft-required"] },
                    completed with { Blockers = ["creation-finalization-qualities-draft-required"] },
                    completed with { Blockers = ["creation-finalization-magic-resonance-draft-required"] },
                    completed with { Blockers = ["creation-finalization-resources-draft-required"] },
                    completed with { Blockers = ["creation-stage-prerequisite-incomplete"] }
                ];
                foreach (CharacterCreationWizardStageState rejected in contradictory)
                {
                    Require(
                        !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                            rejected, stepId, exactTypedAuthorityReady: true),
                        $"Contradictory completed {stepId} bypassed completion checks (available={available}).");
                }
                Require(before == System.Text.Json.JsonSerializer.Serialize(completed),
                    $"Reopening completed {stepId} changed the immutable wizard stage.");
            }
        }
        return Task.CompletedTask;
    }

    private static Task ExactTypedCreationAuthorityCannotSelectAnotherDomainAsync()
    {
        (string StepId, string? DraftRequired)[] domains =
        [
            (CharacterCreationWizardStepIds.Attributes, "creation-finalization-attributes-draft-required"),
            (CharacterCreationWizardStepIds.Skills, "creation-finalization-skills-draft-required"),
            (CharacterCreationWizardStepIds.ContactsLifestyles, null),
            (CharacterCreationWizardStepIds.Qualities, "creation-finalization-qualities-draft-required"),
            (CharacterCreationWizardStepIds.MagicResonance, "creation-finalization-magic-resonance-draft-required"),
            (CharacterCreationWizardStepIds.Resources, "creation-finalization-resources-draft-required")
        ];
        foreach ((string stageId, string? draftRequired) in domains)
        {
            CharacterCreationWizardStageState placeholder = ConservativeStage(stageId);
            (string Name, CharacterCreationWizardStageState Stage, bool OwnedEntry)[] states =
            [
                ("available", placeholder with { IsAvailable = true, Blockers = [] }, true),
                ("placeholder", placeholder, true),
                // Contacts has no missing-draft exception: a different domain's
                // draft blocker must remain closed even with exact Contacts authority.
                ("missing draft", placeholder with
                {
                    Blockers = [draftRequired ?? "creation-finalization-resources-draft-required"]
                }, draftRequired is not null)
            ];
            foreach ((string name, CharacterCreationWizardStageState stage, bool ownedEntry) in states)
            {
                foreach (var (authorityId, _) in domains)
                {
                    bool expected = stageId == authorityId && ownedEntry;
                    Require(
                        BuildPageUiProjection.CanOpenExactTypedCreationStage(
                            stage, authorityId, exactTypedAuthorityReady: true) == expected,
                        $"The {name} {stageId} stage admitted the wrong typed domain {authorityId}, or rejected its own entry.");
                    Require(
                        !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                            stage, authorityId, exactTypedAuthorityReady: false),
                        $"The {name} {stageId} stage opened without ready {authorityId} authority.");
                }
                foreach (string? invalidAuthority in new string?[]
                {
                    null, string.Empty, " ", "unknown-created-stage", stageId.ToUpperInvariant(),
                    " " + stageId, stageId + " "
                })
                {
                    Require(
                        !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                            stage, invalidAuthority!, exactTypedAuthorityReady: true),
                        $"The {name} {stageId} stage accepted missing or noncanonical authority identity.");
                }
            }
        }
        foreach (string? invalidStep in new string?[] { null, string.Empty, " ", "unknown-created-stage" })
        {
            Require(
                !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                    ConservativeStage(CharacterCreationWizardStepIds.Resources) with
                    {
                        StepId = invalidStep!, IsAvailable = true, Blockers = []
                    },
                    invalidStep!, exactTypedAuthorityReady: true),
                "An unknown or missing stage identity admitted matching but unowned typed authority.");
        }
        return Task.CompletedTask;
    }

    private static Task ResourcesStageRehydrationRejectsEveryHostileAuthorityShapeAsync()
    {
        ResourcesFixture fixture = NewResourcesFixture();
        Require(
            BuildPageUiProjection.HasExactTypedResourcesAuthority(
                fixture.Load,
                fixture.Overview),
            "The valid exact typed Resources authority was not accepted.");
        Require(
            BuildPageUiProjection.CanOpenExactTypedCreationStage(
                ConservativeStage(CharacterCreationWizardStepIds.Resources),
                CharacterCreationWizardStepIds.Resources,
                BuildPageUiProjection.HasExactTypedResourcesAuthority(
                    fixture.Load,
                    fixture.Overview)),
            "A conservative generic Resources stage did not open from its exact typed authority.");

        var foreignWorkspace = new CharacterWorkspaceId("resources-foreign-workspace");
        var disabledOption = fixture.State.Options.Single() with { IsEnabled = false };
        var invalidAllocationDigest = fixture.State.Options.Single() with { OptionDigest = "invalid" };
        CharacterCreationResourcePriorityOption priority = fixture.State.Authority.PriorityOptions.Single();
        (string Name, CharacterCreationResourcesInteractionLoadResult Load, CharacterOverviewState Overview)[] hostile =
        [
            ("outcome", fixture.Load with { Outcome = CharacterCreationResourcesOutcomes.Blocked }, fixture.Overview),
            ("wrong workspace", fixture.Load with { State = fixture.State with { Binding = fixture.State.Binding with { WorkspaceId = foreignWorkspace } } }, fixture.Overview),
            ("workspace revision", fixture.Load with { State = fixture.State with { Binding = fixture.State.Binding with { WorkspaceRevision = fixture.State.Binding.WorkspaceRevision + 1 } } }, fixture.Overview),
            ("content revision", fixture.Load with { State = fixture.State with { Binding = fixture.State.Binding with { ContentRevision = fixture.State.Binding.ContentRevision + 1 } } }, fixture.Overview),
            ("saved revision", fixture.Load with { State = fixture.State with { Binding = fixture.State.Binding with { SavedRevision = fixture.State.Binding.SavedRevision + 1 } } }, fixture.Overview),
            ("raw XML mismatch", fixture.Load with { State = fixture.State with { Binding = fixture.State.Binding with { RawCharacterXmlDigest = CanonicalDigest('e') } } }, fixture.Overview),
            ("raw XML digest", fixture.Load with { State = fixture.State with { Binding = fixture.State.Binding with { RawCharacterXmlDigest = "invalid" } } }, fixture.Overview),
            ("auxiliary digest", fixture.Load with { State = fixture.State with { Binding = fixture.State.Binding with { AuxiliaryStateDigest = "invalid" } } }, fixture.Overview),
            ("prerequisite digest", fixture.Load with { State = fixture.State with { Binding = fixture.State.Binding with { PrerequisiteDraftDigest = "invalid" } } }, fixture.Overview),
            ("binding authority digest", fixture.Load with { State = fixture.State with { Binding = fixture.State.Binding with { AuthorityDigest = "invalid" } } }, fixture.Overview),
            ("binding source digest", fixture.Load with { State = fixture.State with { Binding = fixture.State.Binding with { SourceDigest = "invalid" } } }, fixture.Overview),
            ("binding rules digest", fixture.Load with { State = fixture.State with { Binding = fixture.State.Binding with { RulesDigest = "invalid" } } }, fixture.Overview),
            ("binding runtime digest", fixture.Load with { State = fixture.State with { Binding = fixture.State.Binding with { RuntimeDigest = "invalid" } } }, fixture.Overview),
            ("snapshot digest", fixture.Load with { State = fixture.State with { SnapshotDigest = "invalid" } }, fixture.Overview),
            ("canonical binding authority mismatch", fixture.Load with { State = fixture.State with { Binding = fixture.State.Binding with { AuthorityDigest = CanonicalDigest('b') } } }, fixture.Overview),
            ("canonical binding source mismatch", fixture.Load with { State = fixture.State with { Binding = fixture.State.Binding with { SourceDigest = CanonicalDigest('c') } } }, fixture.Overview),
            ("canonical binding rules mismatch", fixture.Load with { State = fixture.State with { Binding = fixture.State.Binding with { RulesDigest = CanonicalDigest('d') } } }, fixture.Overview),
            ("canonical binding runtime mismatch", fixture.Load with { State = fixture.State with { Binding = fixture.State.Binding with { RuntimeDigest = CanonicalDigest('e') } } }, fixture.Overview),
            ("authority digest", fixture.Load with { State = fixture.State with { Authority = fixture.State.Authority with { AuthorityDigest = "invalid" } } }, fixture.Overview),
            ("authority source digest", fixture.Load with { State = fixture.State with { Authority = fixture.State.Authority with { SourceDigest = "invalid" } } }, fixture.Overview),
            ("authority profile digest", fixture.Load with { State = fixture.State with { Authority = fixture.State.Authority with { ProfileDigest = "invalid" } } }, fixture.Overview),
            ("authority rules digest", fixture.Load with { State = fixture.State with { Authority = fixture.State.Authority with { RulesDigest = "invalid" } } }, fixture.Overview),
            ("authority runtime digest", fixture.Load with { State = fixture.State with { Authority = fixture.State.Authority with { RuntimeDigest = "invalid" } } }, fixture.Overview),
            ("priority source node digest", fixture.Load with { State = fixture.State with { Authority = fixture.State.Authority with { PriorityOptions = [priority with { SourceNodeDigest = "invalid" }] } } }, fixture.Overview),
            ("priority option digest", fixture.Load with { State = fixture.State with { Authority = fixture.State.Authority with { PriorityOptions = [priority with { OptionDigest = "invalid" }] } } }, fixture.Overview),
            ("allocation option digest", fixture.Load with { State = fixture.State with { Options = [invalidAllocationDigest] } }, fixture.Overview),
            ("cannot edit", fixture.Load with { State = fixture.State with { CanEdit = false } }, fixture.Overview),
            ("state blocker", fixture.Load with { State = fixture.State with { Blockers = [CharacterCreationResourcesBlockers.AuthorityUnavailable] } }, fixture.Overview),
            ("budget blocker", fixture.Load with { State = fixture.State with { Budget = fixture.State.Budget with { Blockers = [CharacterCreationResourcesBlockers.InsufficientCreationKarma] } } }, fixture.Overview),
            ("budget inexact", fixture.Load with { State = fixture.State with { Budget = fixture.State.Budget with { IsExact = false } } }, fixture.Overview),
            ("budget mismatch", fixture.Load with { State = fixture.State with { Budget = fixture.State.Budget with { TotalStartingNuyen = fixture.State.Budget.TotalStartingNuyen + 1m } } }, fixture.Overview),
            ("zero options", fixture.Load with { State = fixture.State with { Options = [] } }, fixture.Overview),
            ("no enabled option", fixture.Load with { State = fixture.State with { Options = [disabledOption] } }, fixture.Overview)
        ];
        foreach ((string name, CharacterCreationResourcesInteractionLoadResult load, CharacterOverviewState overview) in hostile)
        {
            bool ready = BuildPageUiProjection.HasExactTypedResourcesAuthority(load, overview);
            Require(!ready, $"Hostile Resources authority shape '{name}' was accepted.");
            Require(!BuildPageUiProjection.CanOpenExactTypedCreationStage(
                    ConservativeStage(CharacterCreationWizardStepIds.Resources) with
                    {
                        Blockers = ["creation-composite-stage-rebase-required", CharacterCreationFinalizationBlockers.ResourcesDraftRequired]
                    }, CharacterCreationWizardStepIds.Resources, ready),
                $"Hostile Resources authority shape '{name}' opened through composite revalidation.");
            Require(
                !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                    ConservativeStage(CharacterCreationWizardStepIds.Resources) with { IsAvailable = true },
                    CharacterCreationWizardStepIds.Resources,
                    ready),
                $"Hostile Resources authority shape '{name}' opened through the generic stage flag.");
            Require(
                !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                    ConservativeStage(CharacterCreationWizardStepIds.Resources) with
                    {
                        Blockers = ["creation-finalization-resources-draft-required"]
                    },
                    CharacterCreationWizardStepIds.Resources,
                    ready),
                $"Hostile Resources authority shape '{name}' opened through its missing-draft entry path.");
            Require(
                !BuildPageUiProjection.CanOpenExactTypedCreationStage(
                    ConservativeStage(CharacterCreationWizardStepIds.Resources) with
                    {
                        Status = CharacterCreationWizardStepStatuses.Complete,
                        IsComplete = true,
                        Blockers = []
                    },
                    CharacterCreationWizardStepIds.Resources,
                    ready),
                $"Hostile Resources authority shape '{name}' reopened a completed stage.");
        }

        Require(
            CreationDashboardProjectionBinding.TryCreate(
                fixture.Overview,
                fixture.Overview.CreationWizard!,
                out CreationDashboardProjectionBinding? projectionBinding)
            && projectionBinding is not null,
            "The Resources blocker fixture did not produce an exact dashboard binding.");
        var blockedLoad = fixture.Load with
        {
            State = fixture.State with
            {
                Blockers = [CharacterCreationResourcesBlockers.AuthorityUnavailable]
            }
        };
        var blockedProjection = new CreationDashboardAuthorityProjection(
            projectionBinding!,
            CreationDashboardAuthorityPhaseProgress
                .ForBuildMethod(CharacterCreationBuildMethods.Priority)
                .WithTerminal(CreationDashboardAuthorityPhase.Resources, failed: false),
            Prerequisite: null,
            Attributes: null,
            Skills: null,
            Contacts: null,
            Resources: blockedLoad);
        Require(
            string.Equals(
                BuildPageUiProjection.CreationResourcesStageBlocker(blockedProjection),
                CharacterCreationResourcesBlockers.AuthorityUnavailable,
                StringComparison.Ordinal),
            "A terminal-loaded but semantically blocked Resources result hid its direct typed blocker.");
        return Task.CompletedTask;
    }

    private static Task ResourcesAuxiliaryStateDigestUsesRawLowerSha256Async()
    {
        ResourcesFixture fixture = NewResourcesFixture();
        Require(
            fixture.State.Binding.AuxiliaryStateDigest == new string('2', 64),
            "The valid Resources fixture did not use the Core/Workspace raw auxiliary SHA-256 contract.");
        Require(
            BuildPageUiProjection.HasExactTypedResourcesAuthority(fixture.Load, fixture.Overview),
            "An exact 64-character lowercase raw Resources auxiliary SHA-256 was rejected.");

        (string Name, string Digest)[] hostile =
        [
            ("prefixed", CanonicalDigest('2')),
            ("uppercase", new string('A', 64)),
            ("short", new string('a', 63)),
            ("nonhex", new string('g', 64)),
            ("empty", string.Empty)
        ];
        foreach ((string name, string digest) in hostile)
        {
            CharacterCreationResourcesInteractionLoadResult load = fixture.Load with
            {
                State = fixture.State with
                {
                    Binding = fixture.State.Binding with
                    {
                        AuxiliaryStateDigest = digest
                    }
                }
            };
            Require(
                !BuildPageUiProjection.HasExactTypedResourcesAuthority(load, fixture.Overview),
                $"The {name} Resources auxiliary digest escaped the exact raw lowercase SHA-256 boundary.");
        }
        return Task.CompletedTask;
    }

    private static Task ResourcesRawCharacterXmlDigestNormalizationFailsClosedAsync()
    {
        string canonical = "sha256:" + new string('a', 64);
        Require(
            CreationResourcesPhoneAuthority.TryNormalizeRawCharacterXmlSha256(
                canonical,
                out string normalized)
            && normalized == new string('a', 64),
            "The canonical Resources raw-XML digest was not normalized exactly.");

        string?[] hostile =
        [
            null,
            string.Empty,
            "sha256:",
            "sha256:" + new string('a', 63),
            "sha256:" + new string('a', 65),
            "sha256:" + new string('A', 64),
            "sha512:" + new string('a', 64),
            canonical + "\n"
        ];
        foreach (string? candidate in hostile)
        {
            Require(
                !CreationResourcesPhoneAuthority.TryNormalizeRawCharacterXmlSha256(
                    candidate,
                    out string rejected)
                && rejected == string.Empty,
                $"Malformed Resources raw-XML digest '{candidate ?? "<null>"}' was normalized.");
        }
        return Task.CompletedTask;
    }

    private static CharacterCreationWizardStageState ConservativeStage(string stepId)
        => new(
            stepId,
            stepId,
            CharacterCreationWizardStepStatuses.Blocked,
            IsRequired: true,
            IsAvailable: false,
            IsComplete: false,
            [CharacterCreationBudgetIds.Resources],
            ["creation-wizard-legal-options-authority-unavailable"],
            [],
            []);

    private static Task PreAuthorityCreationSnapshotCanScheduleBootstrapAsync()
    {
        var workspaceId = new CharacterWorkspaceId("phone-pre-authority-bootstrap");
        CharacterOverviewState overview = NewCreationOverview(workspaceId, 11, 10);
        var snapshot = new CharacterCreationWizardSnapshot(
            CharacterCreationWizardSchemas.SnapshotV1,
            workspaceId.Value,
            WorkspaceRevision: 11,
            ContentDigest: CanonicalDigest('1'),
            SourceDigest: string.Empty,
            RulesetDefaults.Sr5,
            RuntimeFingerprint: string.Empty,
            CharacterCreationBuildMethods.Priority,
            CharacterCreated: false,
            CharacterCreationWizardStepIds.Foundation,
            [],
            [],
            new Dictionary<string, IReadOnlyList<CharacterCreationLegalOption>>(),
            [],
            [],
            CanFinalize: false,
            SnapshotDigest: CanonicalDigest('2'));

        Require(
            CreationDashboardProjectionBinding.TryCreate(overview, snapshot, out CreationDashboardProjectionBinding? binding)
            && binding is not null,
            "The initial snapshot must be able to schedule the Core load that obtains source/runtime authority.");
        CreationDashboardProjectionBinding bootstrapBinding = binding!;
        Require(
            bootstrapBinding.SourceDigest.Length == 0 && bootstrapBinding.RuntimeFingerprint.Length == 0,
            "The bootstrap binding must preserve absent authority instead of inventing authority values.");
        Require(
            !CreationDashboardProjectionBinding.TryCreate(
                overview,
                snapshot with { SourceDigest = null! },
                out _)
            && !CreationDashboardProjectionBinding.TryCreate(
                overview,
                snapshot with { SourceDigest = " " },
                out _)
            && !CreationDashboardProjectionBinding.TryCreate(
                overview,
                snapshot with { RuntimeFingerprint = null! },
                out _)
            && !CreationDashboardProjectionBinding.TryCreate(
                overview,
                snapshot with { RuntimeFingerprint = "\t" },
                out _),
            "Only the explicit empty bootstrap sentinel or a populated authority value may be bound.");
        Require(
            !CreationDashboardProjectionBinding.TryCreate(
                overview,
                snapshot with { ContentDigest = string.Empty },
                out _),
            "Bootstrap scheduling must still reject a snapshot without content identity.");
        Require(
            !CreationDashboardProjectionBinding.TryCreate(
                overview,
                snapshot with { WorkspaceRevision = 12 },
                out _),
            "Bootstrap scheduling must still reject revision drift.");
        Require(
            !bootstrapBinding.Matches(
                overview,
                snapshot with { SourceDigest = CanonicalDigest('3') })
            && !bootstrapBinding.Matches(
                overview,
                snapshot with { RuntimeFingerprint = "runtime-authority-v1" }),
            "Populated authority must change the binding key and invalidate the bootstrap request.");
        return Task.CompletedTask;
    }

    private static Task DurableSaveNoticeFailsClosedAcrossStateChangesAsync()
    {
        var workspaceId = new CharacterWorkspaceId("phone-save-proof");
        NativeDurableSaveNotice notice = new(workspaceId, SavedRevision: 12);
        CharacterOverviewState saved = NewCreationOverview(workspaceId, 12, 12);

        Require(notice.Matches(saved), "An exact clean saved revision must match its durable notice.");
        Require(
            !notice.Matches(saved with { Error = "save failed" }),
            "A failed rerender must invalidate the prior durable save notice.");
        Require(
            !notice.Matches(NewCreationOverview(workspaceId, 13, 12)),
            "A later dirty revision must invalidate the prior durable save notice.");
        Require(
            !notice.Matches(NewCreationOverview(new CharacterWorkspaceId("foreign"), 12, 12)),
            "A different workspace must not inherit a durable save notice.");
        Require(
            BuildPageUiProjection.SaveToolbarText(hasDurableSaveNotice: true) == "Saved."
            && BuildPageUiProjection.SaveToolbarText(hasDurableSaveNotice: false) == "Save",
            "The toolbar must expose Saved. only for an exact durable notice match.");
        return Task.CompletedTask;
    }

    private static Task CreationBootstrapObservationsAreOneShotAndRequireSuccessfulStateAsync()
    {
        var timing = new NativeCreationBootstrapTiming();
        CharacterOverviewState created = NewCreationOverview(new CharacterWorkspaceId("created-runner"), 1, 1);
        NativeCreationBootstrapTimingSnapshot initial = timing.Snapshot();
        Require(timing.Observe(created) == NativeCreationBootstrapObservation.None
            && timing.Snapshot() == initial,
            "A successful state before load starts must not report bootstrap publication.");

        Require(timing.Observe(created with { IsBusy = true }) == NativeCreationBootstrapObservation.LoadStarted,
            "The first busy state must report one load-start observation.");
        NativeCreationBootstrapTimingSnapshot loading = timing.Snapshot();
        Require(loading.LoadStartObserved && !loading.WorkspaceStatePublished,
            "Load-start alone must leave workspace publication incomplete.");
        CharacterOverviewState[] incomplete =
        [
            created with { IsBusy = true },
            created with { Error = "bootstrap failed" },
            created with { WorkspaceId = null },
            created with { Profile = null },
            created with { Profile = created.Profile! with { Created = true } }
        ];
        foreach (CharacterOverviewState state in incomplete)
        {
            Require(timing.Observe(state) == NativeCreationBootstrapObservation.None
                && timing.Snapshot() == loading,
                "Repeated busy, failed, incomplete, or Career states must not report publication.");
        }

        Require(timing.Observe(created) == NativeCreationBootstrapObservation.WorkspaceStatePublished,
            "The first successful uncreated workspace state after load starts must report publication.");
        NativeCreationBootstrapTimingSnapshot published = timing.Snapshot();
        Require(published.WorkspaceStatePublished
            && published.PublishedWorkspaceId == created.WorkspaceId!.Value.Value,
            "The existing timing snapshot must retain the observed workspace.");
        foreach (CharacterOverviewState state in new[] { created, created with { IsBusy = true }, created })
        {
            Require(timing.Observe(state) == NativeCreationBootstrapObservation.None
                && timing.Snapshot() == published,
                "Later notifications must neither duplicate observations nor replace their timestamps.");
        }
        return Task.CompletedTask;
    }

    private static async Task AuthoritativeCreateReusesExactlyOnePresenterShellSyncAsync()
    {
        var previousWorkspace = new CharacterWorkspaceId("previous-runner");
        var createdWorkspace = new CharacterWorkspaceId("created-runner");
        CharacterOverviewState created = NewCreationOverview(createdWorkspace, 1, 1);
        var timing = new NativeCreationBootstrapTimingSnapshot(
            StartedTimestamp: 10,
            LoadStartedTimestamp: 20,
            WorkspaceStatePublishedTimestamp: 30,
            PublishedWorkspaceId: createdWorkspace.Value);

        bool reuse = RunnerSessionCoordinator.CanReusePresenterShellSync(
            "create_character",
            previousWorkspace,
            created,
            timing);
        Require(
            reuse,
            "An exact successful authoritative create must reuse Presentation's completed shell sync.");

        int fullShellSyncCount = 0;
        int retainedAndroidRefreshCount = 0;
        await RunnerSessionCoordinator.ExecutePostDialogShellSyncAsync(
            reuse,
            _ =>
            {
                fullShellSyncCount++;
                return Task.CompletedTask;
            },
            _ =>
            {
                retainedAndroidRefreshCount++;
                return Task.CompletedTask;
            },
            CancellationToken.None);
        Require(
            fullShellSyncCount == 0 && retainedAndroidRefreshCount == 1,
            "Successful create must skip exactly the one duplicate shell sync while retaining one Android refresh.");
    }

    private static async Task AmbiguousOrFailedCreateRetainsFullAndroidShellSyncAsync()
    {
        var previousWorkspace = new CharacterWorkspaceId("previous-runner");
        var createdWorkspace = new CharacterWorkspaceId("created-runner");
        CharacterOverviewState created = NewCreationOverview(createdWorkspace, 1, 1);
        var exactTiming = new NativeCreationBootstrapTimingSnapshot(
            StartedTimestamp: 10,
            LoadStartedTimestamp: 20,
            WorkspaceStatePublishedTimestamp: 30,
            PublishedWorkspaceId: createdWorkspace.Value);
        DesktopDialogState stillOpen = new(
            "dialog.new_character",
            "New runner",
            null,
            [],
            [new DesktopDialogAction("create_character", "Create")]);
        (string Name, string ActionId, CharacterWorkspaceId? Before, CharacterOverviewState State, NativeCreationBootstrapTimingSnapshot? Timing)[] rejected =
        [
            ("other action", "save", previousWorkspace, created, exactTiming),
            ("missing timing", "create_character", previousWorkspace, created, null),
            ("load start absent", "create_character", previousWorkspace, created,
                exactTiming with { LoadStartedTimestamp = 0 }),
            ("workspace publication absent", "create_character", previousWorkspace, created,
                exactTiming with { WorkspaceStatePublishedTimestamp = 0 }),
            ("published workspace mismatch", "create_character", previousWorkspace, created,
                exactTiming with { PublishedWorkspaceId = "different-runner" }),
            ("same workspace", "create_character", createdWorkspace, created, exactTiming),
            ("presenter failure", "create_character", previousWorkspace,
                created with { Error = "bootstrap failed" }, exactTiming),
            ("presenter still busy", "create_character", previousWorkspace,
                created with { IsBusy = true }, exactTiming),
            ("dialog still open", "create_character", previousWorkspace,
                created with { ActiveDialog = stillOpen }, exactTiming),
            ("career profile", "create_character", previousWorkspace,
                created with { Profile = created.Profile! with { Created = true } }, exactTiming)
        ];

        foreach (var candidate in rejected)
        {
            bool reuse = RunnerSessionCoordinator.CanReusePresenterShellSync(
                candidate.ActionId,
                candidate.Before,
                candidate.State,
                candidate.Timing);
            Require(!reuse, $"{candidate.Name} must not reuse Presenter shell synchronization.");

            int fullShellSyncCount = 0;
            int retainedAndroidRefreshCount = 0;
            await RunnerSessionCoordinator.ExecutePostDialogShellSyncAsync(
                reuse,
                _ =>
                {
                    fullShellSyncCount++;
                    return Task.CompletedTask;
                },
                _ =>
                {
                    retainedAndroidRefreshCount++;
                    return Task.CompletedTask;
                },
                CancellationToken.None);
            Require(
                fullShellSyncCount == 1 && retainedAndroidRefreshCount == 0,
                $"{candidate.Name} must retain exactly one full Android shell sync.");
        }
    }

    private static Task PlayReviewPolicyEnforcesUsageVersionAndCooldownAsync()
    {
        DateTimeOffset now = new(2026, 8, 26, 12, 0, 0, TimeSpan.Zero);
        long threshold = PlayReviewPolicyOptions.Production.MinimumForegroundMilliseconds;
        Require(
            !PlayReviewPolicy.ShouldAttempt(
                new PlayReviewState(threshold - 1, null, null),
                "0.1.0-preview.10+10",
                now,
                PlayReviewPolicyOptions.Production),
            "The automatic review must not become eligible before one foreground hour.");
        Require(
            PlayReviewPolicy.ShouldAttempt(
                new PlayReviewState(threshold, null, null),
                "0.1.0-preview.10+10",
                now,
                PlayReviewPolicyOptions.Production),
            "The foreground threshold must admit the next safe moment.");

        PlayReviewState prior = new(
            threshold,
            now - TimeSpan.FromDays(31),
            "0.1.0-preview.10+10");
        Require(
            !PlayReviewPolicy.ShouldAttempt(
                prior,
                "0.1.0-preview.10+10",
                now,
                PlayReviewPolicyOptions.Production),
            "One app version must never receive a second production attempt.");
        Require(
            !PlayReviewPolicy.ShouldAttempt(
                prior with { LastAttemptUtc = now - TimeSpan.FromDays(29) },
                "0.1.0-preview.11+11",
                now,
                PlayReviewPolicyOptions.Production),
            "A new version must still observe the thirty-day cross-version cooldown.");
        Require(
            PlayReviewPolicy.ShouldAttempt(
                prior with { LastAttemptUtc = now - TimeSpan.FromDays(30) },
                "0.1.0-preview.11+11",
                now,
                PlayReviewPolicyOptions.Production),
            "The next version may request only after the full cooldown.");
        Require(
            !PlayReviewPolicy.ShouldAttempt(
                prior with { LastAttemptUtc = now + TimeSpan.FromDays(1) },
                "0.1.0-preview.11+11",
                now,
                PlayReviewPolicyOptions.Production),
            "A wall-clock rollback must fail closed.");
        Require(
            !PlayReviewPolicy.ShouldAttempt(
                prior with { LastAttemptUtc = null },
                "0.1.0-preview.11+11",
                now,
                PlayReviewPolicyOptions.Production),
            "Partial durable attempt history must fail closed.");
        return Task.CompletedTask;
    }

    private static Task PlayReviewSafetyRejectsEveryMutationBoundaryAsync()
    {
        PlayReviewSafetyContext safe = new(
            IsExplicitSafeSurface: true,
            IsRootNavigation: true,
            HasModal: false,
            HasActiveDialog: false,
            HasUnsavedMutation: false,
            HasActionInFlight: false);
        Require(safe.IsSafe, "The explicit clean root idle state must be eligible.");
        Require(!(safe with { IsExplicitSafeSurface = false }).IsSafe, "A wizard/editor surface must block review.");
        Require(!(safe with { IsRootNavigation = false }).IsSafe, "A nested draft/review page must block review.");
        Require(!(safe with { HasModal = true }).IsSafe, "A modal must block review.");
        Require(!(safe with { HasActiveDialog = true }).IsSafe, "A shared dialog must block review.");
        Require(!(safe with { HasUnsavedMutation = true }).IsSafe, "An unsaved mutation must block review.");
        Require(!(safe with { HasActionInFlight = true }).IsSafe, "Apply/conflict work must block review.");
        Require(!(safe with { HasBusyWork = true }).IsSafe, "Coordinator background work must block review.");
        return Task.CompletedTask;
    }

    private static async Task PlayReviewForegroundAccountingIsMonotonicAndSessionSafeAsync()
    {
        long minute = (long)TimeSpan.FromMinutes(1).TotalMilliseconds;
        var clock = new FakePlayReviewClock
        {
            UtcNow = new DateTimeOffset(2026, 8, 26, 12, 0, 0, TimeSpan.Zero),
            MonotonicMilliseconds = 10_000
        };
        var store = new FakePlayReviewStateStore(
            new PlayReviewState(59 * minute, null, null, "test-install"));
        var launcher = new FakePlayReviewLauncher { IsRuntimeAvailable = true };
        using var service = new PlayReviewService(
            store,
            clock,
            launcher,
            "0.1.0-preview.10+10");

        service.OnForegrounded();
        service.OnForegrounded();
        clock.MonotonicMilliseconds += 30_000;
        service.CheckpointForegroundUse();
        clock.MonotonicMilliseconds += 30_000;
        service.OnBackgrounded();
        service.OnBackgrounded();
        clock.MonotonicMilliseconds += 90_000;
        service.CheckpointForegroundUse();
        Require(
            service.State.ForegroundMilliseconds == 60 * minute,
            "Duplicate lifecycle callbacks must neither reset nor double-count monotonic foreground time.");
        Require(
            store.State.ForegroundMilliseconds == 60 * minute,
            "Each foreground checkpoint must durably preserve cumulative use.");

        Require(
            !await service.TryRequestAtSafeMomentAsync(SafeReviewContext()),
            "Eligibility alone must not launch without a meaningful safe success/library-idle signal.");
        service.SignalMeaningfulSuccess();
        clock.MonotonicMilliseconds +=
            (long)PlayReviewPolicy.MeaningfulSuccessWindow.TotalMilliseconds + 1;
        Require(
            !await service.TryRequestAtSafeMomentAsync(SafeReviewContext())
            && launcher.RequestCount == 0,
            "An old success signal must not let a later unrelated heartbeat launch review.");
        service.SignalMeaningfulSuccess();
        bool attempted = await service.TryRequestAtSafeMomentAsync(SafeReviewContext());
        Require(attempted && launcher.RequestCount == 1, "The injected launcher must receive one eligible attempt.");
        Require(
            store.State.LastAttemptVersion == "0.1.0-preview.10+10"
            && store.State.LastAttemptUtc == clock.UtcNow,
            "Attempt version and timestamp must be durable before invoking Play.");
        Require(
            !await service.TryRequestAtSafeMomentAsync(SafeReviewContext())
            && launcher.RequestCount == 1,
            "The same version must not issue a second request.");
    }

    private static async Task PlayReviewFakeLauncherAndSilentFailureAreInjectableAsync()
    {
        var clock = new FakePlayReviewClock
        {
            UtcNow = new DateTimeOffset(2026, 8, 26, 12, 0, 0, TimeSpan.Zero),
            MonotonicMilliseconds = 1
        };
        var throwingLauncher = new FakePlayReviewLauncher
        {
            IsRuntimeAvailable = true,
            ThrowOnRequest = true
        };
        var store = new FakePlayReviewStateStore(PlayReviewState.Empty);
        using var service = new PlayReviewService(store, clock, throwingLauncher, "debug+1");
        service.ConfigureDebugOverride(enabled: true);
        service.SignalMeaningfulSuccess();
        Require(
            await service.TryRequestAtSafeMomentAsync(SafeReviewContext()),
            "The debug override must exercise the injected launcher without an hour wait.");
        Require(
            throwingLauncher.RequestCount == 1 && store.State.LastAttemptVersion == "debug+1",
            "A Play error must be silent while retaining its durable attempt boundary.");

        var unavailableLauncher = new FakePlayReviewLauncher { IsRuntimeAvailable = false };
        var unavailableStore = new FakePlayReviewStateStore(PlayReviewState.Empty);
        using var unavailable = new PlayReviewService(
            unavailableStore,
            clock,
            unavailableLauncher,
            "debug+2");
        unavailable.ConfigureDebugOverride(enabled: true);
        unavailable.SignalMeaningfulSuccess();
        Require(
            !await unavailable.TryRequestAtSafeMomentAsync(SafeReviewContext())
            && unavailableStore.State.LastAttemptUtc is null,
            "A non-Play install must fail harmlessly without consuming an attempt.");
    }

    private static async Task PlayReviewInstallGateAndBackupBindingFailClosedAsync()
    {
        PlayReviewInstallContext canonical = new(
            PlayReviewPolicy.CanonicalApplicationId,
            PlayReviewPolicy.GooglePlayInstallerPackage,
            "install-current",
            IsReleaseBuild: true);
        Require(
            PlayReviewPolicy.IsEligibleInstallation(canonical, explicitTestOverride: false),
            "Only the canonical release package installed by Google Play may auto-request.");
        foreach (PlayReviewInstallContext ineligible in new[]
                 {
                     canonical with { ApplicationId = "com.myexternalbrain.chummer.sidecar" },
                     canonical with { InstallerPackageName = "com.android.shell" },
                     canonical with { InstallerPackageName = "org.fdroid.fdroid" },
                     canonical with { IsReleaseBuild = false },
                     canonical with { InstallIdentity = string.Empty }
                 })
        {
            Require(
                !PlayReviewPolicy.IsEligibleInstallation(ineligible, explicitTestOverride: false),
                $"A sidecar/debug/ADB/alternate-store install escaped the production gate: {ineligible}");
            Require(
                PlayReviewPolicy.IsEligibleInstallation(ineligible, explicitTestOverride: true),
                "The explicit test override must remain injectable without weakening production.");
        }

        var launcher = new FakePlayReviewLauncher
        {
            IsRuntimeAvailable = true,
            InstallContext = canonical
        };
        var restoredBackup = new FakePlayReviewStateStore(new PlayReviewState(
            PlayReviewPolicyOptions.Production.MinimumForegroundMilliseconds,
            null,
            null,
            "install-from-another-device"));
        var clock = new FakePlayReviewClock
        {
            UtcNow = new DateTimeOffset(2026, 8, 26, 12, 0, 0, TimeSpan.Zero),
            MonotonicMilliseconds = 100
        };
        using var service = new PlayReviewService(restoredBackup, clock, launcher, "release+10");
        Require(
            service.State.ForegroundMilliseconds == 0
            && service.State.InstallIdentity == "install-current",
            "Restored policy state must reset when the no-backup install identity changes.");

        using var killed = new PlayReviewService(
            new FakePlayReviewStateStore(PlayReviewState.Empty with { InstallIdentity = "install-current" }),
            clock,
            launcher,
            "release+10",
            automaticFlowEnabled: false);
        killed.ConfigureDebugOverride(enabled: true);
        killed.SignalMeaningfulSuccess();
        Require(
            !await killed.TryRequestAtSafeMomentAsync(SafeReviewContext()),
            "The build/local kill switch must dominate the debug override.");
    }

    private static Task PlayReviewFileStateRoundTripsOnlyLocalPolicyDataAsync()
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            $"chummer-play-review-{Guid.NewGuid():N}");
        try
        {
            var store = new FilePlayReviewStateStore(directory);
            var expected = new PlayReviewState(
                ForegroundMilliseconds: 3_600_000,
                LastAttemptUtc: new DateTimeOffset(2026, 8, 26, 12, 0, 0, TimeSpan.Zero),
                LastAttemptVersion: "0.1.0-preview.10+10",
                InstallIdentity: "local-install-identity");
            store.Save(expected);
            Require(store.Load() == expected, "The local policy store must round-trip exactly its policy fields.");
            string json = File.ReadAllText(Path.Combine(directory, "play-review-policy.json"));
            Require(
                json.Contains("foregroundMilliseconds", StringComparison.Ordinal)
                && json.Contains("lastAttemptUtc", StringComparison.Ordinal)
                && json.Contains("lastAttemptVersion", StringComparison.Ordinal)
                && json.Contains("installIdentity", StringComparison.Ordinal),
                "The policy store lost a required local field.");
            foreach (string forbidden in new[] { "rating", "stars", "displayed", "submitted", "analytics", "telemetry" })
            {
                Require(
                    !json.Contains(forbidden, StringComparison.OrdinalIgnoreCase),
                    $"The policy store must not persist review telemetry: {forbidden}");
            }
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        return Task.CompletedTask;
    }

    private static PlayReviewSafetyContext SafeReviewContext()
        => new(
            IsExplicitSafeSurface: true,
            IsRootNavigation: true,
            HasModal: false,
            HasActiveDialog: false,
            HasUnsavedMutation: false,
            HasActionInFlight: false);

    private static async Task SlowCreationDashboardProjectionDoesNotBlockCallerAsync()
    {
        using var queue = new LatestBackgroundProjectionQueue<string, string>();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var completion = new TaskCompletionSource<BackgroundProjectionCompletion<string, string>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        queue.Completed += value => completion.TrySetResult(value);

        bool scheduled = queue.TryRequest(
            "workspace-1/revision-1/source-a",
            (_, cancellationToken) =>
            {
                entered.Set();
                release.Wait(cancellationToken);
                return "authoritative";
            },
            out BackgroundProjectionRequest<string> request);

        Require(scheduled, "The initial dashboard projection must be scheduled once.");
        Require(entered.Wait(TimeSpan.FromSeconds(5)), "The slow projection never entered its worker.");
        Require(
            !completion.Task.IsCompleted,
            "Request returned only after the slow projection completed; this would block Save rerendering.");
        Require(
            !queue.TryAccept(request),
            "A projection must not be accepted before its background result is ready.");

        release.Set();
        BackgroundProjectionCompletion<string, string> completed = await completion.Task
            .WaitAsync(TimeSpan.FromSeconds(5));
        Require(completed.Request == request, "The completed generation changed unexpectedly.");
        Require(completed.Result == "authoritative", "The worker result was not preserved.");
        Require(queue.TryAccept(completed.Request), "The exact completed generation was not accepted.");
    }

    private static Task CapturedCreationAuthorityAvoidsUiThreadReloadAsync()
    {
        var captured = new object();
        int loadCount = 0;
        object? reused = CreationPageAuthorityCache.Resolve(
            captured,
            candidate => ReferenceEquals(candidate, captured),
            () =>
            {
                loadCount++;
                return new object();
            });
        Require(
            ReferenceEquals(reused, captured) && loadCount == 0,
            "A current dashboard authority was synchronously reloaded on deep navigation.");

        var refreshed = new object();
        object? reloaded = CreationPageAuthorityCache.Resolve(
            captured,
            _ => false,
            () =>
            {
                loadCount++;
                return refreshed;
            });
        Require(
            ReferenceEquals(reloaded, refreshed) && loadCount == 1,
            "A stale dashboard authority did not reload exactly once from the current workspace.");
        return Task.CompletedTask;
    }

    private static Task CreationProjectionSchedulingPrioritizesWizardAllocationAsync()
    {
        CreationDashboardAuthorityPhaseProgress initial =
            CreationDashboardAuthorityPhaseProgress.ForBuildMethod(CharacterCreationBuildMethods.Priority);
        Require(CreationDashboardAuthorityPhaseProgress.ForBuildMethod(CharacterCreationBuildMethods.SumToTen) == initial,
            "Sum-to-Ten must load the same typed Skills authority as Priority, not mark it NotApplicable.");
        Require(
            CreationDashboardProjectionScheduler.NextBatch(initial).SequenceEqual(
                [CreationDashboardAuthorityPhase.Prerequisite]),
            "Priority Creation started lower-value projections before prerequisite authority.");

        CreationDashboardAuthorityPhaseProgress prerequisiteReady = initial.WithTerminal(
            CreationDashboardAuthorityPhase.Prerequisite,
            failed: false);
        Require(
            CreationDashboardProjectionScheduler.NextBatch(prerequisiteReady).SequenceEqual(
                [CreationDashboardAuthorityPhase.Attributes, CreationDashboardAuthorityPhase.Skills]),
            "Priority Creation did not give the two allocation projections exclusive next-batch priority.");
        Require(
            CreationDashboardProjectionScheduler.ShouldRenderAfterCompletion(
                CreationDashboardAuthorityPhase.Prerequisite,
                prerequisiteReady),
            "Priority Creation did not render its prerequisite authority as soon as it was ready.");

        CreationDashboardAuthorityPhaseProgress attributesReady = prerequisiteReady
            .WithTerminal(CreationDashboardAuthorityPhase.Attributes, failed: false);
        Require(
            !CreationDashboardProjectionScheduler.ShouldRenderAfterCompletion(
                CreationDashboardAuthorityPhase.Attributes,
                attributesReady),
            "Priority Creation rebuilt the dashboard before its allocation batch was terminal.");
        Require(
            CreationDashboardProjectionScheduler.ShouldAdvanceWithoutRenderAfterCompletion(
                CreationDashboardAuthorityPhase.Attributes,
                attributesReady),
            "Priority Creation left a loader slot idle while Skills was still running.");
        Require(
            CreationDashboardProjectionScheduler.NextBatch(attributesReady).SequenceEqual(
                [CreationDashboardAuthorityPhase.Skills, CreationDashboardAuthorityPhase.Contacts]),
            "A completed Attributes load did not admit Contacts alongside the existing Skills load.");
        CreationDashboardAuthorityPhaseProgress contactsAheadOfSkills = attributesReady
            .WithTerminal(CreationDashboardAuthorityPhase.Contacts, failed: false);
        Require(
            CreationDashboardProjectionScheduler.NextBatch(contactsAheadOfSkills).SequenceEqual(
                [CreationDashboardAuthorityPhase.Skills, CreationDashboardAuthorityPhase.Resources]),
            "Resources unnecessarily waited for the slower Skills load after Contacts completed.");
        Require(
            CreationDashboardProjectionScheduler.ShouldAdvanceWithoutRenderAfterCompletion(
                CreationDashboardAuthorityPhase.Contacts, contactsAheadOfSkills),
            "Contacts completion did not refill its free loader slot.");
        CreationDashboardAuthorityPhaseProgress resourcesAheadOfSkills = contactsAheadOfSkills
            .WithTerminal(CreationDashboardAuthorityPhase.Resources, failed: false);
        Require(
            !CreationDashboardProjectionScheduler.ShouldRenderAfterCompletion(
                CreationDashboardAuthorityPhase.Resources, resourcesAheadOfSkills),
            "Resources completion prematurely rendered a terminal dashboard while Skills was loading.");
        Require(
            CreationDashboardProjectionScheduler.ShouldRenderAfterCompletion(
                CreationDashboardAuthorityPhase.Skills,
                resourcesAheadOfSkills.WithTerminal(CreationDashboardAuthorityPhase.Skills, failed: false)),
            "A last-finishing Skills load did not render the completed dashboard.");
        CreationDashboardAuthorityPhaseProgress skillsReady = prerequisiteReady
            .WithTerminal(CreationDashboardAuthorityPhase.Skills, failed: false);
        Require(
            CreationDashboardProjectionScheduler.NextBatch(skillsReady).SequenceEqual(
                [CreationDashboardAuthorityPhase.Attributes, CreationDashboardAuthorityPhase.Contacts]),
            "A completed Skills load left a free loader slot idle behind slower Attributes.");

        CreationDashboardAuthorityPhaseProgress allocationReady = prerequisiteReady
            .WithTerminal(CreationDashboardAuthorityPhase.Attributes, failed: false)
            .WithTerminal(CreationDashboardAuthorityPhase.Skills, failed: false);
        Require(
            CreationDashboardProjectionScheduler.NextBatch(allocationReady).SequenceEqual(
                [CreationDashboardAuthorityPhase.Contacts, CreationDashboardAuthorityPhase.Resources]),
            "Terminal allocation projections did not leave both remaining loader slots available.");
        Require(
            !CreationDashboardProjectionScheduler.ShouldRenderAfterCompletion(
                CreationDashboardAuthorityPhase.Skills,
                allocationReady),
            "Priority Creation rebuilt the dashboard merely to schedule its final batch.");
        Require(
            CreationDashboardProjectionScheduler.ShouldAdvanceWithoutRenderAfterCompletion(
                CreationDashboardAuthorityPhase.Skills,
                allocationReady),
            "Priority Creation did not advance its final batch without a full dashboard rebuild.");

        CreationDashboardAuthorityPhaseProgress contactsReady = allocationReady.WithTerminal(
            CreationDashboardAuthorityPhase.Contacts,
            failed: false);
        Require(
            !CreationDashboardProjectionScheduler.ShouldRenderAfterCompletion(
                CreationDashboardAuthorityPhase.Contacts,
                contactsReady),
            "Priority Creation rebuilt before its final batch was terminal.");

        CreationDashboardAuthorityPhaseProgress allReady = contactsReady.WithTerminal(
            CreationDashboardAuthorityPhase.Resources,
            failed: false);
        Require(
            CreationDashboardProjectionScheduler.ShouldRenderAfterCompletion(
                CreationDashboardAuthorityPhase.Resources,
                allReady),
            "Priority Creation did not rebuild after its final batch became terminal.");

        CreationDashboardAuthorityPhaseProgress lifeModules =
            CreationDashboardAuthorityPhaseProgress.ForBuildMethod("life-modules");
        Require(
            CreationDashboardProjectionScheduler.NextBatch(lifeModules).SequenceEqual(
                [CreationDashboardAuthorityPhase.Contacts]),
            "A build method without prerequisite allocation authority did not proceed directly to Contacts.");

        // Exhaust every completion order, including failed domain loads. Pending
        // requests must keep their place, no terminal result may be reloaded,
        // and at most two independent domain loaders may be active at once.
        CreationDashboardAuthorityPhase[] domains =
        [CreationDashboardAuthorityPhase.Attributes, CreationDashboardAuthorityPhase.Skills,
            CreationDashboardAuthorityPhase.Contacts, CreationDashboardAuthorityPhase.Resources];
        void CompleteEveryOrder(CreationDashboardAuthorityPhaseProgress progress)
        {
            CreationDashboardAuthorityPhase[] batch =
                CreationDashboardProjectionScheduler.NextBatch(progress).ToArray();
            Require(batch.Length <= 2 && batch.Distinct().Count() == batch.Length,
                "Creation exceeded its two distinct background loader slots.");
            if (batch.Length == 0)
            {
                Require(!progress.HasLoading, "Creation stranded a pending domain load.");
                return;
            }
            foreach (CreationDashboardAuthorityPhase phase in batch)
            foreach (bool failed in new[] { false, true })
            {
                CreationDashboardAuthorityPhaseProgress next = progress.WithTerminal(phase, failed);
                CreationDashboardAuthorityPhase[] nextBatch =
                    CreationDashboardProjectionScheduler.NextBatch(next).ToArray();
                Require(!nextBatch.Contains(phase), "Creation replayed a completed loader.");
                Require(batch.Where(candidate => candidate != phase).All(nextBatch.Contains),
                    "Creation evicted a still-running loader to admit a third concurrent operation.");
                Require(CreationDashboardProjectionScheduler.ShouldRenderAfterCompletion(phase, next)
                        == !next.HasLoading,
                    "Creation terminal rendering depended on the completion order.");
                Require(CreationDashboardProjectionScheduler.ShouldAdvanceWithoutRenderAfterCompletion(phase, next)
                        == next.HasLoading,
                    "Creation left a free loader slot idle or rescheduled a terminal dashboard.");
                CompleteEveryOrder(next);
            }
        }
        CompleteEveryOrder(prerequisiteReady);
        foreach (CreationDashboardAuthorityPhase phase in domains)
            Require(!CreationDashboardProjectionScheduler.NextBatch(initial).Contains(phase),
                "A lower-priority domain started before the prerequisite authority completed.");

        return Task.CompletedTask;
    }

    private static Task CreationSkillsCatalogPagingBoundsNativeControlMaterializationAsync()
    {
        const int pageSize = 20;
        Require(
            CreationSkillsCatalogPaging.NormalizeOffset(0, 87, pageSize) == 0,
            "The first Skills catalog page did not begin at zero.");
        Require(
            CreationSkillsCatalogPaging.NextOffset(0, 87, pageSize) == 20,
            "The Skills catalog did not advance by one bounded native-control page.");
        Require(
            CreationSkillsCatalogPaging.NextOffset(80, 87, pageSize) == 80,
            "The final partial Skills page advanced beyond the catalog.");
        Require(
            CreationSkillsCatalogPaging.PreviousOffset(40, pageSize) == 20,
            "The Skills catalog did not return by one page.");
        Require(
            CreationSkillsCatalogPaging.NormalizeOffset(400, 87, pageSize) == 80,
            "A stale Skills offset was not clamped to the current authority.");
        Require(
            CreationSkillsCatalogPaging.NormalizeOffset(20, 0, pageSize) == 0,
            "An empty Skills catalog retained a stale offset.");
        return Task.CompletedTask;
    }

    private static async Task PrerequisiteAuthorityPublishesBeforeSlowLaterPhasesAsync()
    {
        using var prerequisiteQueue = new LatestBackgroundProjectionQueue<string, string>();
        using var attributesQueue = new LatestBackgroundProjectionQueue<string, string>();
        using var skillsQueue = new LatestBackgroundProjectionQueue<string, string>();
        using var attributesEntered = new ManualResetEventSlim();
        using var skillsEntered = new ManualResetEventSlim();
        using var releaseLaterPhases = new ManualResetEventSlim();
        var prerequisiteReady = new TaskCompletionSource<BackgroundProjectionCompletion<string, string>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var attributesReady = new TaskCompletionSource<BackgroundProjectionCompletion<string, string>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var skillsReady = new TaskCompletionSource<BackgroundProjectionCompletion<string, string>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        prerequisiteQueue.Completed += value => prerequisiteReady.TrySetResult(value);
        attributesQueue.Completed += value => attributesReady.TrySetResult(value);
        skillsQueue.Completed += value => skillsReady.TrySetResult(value);

        attributesQueue.TryRequest(
            "bound-revision",
            (_, cancellationToken) =>
            {
                attributesEntered.Set();
                releaseLaterPhases.Wait(cancellationToken);
                return "attributes";
            },
            out _);
        skillsQueue.TryRequest(
            "bound-revision",
            (_, cancellationToken) =>
            {
                skillsEntered.Set();
                releaseLaterPhases.Wait(cancellationToken);
                return "skills";
            },
            out _);
        Require(attributesEntered.Wait(TimeSpan.FromSeconds(5)), "The Attributes phase never started.");
        Require(skillsEntered.Wait(TimeSpan.FromSeconds(5)), "The Skills phase never started.");

        prerequisiteQueue.TryRequest(
            "bound-revision",
            (_, _) => "prerequisite",
            out BackgroundProjectionRequest<string> prerequisiteRequest);
        BackgroundProjectionCompletion<string, string> prerequisite = await prerequisiteReady.Task
            .WaitAsync(TimeSpan.FromSeconds(5));
        Require(
            prerequisiteQueue.TryTake(prerequisiteRequest, out string accepted, out Exception? error),
            "The prerequisite terminal outcome was not independently consumable.");
        Require(error is null && accepted == "prerequisite", "The prerequisite outcome changed during acceptance.");
        Require(
            !attributesReady.Task.IsCompleted && !skillsReady.Task.IsCompleted,
            "A later phase had to finish before prerequisite authority was publishable.");

        releaseLaterPhases.Set();
        await Task.WhenAll(attributesReady.Task, skillsReady.Task).WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static Task CreationAuthorityPhaseMergesAreIndependentAndDeterministicAsync()
    {
        CreationDashboardAuthorityPhaseProgress initial =
            CreationDashboardAuthorityPhaseProgress.ForBuildMethod(CharacterCreationBuildMethods.Priority);
        Require(
            initial.Prerequisite == CreationDashboardAuthorityPhaseState.Loading
            && initial.Attributes == CreationDashboardAuthorityPhaseState.Loading
            && initial.Skills == CreationDashboardAuthorityPhaseState.Loading
            && initial.Contacts == CreationDashboardAuthorityPhaseState.Loading,
            "Priority must begin with every authority phase explicitly fail-closed and loading.");
        Require(
            initial.HasLoading && initial.LoadingCount == 5,
            "Priority must expose every pending authority phase to the progressive phone loading state.");

        CreationDashboardAuthorityPhaseProgress prerequisiteAccepted = initial.WithTerminal(
            CreationDashboardAuthorityPhase.Prerequisite,
            failed: false);
        Require(
            prerequisiteAccepted.Prerequisite == CreationDashboardAuthorityPhaseState.Ready
            && prerequisiteAccepted.Attributes == CreationDashboardAuthorityPhaseState.Loading
            && prerequisiteAccepted.Skills == CreationDashboardAuthorityPhaseState.Loading
            && prerequisiteAccepted.Contacts == CreationDashboardAuthorityPhaseState.Loading,
            "Accepting prerequisite authority must not wait for or invent later phase outcomes.");

        CreationDashboardAuthorityPhaseProgress laterFailure = prerequisiteAccepted
            .WithTerminal(CreationDashboardAuthorityPhase.Skills, failed: false)
            .WithTerminal(CreationDashboardAuthorityPhase.Attributes, failed: true)
            .WithTerminal(CreationDashboardAuthorityPhase.Contacts, failed: false);
        Require(
            laterFailure.Prerequisite == CreationDashboardAuthorityPhaseState.Ready,
            "A failed later phase erased already accepted prerequisite authority.");
        Require(
            laterFailure.Attributes == CreationDashboardAuthorityPhaseState.Failed
            && laterFailure.Skills == CreationDashboardAuthorityPhaseState.Ready
            && laterFailure.Contacts == CreationDashboardAuthorityPhaseState.Ready,
            "Out-of-order later phase merges were not deterministic and isolated.");
        Require(
            laterFailure.HasLoading && laterFailure.LoadingCount == 1,
            "A terminal failure must not hide the independently pending Resources phase.");

        CreationDashboardAuthorityPhaseProgress terminal = laterFailure.WithTerminal(
            CreationDashboardAuthorityPhase.Resources,
            failed: false);
        Require(
            !terminal.HasLoading && terminal.LoadingCount == 0,
            "A terminal dashboard retained a false progressive-loading state.");

        CreationDashboardAuthorityPhaseProgress sumToTen =
            CreationDashboardAuthorityPhaseProgress.ForBuildMethod(CharacterCreationBuildMethods.SumToTen);
        Require(
            sumToTen.Prerequisite == CreationDashboardAuthorityPhaseState.Loading
            && sumToTen.Attributes == CreationDashboardAuthorityPhaseState.Loading
            && sumToTen.Skills == CreationDashboardAuthorityPhaseState.Loading
            && sumToTen.Contacts == CreationDashboardAuthorityPhaseState.Loading
            && sumToTen.Resources == CreationDashboardAuthorityPhaseState.Loading
            && sumToTen.LoadingCount == 5,
            "Sum-to-Ten must load its supported Skills authority independently of Contacts.");
        foreach (string buildMethod in new[] { CharacterCreationBuildMethods.Karma, CharacterCreationBuildMethods.LifeModules })
        {
            CreationDashboardAuthorityPhaseProgress independentContacts =
                CreationDashboardAuthorityPhaseProgress.ForBuildMethod(buildMethod);
            Require(
                independentContacts.Prerequisite == CreationDashboardAuthorityPhaseState.NotApplicable
                && independentContacts.Attributes == CreationDashboardAuthorityPhaseState.NotApplicable
                && independentContacts.Skills == CreationDashboardAuthorityPhaseState.NotApplicable
                && independentContacts.Contacts == CreationDashboardAuthorityPhaseState.Loading
                && independentContacts.Resources == CreationDashboardAuthorityPhaseState.NotApplicable
                && independentContacts.LoadingCount == 1,
                "Contacts must remain an independent Core phase without a Priority-based allocation.");
        }
        return Task.CompletedTask;
    }

    private static async Task CreationNavigationRefreshDefersUntilSuccessfulDepartureAsync()
    {
        var lease = new CreationNavigationRefreshLease();
        long pressGeneration = lease.BeginPress();
        Require(lease.IsActive, "Pressed did not acquire the Creation navigation refresh lease.");
        Require(
            lease.TryDeferRefresh() && lease.HasPendingRefresh,
            "A typed completion rebuilt the dashboard during a pressed navigation gesture.");
        var runner = new CreationNavigationActionRunner(lease);
        CreationNavigationActionResult result = await runner.RunAsync(
            pressGeneration,
            static () => Task.CompletedTask,
            static () => true);
        Require(
            result.Claimed && result.Departed && !result.RefreshRequired,
            "A successful route departure flushed the superseded dashboard refresh.");
        Require(
            !lease.IsActive && !lease.HasPendingRefresh,
            "A successful route departure retained the Creation refresh lease.");
    }

    private static async Task CreationReleasedCleanupIsDeferredAndClickedPromotionWinsAsync()
    {
        var posted = new Queue<(TimeSpan Delay, Action Callback)>();
        var scheduler = new CreationNavigationReleaseScheduler((delay, callback) =>
        {
            posted.Enqueue((delay, callback));
            return true;
        });
        var lease = new CreationNavigationRefreshLease();
        long pressGeneration = lease.BeginPress();
        Require(lease.TryDeferRefresh(), "Pressed did not retain the pending refresh.");
        bool rejectedZeroDelay = false;
        try
        {
            scheduler.TrySchedule(TimeSpan.Zero, static () => { });
        }
        catch (ArgumentOutOfRangeException)
        {
            rejectedZeroDelay = true;
        }
        Require(rejectedZeroDelay, "Released cleanup accepted a same-turn zero delay.");
        bool releaseFlush = false;
        TimeSpan releaseDelay = TimeSpan.FromMilliseconds(100);
        Require(
            scheduler.TrySchedule(
                releaseDelay,
                () => releaseFlush = lease.CancelPress(pressGeneration)),
            "Released cleanup was not posted to the owning dispatcher.");
        Require(
            posted.Count == 1
            && posted.Peek().Delay == releaseDelay
            && posted.Peek().Delay > TimeSpan.Zero
            && !releaseFlush
            && lease.IsActive,
            "Released cleanup did not retain its positive settlement delay before Clicked.");

        var runner = new CreationNavigationActionRunner(lease);
        TaskCompletionSource navigation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<CreationNavigationActionResult> run = runner.RunAsync(
            pressGeneration,
            () => navigation.Task,
            static () => false);
        posted.Dequeue().Callback();
        Require(
            !releaseFlush && lease.IsActive,
            "The deferred Released callback canceled a Clicked navigation claim.");
        navigation.SetResult();
        CreationNavigationActionResult result = await run;
        Require(
            result.Claimed && result.RefreshRequired,
            "Clicked did not promote and later flush the pending navigation refresh.");
    }

    private static async Task RejectedCreationReleasePostRetainsLeaseForClickedAsync()
    {
        var scheduler = new CreationNavigationReleaseScheduler(static (_, _) => false);
        var lease = new CreationNavigationRefreshLease();
        long pressGeneration = lease.BeginPress();
        Require(lease.TryDeferRefresh(), "The pressed route did not retain its refresh.");
        Require(
            !scheduler.TrySchedule(
                TimeSpan.FromMilliseconds(100),
                () => lease.CancelPress(pressGeneration)),
            "The rejecting dispatcher reported a scheduled Released cleanup.");
        Require(
            lease.IsActive && lease.HasPendingRefresh,
            "A rejected dispatcher post canceled or refreshed inline before Clicked.");

        var runner = new CreationNavigationActionRunner(lease);
        CreationNavigationActionResult result = await runner.RunAsync(
            pressGeneration,
            static () => Task.CompletedTask,
            static () => false);
        Require(
            result.Claimed && result.RefreshRequired && !lease.IsActive,
            "Clicked could not safely promote a lease after its Released post was rejected.");
    }

    private static Task StaleCreationReleaseGenerationCannotCancelNewerPressAsync()
    {
        var posted = new Queue<Action>();
        var scheduler = new CreationNavigationReleaseScheduler((_, callback) =>
        {
            posted.Enqueue(callback);
            return true;
        });
        var lease = new CreationNavigationRefreshLease();
        long staleGeneration = lease.BeginPress();
        Require(lease.TryDeferRefresh(), "The first press did not retain its refresh.");
        Require(
            scheduler.TrySchedule(
                TimeSpan.FromMilliseconds(100),
                () => lease.CancelPress(staleGeneration)),
            "The stale release callback was not scheduled.");
        long currentGeneration = lease.BeginPress();
        Require(
            currentGeneration != staleGeneration,
            "A newer press reused the stale release generation.");
        posted.Dequeue()();
        Require(
            lease.IsActive && lease.HasPendingRefresh,
            "A stale Released callback canceled the newer pressed lease.");
        Require(
            lease.CancelPress(currentGeneration),
            "The current press did not flush the one coalesced refresh.");
        return Task.CompletedTask;
    }

    private static Task CancelledCreationNavigationPressFlushesExactlyOnceAsync()
    {
        var lease = new CreationNavigationRefreshLease();
        long pressGeneration = lease.BeginPress();
        Require(lease.TryDeferRefresh(), "The pressed gesture did not defer its refresh.");
        Require(
            lease.CancelPress(pressGeneration),
            "A canceled press did not request the one deferred dashboard refresh.");
        Require(
            !lease.CancelPress(pressGeneration) && !lease.HasPendingRefresh,
            "A canceled press flushed its deferred refresh more than once.");
        return Task.CompletedTask;
    }

    private static Task FailedCreationNavigationFlushesExactlyOnceAsync()
    {
        var lease = new CreationNavigationRefreshLease();
        long pressGeneration = lease.BeginPress();
        Require(
            lease.TryBeginNavigation(pressGeneration, out long navigationGeneration),
            "Navigation did not claim the pressed lease.");
        Require(lease.TryDeferRefresh(), "Navigation did not retain a concurrent refresh.");
        Require(
            lease.CompleteNavigation(navigationGeneration, departed: false),
            "A navigation failure did not request the deferred dashboard refresh.");
        Require(
            !lease.CompleteNavigation(navigationGeneration, departed: false)
            && !lease.HasPendingRefresh,
            "A navigation failure flushed its deferred refresh more than once.");
        return Task.CompletedTask;
    }

    private static async Task ThrowingCreationNavigationIsContainedAndFlushesOnceAsync()
    {
        var lease = new CreationNavigationRefreshLease();
        long pressGeneration = lease.BeginPress();
        Require(lease.TryDeferRefresh(), "The throwing route did not defer its refresh.");
        var runner = new CreationNavigationActionRunner(lease);
        CreationNavigationActionResult result = await runner.RunAsync(
            pressGeneration,
            static () => throw new InvalidOperationException("route failed"),
            static () => false);
        Require(
            result.Claimed
            && result.Error is InvalidOperationException
            && result.Error.Message == "route failed"
            && result.RefreshRequired,
            "A throwing selected route escaped or lost its one deferred refresh.");
        Require(
            !lease.IsActive && !lease.HasPendingRefresh,
            "A throwing selected route retained its completed lease.");
    }

    private static async Task ThrowingCreationDepartureObservationCannotStrandLeaseAsync()
    {
        var lease = new CreationNavigationRefreshLease();
        long pressGeneration = lease.BeginPress();
        Require(lease.TryDeferRefresh(), "The route observer test did not retain its refresh.");
        var runner = new CreationNavigationActionRunner(lease);
        CreationNavigationActionResult result = await runner.RunAsync(
            pressGeneration,
            static () => Task.CompletedTask,
            static () => throw new InvalidOperationException("route observation failed"));
        Require(
            result.Claimed
            && result.Error is InvalidOperationException
            && result.RefreshRequired
            && !lease.IsActive,
            "A throwing departure observer stranded the navigation claim or pending refresh.");
    }

    private static async Task DuplicateCreationNavigationClickIsRejectedAsync()
    {
        var lease = new CreationNavigationRefreshLease();
        long pressGeneration = lease.BeginPress();
        var runner = new CreationNavigationActionRunner(lease);
        TaskCompletionSource navigation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<CreationNavigationActionResult> first = runner.RunAsync(
            pressGeneration,
            () => navigation.Task,
            static () => false);
        CreationNavigationActionResult duplicate = await runner.RunAsync(
            pressGeneration,
            static () => Task.CompletedTask,
            static () => false);
        Require(
            !duplicate.Claimed,
            "A duplicate Clicked event acquired a second Creation navigation claim.");
        navigation.SetResult();
        CreationNavigationActionResult completed = await first;
        Require(completed.Claimed, "The original Creation navigation lost its claim.");
    }

    private static Task CreationNavigationRefreshCoalescesTypedAndFinalizationCompletionsAsync()
    {
        var lease = new CreationNavigationRefreshLease();
        long pressGeneration = lease.BeginPress();
        for (int index = 0; index < 5; index++)
        {
            Require(
                lease.TryDeferRefresh(),
                "A typed authority completion bypassed the active navigation lease.");
        }
        Require(
            lease.TryDeferRefresh(),
            "The finalization authority completion bypassed the active navigation lease.");
        Require(
            lease.TryBeginNavigation(pressGeneration, out long navigationGeneration),
            "Coalesced completions could not promote the pressed lease.");
        Require(
            lease.CompleteNavigation(navigationGeneration, departed: false),
            "Coalesced typed and finalization completions did not flush after navigation cancellation.");
        Require(
            !lease.CompleteNavigation(navigationGeneration, departed: false),
            "Coalesced completions produced more than one destructive dashboard refresh.");
        return Task.CompletedTask;
    }

    private static Task TerminalCreationFailureDoesNotBlockUnrelatedReadyRouteAsync()
    {
        CharacterCreationWizardStageState resources = ConservativeStage(
            CharacterCreationWizardStepIds.Resources);
        Require(
            BuildPageUiProjection.CanOpenExactTypedCreationStage(
                resources,
                CharacterCreationWizardStepIds.Resources,
                exactTypedAuthorityReady: true),
            "An unrelated terminal Creation failure blocked an exact ready Resources route.");

        var lease = new CreationNavigationRefreshLease();
        Require(
            !lease.TryDeferRefresh(),
            "A terminal background failure acquired a navigation lease without a press.");
        return Task.CompletedTask;
    }

    private static Task CreationDashboardReadyMarkerRequiresCurrentTerminalAuthorityAsync()
    {
        var workspaceId = new CharacterWorkspaceId("phone-dashboard-ready-marker");
        CharacterOverviewState overview = NewCreationOverview(workspaceId, 12, 11);
        var snapshot = new CharacterCreationWizardSnapshot(
            CharacterCreationWizardSchemas.SnapshotV1,
            workspaceId.Value,
            WorkspaceRevision: 12,
            ContentDigest: CanonicalDigest('1'),
            SourceDigest: CanonicalDigest('2'),
            RulesetDefaults.Sr5,
            RuntimeFingerprint: string.Empty,
            CharacterCreationBuildMethods.Priority,
            CharacterCreated: false,
            CharacterCreationWizardStepIds.Foundation,
            [],
            [],
            new Dictionary<string, IReadOnlyList<CharacterCreationLegalOption>>(),
            [],
            [],
            CanFinalize: false,
            SnapshotDigest: CanonicalDigest('4'));
        Require(
            CreationDashboardProjectionBinding.TryCreate(
                overview,
                snapshot,
                out CreationDashboardProjectionBinding? binding)
            && binding is not null,
            "The exact dashboard marker fixture did not produce a current binding.");

        CreationDashboardAuthorityPhaseProgress ready =
            CreationDashboardAuthorityPhaseProgress
                .ForBuildMethod(CharacterCreationBuildMethods.Priority)
                .WithTerminal(CreationDashboardAuthorityPhase.Prerequisite, failed: false)
                .WithTerminal(CreationDashboardAuthorityPhase.Attributes, failed: false)
                .WithTerminal(CreationDashboardAuthorityPhase.Skills, failed: false)
                .WithTerminal(CreationDashboardAuthorityPhase.Contacts, failed: false)
                .WithTerminal(CreationDashboardAuthorityPhase.Resources, failed: false);
        var projection = new CreationDashboardAuthorityProjection(
            binding!,
            ready,
            Prerequisite: null,
            Attributes: null,
            Skills: null,
            Contacts: null,
            Resources: null);
        CreationDashboardRouteReadyMarker? marker =
            BuildPageUiProjection.CreationDashboardRouteReady(
                overview,
                snapshot,
                projection);
        Require(
            marker is
            {
                Schema: "chummer.android.creation-dashboard-route-ready/v1",
                RouteAutomationId: "phone-runner-create",
                DashboardAutomationId: "creation-wizard-dashboard",
                CharacterCreated: false,
                AuthorityReady: true
            }
            && marker.WorkspaceId == workspaceId.Value
            && marker.ContentRevision == 12
            && marker.SavedRevision == 11
            && marker.RuntimeFingerprint == string.Empty
            && marker.BuildMethod == CharacterCreationBuildMethods.Priority
            && marker.SnapshotDigest == snapshot.SnapshotDigest,
            "The ready marker did not preserve the exact current workspace, typed build method, absent runtime authority, and route authority.");

        Require(
            BuildPageUiProjection.CreationDashboardRouteReady(
                overview,
                snapshot,
                projection with
                {
                    Progress = ready with
                    {
                        Contacts = CreationDashboardAuthorityPhaseState.Loading
                    }
                }) is null,
            "A still-loading dashboard emitted a route-ready marker.");
        Require(
            BuildPageUiProjection.CreationDashboardRouteReady(
                overview,
                snapshot,
                projection with
                {
                    Progress = ready with
                    {
                        Resources = CreationDashboardAuthorityPhaseState.Failed
                    },
                    ResourcesFailureReason = "creation-resources-authority-load-failed"
                }) is null,
            "A failed dashboard authority phase emitted a route-ready marker.");
        Require(
            BuildPageUiProjection.CreationDashboardRouteReady(
                overview,
                snapshot with { SnapshotDigest = CanonicalDigest('5') },
                projection) is null,
            "A stale snapshot emitted the current dashboard route-ready marker.");
        Require(
            BuildPageUiProjection.CreationDashboardRouteReady(
                overview with { Profile = overview.Profile! with { Created = true } },
                snapshot,
                projection) is null,
            "A Career runner emitted a Creation dashboard route-ready marker.");
        return Task.CompletedTask;
    }

    private static async Task CompletedCreationProjectionSurvivesADeferredUiConsumerAsync()
    {
        using var queue = new LatestBackgroundProjectionQueue<string, string>();
        var notification = new TaskCompletionSource<BackgroundProjectionCompletion<string, string>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        queue.Completed += value => notification.TrySetResult(value);
        queue.TryRequest(
            "workspace-1/revision-1/source-a",
            (_, _) => "authoritative",
            out BackgroundProjectionRequest<string> request);

        BackgroundProjectionCompletion<string, string> published = await notification.Task
            .WaitAsync(TimeSpan.FromSeconds(5));
        Require(
            published.Request == request,
            "The deferred UI notification lost its bound generation.");

        // Model a page dispatcher that was not yet attached when the best-effort
        // notification fired.  The terminal outcome must remain in the queue
        // until a later UI refresh atomically consumes it.
        Require(
            queue.TryTake(request, out string recovered, out Exception? error),
            "A completed projection was lost before the UI consumer became ready.");
        Require(error is null, "A successful deferred projection recovered as a failure.");
        Require(recovered == "authoritative", "The deferred projection result changed.");
        Require(
            !queue.TryTake(request, out _, out _),
            "A terminal projection was admitted more than once.");
    }

    private static async Task RejectedCreationProjectionForcesCurrentBindingRefreshAsync()
    {
        using var queue = new LatestBackgroundProjectionQueue<CreationDashboardProjectionBinding, string>();
        var notification = new TaskCompletionSource<
            BackgroundProjectionCompletion<CreationDashboardProjectionBinding, string>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        queue.Completed += value => notification.TrySetResult(value);
        var binding = new CreationDashboardProjectionBinding(
            "workspace-1",
            ContentRevision: 1,
            SavedRevision: 0,
            ContentDigest: "content-a",
            SourceDigest: "source-a",
            RuntimeFingerprint: "runtime-a",
            BuildMethod: CharacterCreationBuildMethods.Priority,
            SnapshotDigest: "snapshot-a");
        queue.TryRequest(binding, (_, _) => "stale-authority", out _);

        BackgroundProjectionCompletion<CreationDashboardProjectionBinding, string> completed =
            await notification.Task.WaitAsync(TimeSpan.FromSeconds(5));
        bool refreshCurrentBinding = BuildPageUiProjection.ConsumeRejectedCreationPhaseForRefresh(
            queue,
            completed.Request);

        Require(
            refreshCurrentBinding,
            "A terminal projection rejected by a changed page binding did not request a current-binding refresh.");
        Require(
            !queue.TryAccept(completed.Request),
            "The rejected terminal projection remained current and could strand the fail-closed loading UI.");
    }

    private static async Task LateCreationDashboardProjectionCannotOverwriteNewerBindingAsync()
    {
        using var queue = new LatestBackgroundProjectionQueue<string, string>();
        using var oldEntered = new ManualResetEventSlim();
        using var releaseOld = new ManualResetEventSlim();
        var completions = new List<BackgroundProjectionCompletion<string, string>>();
        var latest = new TaskCompletionSource<BackgroundProjectionCompletion<string, string>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        queue.Completed += completion =>
        {
            lock (completions)
            {
                completions.Add(completion);
            }
            if (completion.Request.Key == "workspace-1/revision-2/source-b")
                latest.TrySetResult(completion);
        };

        queue.TryRequest(
            "workspace-1/revision-1/source-a",
            (_, _) =>
            {
                oldEntered.Set();
                // Deliberately ignore cancellation to model an uncooperative
                // filesystem projection already inside a synchronous read.
                releaseOld.Wait();
                return "stale";
            },
            out BackgroundProjectionRequest<string> oldRequest);
        Require(oldEntered.Wait(TimeSpan.FromSeconds(5)), "The old projection never entered its worker.");
        queue.TryRequest(
            "workspace-1/revision-2/source-b",
            (_, _) => "current",
            out BackgroundProjectionRequest<string> currentRequest);
        releaseOld.Set();

        BackgroundProjectionCompletion<string, string> completed = await latest.Task
            .WaitAsync(TimeSpan.FromSeconds(5));
        Require(completed.Request == currentRequest, "The newer generation did not win.");
        Require(completed.Result == "current", "The stale result replaced the current projection.");
        Require(!queue.TryAccept(oldRequest), "The superseded generation remained admissible.");
        Require(queue.TryAccept(currentRequest), "The current generation was rejected.");
        lock (completions)
        {
            Require(
                completions.All(item => item.Request != oldRequest),
                "A cancelled late projection was published to the UI boundary.");
        }
    }

    private static async Task CancelledOrFaultedCreationDashboardProjectionIsObservedAsync()
    {
        using var queue = new LatestBackgroundProjectionQueue<string, string>();
        var failure = new TaskCompletionSource<BackgroundProjectionFailure<string>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        queue.Failed += value => failure.TrySetResult(value);
        queue.TryRequest(
            "workspace-1/revision-3/source-c",
            (_, _) => throw new InvalidOperationException("deterministic projection failure"),
            out BackgroundProjectionRequest<string> failedRequest);

        BackgroundProjectionFailure<string> observed = await failure.Task
            .WaitAsync(TimeSpan.FromSeconds(5));
        Require(observed.Request == failedRequest, "The failure lost its bound generation.");
        Require(
            observed.Error is InvalidOperationException,
            "The background failure was not observed at the fail-closed boundary.");
        Require(
            queue.TryTake(failedRequest, out _, out Exception? observedError),
            "An observed failure could not enter retryable failed state.");
        Require(
            observedError is InvalidOperationException,
            "The stored failure outcome was not recoverable by a deferred UI consumer.");

        var retry = new TaskCompletionSource<BackgroundProjectionCompletion<string, string>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        queue.Completed += value =>
        {
            if (value.Request.Key == "workspace-1/revision-3/source-c")
                retry.TrySetResult(value);
        };
        queue.TryRequest(
            "workspace-1/revision-3/source-c",
            (_, _) => "retry-success",
            out BackgroundProjectionRequest<string> retryRequest);
        BackgroundProjectionCompletion<string, string> retried = await retry.Task
            .WaitAsync(TimeSpan.FromSeconds(5));
        queue.Cancel();
        Require(
            !queue.TryAccept(retried.Request),
            "OnDisappearing cancellation admitted a callback that was already queued to the dispatcher.");

        using var disposedQueue = new LatestBackgroundProjectionQueue<string, string>();
        var disposedCompletion = new TaskCompletionSource<BackgroundProjectionCompletion<string, string>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        disposedQueue.Completed += value => disposedCompletion.TrySetResult(value);
        disposedQueue.TryRequest("disposed", (_, _) => "done", out _);
        BackgroundProjectionCompletion<string, string> beforeDispose = await disposedCompletion.Task
            .WaitAsync(TimeSpan.FromSeconds(5));
        disposedQueue.Dispose();
        Require(
            !disposedQueue.TryAccept(beforeDispose.Request),
            "Dispose admitted a dispatcher callback after the page lifetime ended.");
    }

    private static Task CanonicalDigestPrefixIsTwelveLowerHexAsync()
    {
        const string hex = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        const string canonical = $"sha256:{hex}";
        Require(
            CreationPrerequisiteDigestText.CanonicalPrefix(canonical) == "0123456789ab",
            "The readable binding must expose twelve digest hex characters, not the sha256 prefix.");
        foreach (string? invalid in new string?[]
                 {
                     null,
                     string.Empty,
                     hex,
                     $"sha256:{hex.ToUpperInvariant()}",
                     $"sha256:{hex[..^1]}",
                     $"sha256:{new string('g', 64)}"
                 })
        {
            Require(
                CreationPrerequisiteDigestText.CanonicalPrefix(invalid) == "unavailable",
                $"The readable binding must fail closed for a non-canonical digest: {invalid}");
        }

        return Task.CompletedTask;
    }

    private static Task PriorityRankReasonsAreReadableAsync()
    {
        System.Globalization.CultureInfo previous = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            foreach ((string culture, string used, string total) in new[]
                     {
                         ("en", "already used", "required total"),
                         ("de", "bereits", "benötigte Summe"),
                         ("es", "ya está asignado", "total requerido")
                     })
            {
                System.Globalization.CultureInfo.CurrentUICulture =
                    System.Globalization.CultureInfo.GetCultureInfo(culture);
                Require(CreationPriorityCategoryPage.RankDisableReason(
                        CreationPrerequisitePhoneDraft.PriorityRankExhausted)!.Contains(used, StringComparison.Ordinal),
                    $"{culture}: duplicate rank must explain how to resolve the blocked choice.");
                Require(CreationPriorityCategoryPage.RankDisableReason(
                        CreationPrerequisitePhoneDraft.SumToTenTargetUnreachable)!.Contains(total, StringComparison.Ordinal),
                    $"{culture}: unreachable total must explain the blocked choice.");
                Require(CreationPriorityCategoryPage.RankDisableReason(null) is null,
                    "An enabled rank must not acquire a disabled hint.");
                Require(CreationPriorityCategoryPage.RankDisableReason("unknown-blocker") == "unknown-blocker",
                    "An unknown blocker must remain visible rather than silently disappearing.");
            }
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
        return Task.CompletedTask;
    }

    private static Task CanonicalPriorityAuthorityIsPhoneReadyAsync()
    {
        const string settingsId = "223a11ff-80e0-428b-89a9-6ef1c243b8b6";
        string coreRoot = ResolveCoreRoot();
        string workspaceRoot = Path.Combine(
            Path.GetTempPath(),
            $"chummer-android-prerequisite-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workspaceRoot);
        try
        {
            var overlays = new FileSystemContentOverlayCatalogService(
                coreRoot,
                coreRoot,
                null);
            var resolver = new FileSystemCharacterSourceDataResolver(overlays);
            var store = new FileWorkspaceStore(workspaceRoot);
            var workspaceId = new CharacterWorkspaceId("phone-canonical-priority");
            string characterXml = $"""
                                  <character>
                                    <name>Canonical Priority Runner</name>
                                    <alias>Authority Probe</alias>
                                    <metatype>Human</metatype>
                                    <buildmethod>Priority</buildmethod>
                                    <createdversion>5.225.0</createdversion>
                                    <appversion>5.225.0</appversion>
                                    <karma>25</karma>
                                    <nuyen>0</nuyen>
                                    <created>false</created>
                                    <settings>{settingsId}</settings>
                                  </character>
                                  """;
            Require(
                store.CreateWorkspaceDocument(
                    workspaceId,
                    new WorkspaceDocument(characterXml, RulesetDefaults.Sr5)).Success,
                "The canonical Priority probe workspace must be created.");
            var service = new CharacterCreationPrerequisiteService(
                store,
                new XmlCharacterFileQueries(new CharacterFileService()),
                resolver);
            CharacterCreationFoundationResult<CharacterCreationPrerequisiteState> loaded =
                service.Load(new CharacterCreationPrerequisiteLoadRequest(workspaceId));
            if (loaded.Outcome != CharacterCreationFoundationOutcomes.Success
                || loaded.Value is not CharacterCreationPrerequisiteState state)
            {
                throw new InvalidOperationException(
                    $"Core must publish a Priority prerequisite state: {loaded.Outcome} · "
                    + string.Join(",", loaded.Blockers));
            }
            Require(
                state.Blockers.Count == 0,
                "The canonical Priority prerequisite state must be blocker-free: "
                + string.Join(",", state.Blockers));
            string auxiliaryStateDigest = state.Binding.AuxiliaryStateDigest;
            Require(
                CreationPrerequisitePhoneAuthority.IsCanonicalAuxiliaryStateDigest(
                    auxiliaryStateDigest),
                "The phone gate must accept Core's exact bare lower-hex auxiliary digest.");
            foreach (string invalid in new[]
                     {
                         $"sha256:{auxiliaryStateDigest}",
                         auxiliaryStateDigest.ToUpperInvariant(),
                         auxiliaryStateDigest[..^1],
                         new string('g', 64)
                     })
            {
                Require(
                    !CreationPrerequisitePhoneAuthority.IsCanonicalAuxiliaryStateDigest(invalid),
                    $"The phone gate must reject a non-canonical auxiliary digest: {invalid}");
            }

            OpenWorkspaceState openWorkspace = new(
                workspaceId,
                "Canonical Priority Runner",
                "Authority Probe",
                DateTimeOffset.UtcNow,
                RulesetDefaults.Sr5,
                state.Binding.ContentRevision,
                state.Binding.SavedRevision);
            CharacterOverviewState overview = CharacterOverviewState.Empty with
            {
                WorkspaceId = workspaceId,
                OpenWorkspaces = [openWorkspace],
                Session = new WorkspaceSessionState(
                    workspaceId,
                    [openWorkspace],
                    [workspaceId]),
                Profile = new CharacterProfileSection(
                    "Canonical Priority Runner",
                    "Authority Probe",
                    string.Empty,
                    "Human",
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    "5.225.0",
                    "5.225.0",
                    CharacterCreationBuildMethods.Priority,
                    string.Empty,
                    Created: false,
                    Adept: false,
                    Magician: false,
                    Technomancer: false,
                    AI: false,
                    MainMugshotIndex: 0,
                    MugshotCount: 0),
                CreationWizard = new CharacterCreationWizardSnapshot(
                    CharacterCreationWizardSchemas.SnapshotV1,
                    workspaceId.Value,
                    state.Binding.ContentRevision,
                    state.Binding.RawCharacterXmlDigest,
                    state.Binding.AuthorityDigest,
                    RulesetDefaults.Sr5,
                    "test-runtime",
                    CharacterCreationBuildMethods.Priority,
                    CharacterCreated: false,
                    CharacterCreationWizardStepIds.Foundation,
                    [],
                    [],
                    new Dictionary<string, IReadOnlyList<CharacterCreationLegalOption>>(),
                    [],
                    [],
                    CanFinalize: false,
                    state.SnapshotDigest)
            };

            Require(
                CreationPrerequisitePhoneAuthority.IsReady(state, overview),
                "A canonical blocker-free Core Priority authority must be accepted by the phone gate.");
            var draft = new CreationPrerequisitePhoneDraft();
            draft.Bind(state, overview);
            Require(draft.TrySelect(state, overview, CharacterCreationPriorityCategoryIds.Heritage, "C"),
                "An unused rank must remain selectable.");
            CreationPrerequisitePhoneRankOption duplicate = draft.OptionsForCategory(
                state, overview, CharacterCreationPriorityCategoryIds.Talent).Single(option => option.Projection.Rank == "C");
            Require(!duplicate.IsEnabled && duplicate.DisableReason == CreationPrerequisitePhoneDraft.PriorityRankExhausted,
                "The duplicate rank must remain disabled with the precise admission reason.");
            Require(!draft.TrySelect(state, overview, CharacterCreationPriorityCategoryIds.Talent, "C"),
                "Readable copy must never admit a duplicate rank.");
            return Task.CompletedTask;
        }
        finally
        {
            Directory.Delete(workspaceRoot, recursive: true);
        }
    }

    private static Task TalentGrantSelectionsRemainExactAndExoticChoicesFailClosedAsync()
    {
        const string arcanaId = "74a68a9e-8c5b-4998-8dbb-08c1e768afc3";
        const string exoticId = "a1366ec2-772d-4f08-8c65-5f79464d975b";
        string skillsDigest = CanonicalDigest('6');
        CharacterCreationTalentActiveSkillChoiceProjection arcana = new(
            arcanaId,
            arcanaId,
            "Arcana",
            "Pseudo-Magical Active",
            null,
            CanonicalDigest('7'),
            skillsDigest,
            [$"skills.xml#skill:{arcanaId}"]);
        CharacterCreationTalentActiveSkillChoiceProjection exotic = new(
            exoticId,
            exoticId,
            "Exotic Melee Weapon",
            "Combat Active",
            null,
            CanonicalDigest('8'),
            skillsDigest,
            [$"skills.xml#skill:{exoticId}"])
        {
            IsExotic = true,
            IsEnabled = false,
            Blockers =
            [
                CharacterCreationPrerequisiteBlockers
                    .TalentExoticSkillSpecializationRequired
            ]
        };
        CharacterCreationTalentActiveSkillChoiceProjection[] options = [arcana, exotic];
        CharacterCreationTalentActiveSkillGrantProjection grant = new(
            Quantity: 1,
            BaseRating: 4,
            SkillType: CharacterCreationTalentSkillGrantTypes.Active,
            Options: options,
            GrantDigest: CharacterCreationTalentGrantAuthorityDigest.ComputeActiveGrant(
                1,
                4,
                CharacterCreationTalentSkillGrantTypes.Active,
                CharacterCreationTalentGrantImprovementKinds.SkillBase,
                CharacterCreationTalentSkillGrantTypes.Active,
                CharacterCreationTalentGrantSelectorTypeSources.SkillType,
                string.Empty,
                skillsDigest,
                options.Select(option => option.SelectionId)),
            IsSupported: true,
            Blockers: [],
            SourceAnchorIds: ["priorities.xml#talent:adept", "skills.xml"])
        {
            ImprovementKind = CharacterCreationTalentGrantImprovementKinds.SkillBase,
            RawSelectorType = CharacterCreationTalentSkillGrantTypes.Active,
            SelectorTypeSource = CharacterCreationTalentGrantSelectorTypeSources.SkillType
        };
        CharacterCreationPriorityTalentOptionProjection talent = new(
            "adept",
            "Adept",
            "Adept",
            0,
            6,
            null,
            null,
            [],
            CanonicalDigest('9'),
            IsEnabled: true,
            Blockers: [],
            SourceAnchorIds: ["priorities.xml#talent:adept"])
        {
            ActiveSkillGrant = grant
        };

        Require(
            CreationPrerequisitePhoneAuthority.IsTalentGrantAuthoritySupported(talent),
            "A digest-bound supported active-skill prompt must be accepted.");
        Require(
            !CreationPrerequisitePhoneAuthority.TalentGrantSelectionsComplete(talent, [], []),
            "A required grant cannot complete without its exact quantity.");
        Require(
            !CreationPrerequisitePhoneAuthority.TalentGrantSelectionsComplete(
                talent,
                [exoticId],
                []),
            "An exotic skill must remain blocked until Core publishes typed specialization authority.");
        Require(
            CreationPrerequisitePhoneAuthority.TalentGrantSelectionsComplete(
                talent,
                [arcanaId],
                []),
            "The exact enabled Core option must complete its one-slot prompt.");

        var entry = new CharacterCreationTalentActiveSkillGrantPlanEntry(
            arcana.SelectionId,
            "active-skill",
            arcana.SourceId,
            arcana.CanonicalName,
            arcana.Category,
            arcana.SkillGroup,
            grant.BaseRating,
            grant.ImprovementKind,
            arcana.SourceNodeDigest,
            arcana.SkillsSourceDigest,
            arcana.SourceAnchorIds);
        string[] anchors = entry.SourceAnchorIds.Concat(grant.SourceAnchorIds)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(anchor => anchor, StringComparer.Ordinal)
            .ToArray();
        var plan = new CharacterCreationTalentGrantPlanContribution(
            CharacterCreationPrerequisiteSchemas.TalentGrantPlanV1,
            [entry],
            [],
            anchors,
            CanonicalDigest('a'));
        Require(
            CreationPrerequisitePhoneAuthority.TalentGrantPlanMatchesSelections(
                plan,
                talent,
                [arcanaId],
                []),
            "Preview verification must match the exact ordered Core plan.");
        Require(
            !CreationPrerequisitePhoneAuthority.TalentGrantPlanMatchesSelections(
                plan with { ActiveSkills = [entry with { BaseRating = 5 }] },
                talent,
                [arcanaId],
                []),
            "A preview with a forged grant rating must fail closed.");
        Require(
            !CreationPrerequisitePhoneAuthority.IsTalentGrantAuthoritySupported(
                talent with { ActiveSkillGrant = grant with { BaseRating = 0 } }),
            "A zero-rating prompt must not unlock a Talent choice.");
        return Task.CompletedTask;
    }

    private static string ResolveCoreRoot()
    {
        string? configured = Environment.GetEnvironmentVariable("CHUMMER_CORE_ENGINE_ROOT");
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured))
            return Path.GetFullPath(configured);

        string siblingCheckout = Path.GetFullPath(Path.Combine(
            Directory.GetCurrentDirectory(),
            "..",
            "chummer-core-engine"));
        if (Directory.Exists(siblingCheckout))
            return siblingCheckout;

        throw new DirectoryNotFoundException(
            "Set CHUMMER_CORE_ENGINE_ROOT or provide the governed sibling chummer-core-engine checkout.");
    }

    private static Task AttributesPreviewAdoptionRequiresCanonicalSuccessAsync()
    {
        AttributesFixture fixture = NewAttributesFixture();
        CharacterCreationFoundationResult<CharacterCreationAttributesPreview> success = new(
            CharacterCreationFoundationOutcomes.Success,
            fixture.Preview,
            []);
        Require(
            CreationAttributesPhoneAuthority.CanAdoptPreview(
                fixture.State,
                fixture.Overview,
                success,
                fixture.Allocations),
            "A complete canonical Core success preview must be adoptable.");

        Require(
            !CreationAttributesPhoneAuthority.CanAdoptPreview(
                fixture.State,
                fixture.Overview,
                success with { Outcome = CharacterCreationFoundationOutcomes.Blocked },
                fixture.Allocations),
            "A value attached to a non-success outcome must never be adopted.");
        Require(
            !CreationAttributesPhoneAuthority.CanAdoptPreview(
                fixture.State,
                fixture.Overview,
                new CharacterCreationFoundationResult<CharacterCreationAttributesPreview>(
                    CharacterCreationFoundationOutcomes.Success,
                    fixture.Preview with { CanConfirm = false },
                    []),
                fixture.Allocations),
            "A preview which Core cannot confirm must never be adopted.");
        Require(
            !CreationAttributesPhoneAuthority.CanAdoptPreview(
                fixture.State,
                fixture.Overview,
                new CharacterCreationFoundationResult<CharacterCreationAttributesPreview>(
                    CharacterCreationFoundationOutcomes.Success,
                    fixture.Preview with { RequiresExplicitConfirmation = false },
                    []),
                fixture.Allocations),
            "The phone flow must reject a preview which does not require explicit confirmation.");
        Require(
            !CreationAttributesPhoneAuthority.CanAdoptPreview(
                fixture.State,
                fixture.Overview,
                new CharacterCreationFoundationResult<CharacterCreationAttributesPreview>(
                    CharacterCreationFoundationOutcomes.Success,
                    fixture.Preview with { PreviewDigest = new string('a', 64) },
                    []),
                fixture.Allocations),
            "The phone flow must reject a non-canonical preview digest.");
        return Task.CompletedTask;
    }

    private static Task AttributesBodPreviewCannotConfirmAgiDraftAsync()
    {
        AttributesFixture fixture = NewAttributesFixture();
        CharacterCreationAttributeAllocation[] agiDraft =
        [
            new("BOD", 0, 0),
            new("AGI", 1, 0)
        ];
        Require(
            !CreationAttributesPhoneAuthority.CanConfirmPreview(
                fixture.State,
                fixture.Overview,
                fixture.Preview,
                agiDraft),
            "A BOD projection must not authorize an AGI allocation draft.");

        CharacterCreationAttributeProjection[] agiProjection =
        [
            NewAttribute("BOD", current: 1, priorityPoints: 0),
            NewAttribute("AGI", current: 2, priorityPoints: 1)
        ];
        Require(
            !CreationAttributesPhoneAuthority.CanonicallyEquals(
                fixture.Preview,
                fixture.Preview with { Attributes = agiProjection }),
            "Canonical preview equality must bind every projected attribute value.");
        Require(
            !CreationAttributesPhoneAuthority.CanonicallyEquals(
                fixture.Preview,
                fixture.Preview with
                {
                    NormalPointBudget = fixture.Preview.NormalPointBudget with
                    {
                        Used = 2,
                        Remaining = 8
                    }
                }),
            "Canonical preview equality must bind all exact budget values.");
        return Task.CompletedTask;
    }

    private static void AssertCreationStageDetailBalances(
        Func<decimal, bool, string> detail,
        string keyPrefix,
        (string Locale, string Choose, string Resume)[] actions)
    {
        var originalUi = System.Globalization.CultureInfo.CurrentUICulture;
        var originalFormats = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
            foreach (var (locale, choose, resume) in actions)
            {
                System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(locale);
                foreach (bool saved in new[] { false, true })
                foreach (decimal remaining in new[] { 0m, 5m, -1m, 0.001m, -0.001m })
                {
                    string expected = remaining == 0
                        ? saved ? resume : choose
                        : PhoneStrings.Format(keyPrefix + (saved ? "Resume" : "Choose"), "MISSING", remaining);
                    Require(detail(remaining, saved) == expected && expected != "MISSING",
                        $"{keyPrefix}: {locale}, saved={saved}, remaining={remaining} must hide only exact zero and retain nonzero balances.");
                }
            }
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = originalUi;
            System.Globalization.CultureInfo.CurrentCulture = originalFormats;
        }
    }

    private static Task AttributesReceiptMustMatchCommittedWorkspaceBeforeActivationAsync()
    {
        AttributesFixture fixture = NewAttributesFixture();
        string committedAuxiliaryDigest = new('b', 64);
        CharacterCreationAttributesBinding committedBinding = fixture.State.Binding with
        {
            ContentRevision = 6,
            SavedRevision = 6,
            AuxiliaryStateDigest = committedAuxiliaryDigest
        };
        CharacterCreationAttributesDraft draft = new(
            CharacterCreationAttributesSchemas.DraftV1,
            fixture.State.Binding.WorkspaceId,
            DraftRevision: 1,
            BaseContentRevision: 5,
            fixture.State.Binding.RawCharacterXmlDigest,
            fixture.State.Binding.PrerequisiteDraftRevision,
            fixture.State.Binding.PrerequisiteDraftDigest,
            fixture.State.Binding.PrerequisiteAuthorityDigest,
            "11111111-1111-1111-1111-111111111111",
            CanonicalDigest('e'),
            HalvesNormalAttributePoints: false,
            NormalPointTotal: 10,
            NormalPointUsed: 1,
            SpecialPointTotal: 0,
            SpecialPointUsed: 0,
            CreationKarmaTotal: 25,
            CreationKarmaUsed: 0,
            fixture.Allocations,
            fixture.Preview.Attributes,
            ["metatypes.xml#human"],
            CharacterEffectsApplied: false,
            CanonicalDigest('f'));
        CharacterCreationAttributesState committedState = fixture.State with
        {
            Binding = committedBinding,
            PendingDraft = draft,
            Attributes = fixture.Preview.Attributes,
            NormalPointBudget = fixture.Preview.NormalPointBudget,
            SpecialPointBudget = fixture.Preview.SpecialPointBudget,
            CreationKarmaBudget = fixture.Preview.CreationKarmaBudget,
            SnapshotDigest = CanonicalDigest('9')
        };
        AssertCreationStageDetailBalances((remaining, saved) => BuildPage.AttributeStageDetail(fixture.State with
        {
            PendingDraft = saved ? draft : null,
            NormalPointBudget = fixture.State.NormalPointBudget with { Remaining = remaining }
        }), "CreationAttributes",
        [
            ("en-GB", "Allocate attributes", "Review saved attributes"),
            ("de-AT", "Attribute verteilen", "Gespeicherte Attribute prüfen"),
            ("es-MX", "Asigna atributos", "Revisa los atributos guardados"),
            ("fr-FR", "Allocate attributes", "Review saved attributes")
        ]);
        CharacterCreationAttributesReceipt receipt = new(
            fixture.State.Binding.WorkspaceId,
            PreviousContentRevision: 5,
            ContentRevision: 6,
            SavedRevision: 6,
            DraftRevision: 1,
            draft.DraftDigest,
            NormalPointsRemaining: 9,
            SpecialPointsRemaining: 0,
            CreationKarmaRemaining: 25,
            CharacterDocumentChanged: false);

        Require(
            CreationAttributesPhoneAuthority.ReceiptMatchesBeforeActivation(
                receipt,
                fixture.Preview,
                fixture.Allocations,
                committedState,
                fixture.Overview),
            "An exact receipt and direct Core reload must validate before presenter activation.");
        Require(
            !CreationAttributesPhoneAuthority.ReceiptMatchesBeforeActivation(
                receipt with { ContentRevision = 7 },
                fixture.Preview,
                fixture.Allocations,
                committedState,
                fixture.Overview),
            "A receipt which skips the committed revision must fail closed.");
        Require(
            !CreationAttributesPhoneAuthority.ReceiptMatchesBeforeActivation(
                receipt,
                fixture.Preview,
                fixture.Allocations,
                committedState with
                {
                    Binding = committedBinding with
                    {
                        AuxiliaryStateDigest = fixture.State.Binding.AuxiliaryStateDigest
                    }
                },
                fixture.Overview),
            "An unchanged auxiliary workspace digest must fail before activation.");

        CharacterCreationAttributeAllocation[] agiDraft =
        [
            new("BOD", 0, 0),
            new("AGI", 1, 0)
        ];
        CharacterCreationAttributeProjection[] agiProjection =
        [
            NewAttribute("BOD", current: 1, priorityPoints: 0),
            NewAttribute("AGI", current: 2, priorityPoints: 1)
        ];
        CharacterCreationAttributesDraft substitutedDraft = draft with
        {
            Allocations = agiDraft,
            Attributes = agiProjection
        };
        Require(
            !CreationAttributesPhoneAuthority.ReceiptMatchesBeforeActivation(
                receipt,
                fixture.Preview,
                fixture.Allocations,
                committedState with
                {
                    PendingDraft = substitutedDraft,
                    Attributes = agiProjection
                },
                fixture.Overview),
            "A BOD preview receipt must not activate a workspace containing an AGI draft.");
        return Task.CompletedTask;
    }

    private static Task TalentGrantedSkillsFlowFromCoreToNativeDraftAsync()
    {
        foreach (string talentValue in new[] { "Magician", "Aspected Magician" })
        {
            string directory = Path.Combine(Path.GetTempPath(), $"chummer-native-talent-{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            try
            {
                string core = ResolveCoreRoot();
                var resolver = new FileSystemCharacterSourceDataResolver(new FileSystemContentOverlayCatalogService(core, core, null));
                var queries = new XmlCharacterFileQueries(new CharacterFileService());
                var store = new FileWorkspaceStore(directory);
                var codec = new Chummer.Rulesets.Sr5.Sr5WorkspaceCodec(queries,
                    new XmlCharacterSectionQueries(new CharacterSectionService(resolver)),
                    new XmlCharacterMetadataCommands(new CharacterFileService()));
                var bootstrap = new CharacterCreationBootstrapService(store,
                    new Chummer.Rulesets.Hosting.RulesetWorkspaceCodecResolver([codec]), queries, resolver);
                var created = bootstrap.Create(new(CharacterCreationBootstrapSchemas.RequestV1,
                    CharacterCreationBootstrapStages.AwaitingFoundationSelection, RulesetDefaults.Sr5,
                    "Native talent runner", "Talent", CharacterCreationBuildMethods.Priority,
                    CharacterCreationBootstrapProfiles.PrioritySettingsProfileId));
                Require(created.Value is not null, string.Join(",", created.Blockers));
                var id = created.Value!.WorkspaceId;
                var prerequisites = new CharacterCreationPrerequisiteService(store, queries, resolver);
                var state = prerequisites.Load(new(id)).Value!;
                var ranks = new Dictionary<string, string>(StringComparer.Ordinal)
                { ["heritage"] = "E", ["talent"] = "B", ["attributes"] = "A", ["skills"] = "C", ["resources"] = "D" };
                var heritage = state.Authority.Options.Single(item => item.CategoryId == "heritage" && item.Rank == "E")
                    .HeritageOptions.First(item => item.MetatypeName == "Human" && item.MetavariantSourceId is null && item.IsEnabled);
                var talent = state.Authority.Options.Single(item => item.CategoryId == "talent" && item.Rank == "B")
                    .TalentOptions.First(item => item.Value == talentValue && item.IsEnabled);
                string[] skillChoices = talent.ActiveSkillGrant?.Options.Where(item => item.IsEnabled)
                    .Take(talent.ActiveSkillGrant.Quantity).Select(item => item.SelectionId).ToArray() ?? [];
                string[] groupChoices = talent.SkillGroupGrant?.Options.Take(talent.SkillGroupGrant.Quantity)
                    .Select(item => item.SelectionId).ToArray() ?? [];
                var prerequisitePreview = prerequisites.Preview(new(state.Binding, ranks)
                {
                    HeritageSelectionId = heritage.SelectionId, TalentSelectionId = talent.SelectionId,
                    TalentActiveSkillSelectionIds = skillChoices, TalentSkillGroupSelectionIds = groupChoices
                }).Value!;
                var confirmed = prerequisites.Confirm(new(prerequisitePreview.Binding, ranks, prerequisitePreview.PreviewDigest, true)
                {
                    HeritageSelectionId = heritage.SelectionId, TalentSelectionId = talent.SelectionId,
                    TalentActiveSkillSelectionIds = skillChoices, TalentSkillGroupSelectionIds = groupChoices
                });
                Require(confirmed.Outcome == CharacterCreationFoundationOutcomes.Success, string.Join(",", confirmed.Blockers));
                var attributes = new CharacterCreationAttributesService(store, resolver);
                var attributePreview = attributes.Preview(new(attributes.Load(new(id)).Value!.Binding, [])).Value!;
                Require(attributes.Confirm(new(attributePreview.Binding, [], attributePreview.PreviewDigest, true)).Outcome
                    == CharacterCreationFoundationOutcomes.Success, "Actual attribute draft must confirm.");
                var service = new CharacterCreationSkillsService(store, resolver);
                var skills = service.Load(new(id)).Value!;
                var overview = NewCreationOverview(id, skills.Binding.ContentRevision, skills.Binding.SavedRevision);
                var draft = new CreationSkillsPhoneDraft();
                draft.Bind(skills, overview);
                Require(draft.Matches(skills, overview), "Native Skills authority must accept actual Core source projections.");
                Require(draft.Skills.Count == skills.Skills.Count && draft.Groups.Count == skills.SkillGroups.Count,
                    "Initial phone choices must display Core's free talent rows before a Skills draft exists.");
                var native = skills.Authority.KnowledgeSkills.First(item => item.CanBeNativeLanguage);
                var withNative = draft.WithSkill(native, 0, native: true);
                var initial = service.Preview(new(skills.Binding, withNative, draft.Groups));
                Require(draft.TryAdopt(skills, overview, initial, withNative, draft.Groups),
                    "Core's initial free rating and native language preview must be adoptable.");
                IReadOnlyList<CharacterCreationSkillAllocation> requestSkills = draft.Skills;
                IReadOnlyList<CharacterCreationSkillGroupAllocation> requestGroups = draft.Groups;
                if (skills.Skills.Count > 0)
                {
                    var source = skills.Authority.ActiveSkills.Single(item => item.SourceSkillId == skills.Skills[0].SourceSkillId);
                    Require(draft.WithSkill(source, -1).Single(item => item.SourceSkillId == source.SourceSkillId).Rating
                        == skills.Skills[0].GrantedRating, "A minus tap cannot remove a Core-granted rating.");
                    requestSkills = draft.WithSkill(source, 1);
                }
                else
                {
                    var source = skills.Authority.SkillGroups.Single(item => item.GroupId == skills.SkillGroups[0].GroupId);
                    Require(draft.WithGroup(source, -1).Single(item => item.GroupId == source.GroupId).Rating
                        == skills.SkillGroups[0].GrantedRating, "A minus tap cannot remove a Core-granted group rating.");
                    requestGroups = draft.WithGroup(source, 1);
                }
                Require(requestSkills.Any(item => item.SourceSkillId == native.SourceSkillId && item.IsNativeLanguage),
                    "Editing another row must preserve the selected native language.");
                var preview = service.Preview(new(skills.Binding, requestSkills, requestGroups));
                Require(draft.TryAdopt(skills, overview, preview, requestSkills, requestGroups),
                    "A real Core preview must accept a native +1 from the granted starting rating.");
                Require(preview.Value!.ActiveSkillPointBudget.Used + preview.Value.SkillGroupPointBudget.Used == 1,
                    "Only the additional rating costs a Priority point.");
                var command = new CharacterCreationSkillsConfirmRequest(skills.Binding, requestSkills, requestGroups,
                    preview.Value.PreviewDigest, "native-talent-grant-save", true);
                var saved = service.Confirm(command);
                Require(saved.Value is not null, string.Join(",", saved.Blockers));
                var coldStore = new FileWorkspaceStore(directory);
                var coldService = new CharacterCreationSkillsService(coldStore, resolver);
                var cold = coldService.Load(new(id)).Value!;
                var reopened = new CreationSkillsPhoneDraft();
                reopened.Bind(cold, NewCreationOverview(id, cold.Binding.ContentRevision, cold.Binding.SavedRevision));
                Require(reopened.Skills.SequenceEqual(draft.Skills) && reopened.Groups.SequenceEqual(draft.Groups),
                    "A cold store and fresh phone draft must restore exact granted and purchased choices.");
                Require(coldService.Confirm(command).Value!.ReceiptDigest == saved.Value!.ReceiptDigest,
                    "Original command recovery returns the original receipt, not another save.");
                Require(coldStore.Get(id).Value!.ContentRevision == cold.Binding.ContentRevision,
                    "Receipt recovery must not advance the workspace.");
            }
            finally { Directory.Delete(directory, recursive: true); }
        }
        return Task.CompletedTask;
    }

    private static Task SkillsPreviewAdoptionPreservesOnlyCoreProjectionAsync()
    {
        SkillsFixture fixture = NewSkillsFixture();
        Require(
            CharacterCreationSkillsDraftIntegrity.IsValidAuthority(fixture.State.Authority),
            "The Skills fixture must carry an exactly valid Core authority packet.");
        Require(
            CharacterCreationSkillsDraftIntegrity.IsValidStateProjection(fixture.State),
            "The Skills fixture must carry an exactly valid Core state projection.");
        Require(
            CharacterCreationSkillsDigest.EqualsFixedTime(
                fixture.State.SnapshotDigest,
                CharacterCreationSkillsDigest.Compute(
                    fixture.State with { SnapshotDigest = string.Empty })),
            "The Skills fixture snapshot digest must bind its exact state projection.");
        Require(
            CreationSkillsPhoneAuthority.IsReady(fixture.State, fixture.Overview),
            "The phone gate must accept an exactly digest-valid Core Skills packet.");
        Require(
            !CreationSkillsPhoneAuthority.IsReady(
                fixture.State with { SnapshotDigest = CanonicalDigest('9') },
                fixture.Overview),
            "The phone gate must recompute and reject a forged Skills snapshot digest.");
        CharacterCreationSkillCatalogEntry tamperedCatalog = fixture.ActiveSource with
        {
            Name = "Forged Pistols"
        };
        CharacterCreationSkillsAuthority tamperedAuthority = fixture.State.Authority with
        {
            ActiveSkills = [tamperedCatalog],
            AuthorityDigest = string.Empty
        };
        tamperedAuthority = tamperedAuthority with
        {
            AuthorityDigest = CharacterCreationSkillsDigest.Compute(
                tamperedAuthority with { AuthorityDigest = string.Empty })
        };
        CharacterCreationSkillsState tamperedState = fixture.State with
        {
            Authority = tamperedAuthority,
            Binding = fixture.State.Binding with
            {
                SkillsAuthorityDigest = tamperedAuthority.AuthorityDigest
            },
            SnapshotDigest = string.Empty
        };
        tamperedState = tamperedState with
        {
            SnapshotDigest = CharacterCreationSkillsDigest.Compute(
                tamperedState with { SnapshotDigest = string.Empty })
        };
        Require(
            !CreationSkillsPhoneAuthority.IsReady(tamperedState, fixture.Overview),
            "A re-sealed packet with a forged catalog projection must fail Core integrity validation.");
        var phoneDraft = new CreationSkillsPhoneDraft();
        phoneDraft.Bind(fixture.State, fixture.Overview);
        var success = new CharacterCreationFoundationResult<CharacterCreationSkillsPreview>(
            CharacterCreationFoundationOutcomes.Success,
            fixture.Preview,
            []);
        Require(
            phoneDraft.TryAdopt(
                fixture.State,
                fixture.Overview,
                success,
                fixture.Allocations,
                []),
            "A canonical Core Skills projection must be adopted.");

        Require(CharacterCreationSkillsDigest.EqualsFixedTime(fixture.Preview.PreviewDigest,
                CharacterCreationSkillsDigest.Compute(fixture.Preview with { PreviewDigest = string.Empty })),
            "The adopted Skills preview must carry Core's exact projection digest.");
        Require(fixture.Preview.ActiveSkillPointBudget is { Total: 28, Used: 3, Remaining: 25 }
                && fixture.Preview.SkillGroupPointBudget is { Total: 2, Used: 0, Remaining: 2 }
                && fixture.Preview.KnowledgeSkillPointBudget is { Total: 10, Used: 0, Remaining: 10 }
                && fixture.Preview.KnowledgePointOverflowToActive == 0,
            "Core must charge two Pistols ranks and a specialization while the native language is free.");

        CharacterCreationAttributesDraft attributes = fixture.State.AttributesDraft!;
        (string Name, CharacterCreationSkillsState State)[] invalidStates =
        [
            ("missing Attributes draft", fixture.State with { AttributesDraft = null }),
            ("missing INT row", fixture.State with
            {
                AttributesDraft = attributes with
                { Attributes = attributes.Attributes.Where(row => row.AttributeId != "INT").ToArray() }
            }),
            ("missing LOG row", fixture.State with
            {
                AttributesDraft = attributes with
                { Attributes = attributes.Attributes.Where(row => row.AttributeId != "LOG").ToArray() }
            }),
            ("mismatched INT scalar", fixture.State with { IntuitionUnaugmented = 4 }),
            ("mismatched LOG scalar", fixture.State with { LogicUnaugmented = 3 }),
            ("wrong knowledge total", fixture.State with
            { KnowledgeSkillPointBudget = NewBudget("knowledge-skills", 12, 0) }),
            ("uncommitted knowledge spend", fixture.State with
            { KnowledgeSkillPointBudget = NewBudget("knowledge-skills", 10, 1) }),
            ("wrong active total", fixture.State with
            { ActiveSkillPointBudget = NewBudget("active-skills", 29, 0) }),
            ("wrong group total", fixture.State with
            { SkillGroupPointBudget = NewBudget("skill-groups", 3, 0) })
        ];
        foreach (var (name, invalid) in invalidStates)
        {
            CharacterCreationSkillsState resealed = invalid;
            if (invalid.AttributesDraft is { } changedAttributes)
            {
                changedAttributes = changedAttributes with
                {
                    DraftDigest = CharacterCreationSkillsDigest.Compute(
                        changedAttributes with { DraftDigest = string.Empty })
                };
                resealed = resealed with
                {
                    AttributesDraft = changedAttributes,
                    Binding = resealed.Binding with { AttributesDraftDigest = changedAttributes.DraftDigest }
                };
            }
            resealed = resealed with
            {
                SnapshotDigest = CharacterCreationSkillsDigest.Compute(resealed with { SnapshotDigest = string.Empty })
            };
            Require(!CharacterCreationSkillsDraftIntegrity.IsValidStateProjection(resealed),
                $"Core must reject a re-sealed Skills state with {name}.");
            Require(!CreationSkillsPhoneAuthority.IsReady(resealed, fixture.Overview)
                    && CharacterCreationSkillsService.CreateDraftSession(resealed) is null,
                $"Neither the phone gate nor Core draft session may admit {name}.");
            Require(!phoneDraft.TryAdopt(resealed, fixture.Overview, success, fixture.Allocations, []),
                $"A preview must not make a Skills state with {name} adoptable.");
        }
        Require(phoneDraft.Skills.SequenceEqual(fixture.Allocations) && phoneDraft.Preview == fixture.Preview,
            "Rejected Skills state projections must preserve the previously adopted draft and preview.");

        var session = CharacterCreationSkillsService.CreateDraftSession(fixture.State)!;
        CharacterCreationSkillAllocation[] withoutNative = fixture.Allocations
            .Where(item => !item.IsNativeLanguage).ToArray();
        var incomplete = session.Preview(withoutNative, []);
        Require(incomplete.Outcome == CharacterCreationFoundationOutcomes.Blocked
                && incomplete.Blockers.SequenceEqual(new[] { CharacterCreationSkillsBlockers.NativeLanguageRequired })
                && incomplete.Value is { CanConfirm: false },
            "Core must retain the native-language requirement after the fixture projection is repaired.");
        Require(CreationSkillsPhoneAuthority.CanStagePreview(fixture.State, fixture.Overview, incomplete, withoutNative, [])
                && !CreationSkillsPhoneAuthority.CanConfirmPreview(fixture.State, fixture.Overview, incomplete.Value!, withoutNative, [])
                && !CreationSkillsPhoneAuthority.CanAdoptPreview(fixture.State, fixture.Overview, incomplete, withoutNative, []),
            "A valid incomplete preview may be staged but must not be treated as confirmable.");
        var stagedDraft = new CreationSkillsPhoneDraft();
        stagedDraft.Bind(fixture.State, fixture.Overview);
        Require(stagedDraft.TryAdopt(fixture.State, fixture.Overview, incomplete, withoutNative, [])
                && stagedDraft.Skills.SequenceEqual(withoutNative) && stagedDraft.Preview == incomplete.Value,
            "Local draft adoption must retain Core's incomplete native-language projection for further editing.");
        Require(!CreationSkillsPhoneAuthority.CanStagePreview(fixture.State, fixture.Overview,
                incomplete with { Value = incomplete.Value! with { PreviewDigest = CanonicalDigest('9') } },
                withoutNative, []),
            "A forged incomplete-preview digest must not bypass the staging gate.");

        CharacterCreationSkillAllocation increased = phoneDraft
            .WithSkill(fixture.ActiveSource, 1)
            .Single(item => item.SourceSkillId == fixture.ActiveSource.SourceSkillId);
        Require(increased.Rating == 3, "The next request must start from Core's projected rating.");
        Require(
            increased.SpecializationOptionId == fixture.Specialization.OptionId,
            "Rating changes must preserve the Core-projected specialization.");
        Require(
            phoneDraft.WithSkill(fixture.ActiveSource, 1).Single(item => item.IsNativeLanguage)
                == fixture.Allocations.Single(item => item.IsNativeLanguage),
            "Increasing an ordinary active skill must preserve the null-rated native language.");
        IReadOnlyList<CharacterCreationSkillAllocation> removed = phoneDraft.WithSkill(fixture.ActiveSource, -2);
        Require(
            removed.Count == 1 && removed[0] == fixture.Allocations.Single(item => item.IsNativeLanguage),
            "Removing an ordinary active skill must remove only that skill, not the native language.");
        Require(phoneDraft.Skills.SequenceEqual(fixture.Allocations),
            "Preparing either rating request must not mutate the adopted draft before Core preview.");
        Require(
            phoneDraft.WithSpecialization(fixture.LanguageSource, "invented").SequenceEqual(phoneDraft.Skills),
            "A specialization must never manufacture a missing or native allocation.");

        CharacterCreationFoundationResult<CharacterCreationSkillsPreview> stale = success with
        {
            Value = fixture.Preview with
            {
                Binding = fixture.Preview.Binding with { ContentRevision = 99 }
            }
        };
        Require(
            !phoneDraft.TryAdopt(
                fixture.State,
                fixture.Overview,
                stale,
                fixture.Allocations,
                []),
            "A stale Core Skills projection must fail closed.");
        Require(phoneDraft.Skills.SequenceEqual(fixture.Allocations) && phoneDraft.Preview == fixture.Preview,
            "A rejected stale preview must leave the adopted Skills draft intact.");
        return Task.CompletedTask;
    }

    private static Task SkillsCommittedRefreshFailureRemainsCommittedAsync()
    {
        SkillsFixture fixture = NewSkillsFixture();
        CharacterCreationSkillsBinding binding = fixture.State.Binding;
        CharacterCreationSkillsPreview preview = fixture.Preview;
        string idempotencyKey = CreationSkillsPhoneAuthority.ComputeIdempotencyKey(preview, fixture.Allocations, []);
        string keyDigest = CharacterCreationSkillsDigest.ComputeUtf8(idempotencyKey);
        string commandDigest = CharacterCreationSkillsDigest.ComputeUtf8("skills-committed-refresh-fixture-command");
        CharacterCreationSkillsDraft draft = new(
            CharacterCreationSkillsSchemas.DraftV1,
            binding.WorkspaceId,
            DraftRevision: 1,
            binding.ContentRevision,
            binding.RawCharacterXmlDigest,
            binding.PrerequisiteDraftRevision,
            binding.PrerequisiteDraftDigest,
            binding.PrerequisiteAuthorityDigest,
            binding.AttributesDraftRevision,
            binding.AttributesDraftDigest,
            binding.SkillsAuthorityDigest,
            binding.RuntimeDigest,
            binding.ContributionInputsDigest,
            (int)preview.ActiveSkillPointBudget.Total,
            (int)preview.ActiveSkillPointBudget.Used,
            (int)preview.SkillGroupPointBudget.Total,
            (int)preview.SkillGroupPointBudget.Used,
            (int)preview.KnowledgeSkillPointBudget.Total,
            (int)preview.KnowledgeSkillPointBudget.Used,
            preview.KnowledgePointOverflowToActive,
            fixture.Allocations,
            [],
            preview.Skills,
            preview.SkillGroups,
            preview.KnowledgePointContributions,
            fixture.State.PrerequisiteDraft!.SourceAnchorIds.Concat(fixture.State.Authority.SourceAnchorIds)
                .Distinct(StringComparer.Ordinal).OrderBy(item => item, StringComparer.Ordinal).ToArray(),
            CharacterEffectsApplied: false,
            keyDigest,
            preview.PreviewDigest,
            commandDigest,
            string.Empty);
        draft = draft with { DraftDigest = CharacterCreationSkillsDraftIntegrity.ComputeDigest(draft) };
        long committedRevision = binding.ContentRevision + 1;
        CharacterCreationSkillsState committedState = fixture.State with
        {
            Binding = binding with { ContentRevision = committedRevision, SavedRevision = committedRevision },
            PendingDraft = draft,
            Skills = preview.Skills,
            SkillGroups = preview.SkillGroups,
            ActiveSkillPointBudget = preview.ActiveSkillPointBudget,
            SkillGroupPointBudget = preview.SkillGroupPointBudget,
            KnowledgeSkillPointBudget = preview.KnowledgeSkillPointBudget,
            SnapshotDigest = string.Empty
        };
        committedState = committedState with
        {
            SnapshotDigest = CharacterCreationSkillsDigest.Compute(committedState with { SnapshotDigest = string.Empty })
        };
        AssertCreationStageDetailBalances((remaining, saved) => BuildPage.SkillsStageDetail(fixture.State with
        {
            PendingDraft = saved ? draft : null,
            ActiveSkillPointBudget = fixture.State.ActiveSkillPointBudget with { Remaining = remaining }
        }), "CreationSkills",
        [
            ("en-GB", "Choose skills", "Review saved skills"),
            ("de-AT", "Fertigkeiten wählen", "Gespeicherte Fertigkeiten prüfen"),
            ("es-MX", "Elige habilidades", "Revisa las habilidades guardadas"),
            ("fr-FR", "Choose skills", "Review saved skills")
        ]);
        CharacterCreationSkillsReceipt receipt = new(
            CharacterCreationSkillsSchemas.ReceiptV1,
            binding.WorkspaceId,
            binding.ContentRevision,
            committedRevision,
            committedRevision,
            draft.DraftRevision,
            draft.DraftDigest,
            preview.PreviewDigest,
            keyDigest,
            commandDigest,
            CharacterCreationSkillsDigest.ReceiptLedgerRootDigest,
            binding.SkillsAuthorityDigest,
            binding.RuntimeDigest,
            (int)preview.ActiveSkillPointBudget.Remaining,
            (int)preview.SkillGroupPointBudget.Remaining,
            (int)preview.KnowledgeSkillPointBudget.Remaining,
            preview.KnowledgePointOverflowToActive,
            CharacterDocumentChanged: false,
            string.Empty);
        receipt = receipt with { ReceiptDigest = CharacterCreationSkillsDigest.ComputeReceipt(receipt) };
        CharacterOverviewState committedOverview = NewCreationOverview(binding.WorkspaceId, committedRevision, committedRevision);
        Require(CharacterCreationSkillsDraftIntegrity.IsValidStateProjection(committedState)
                && CharacterCreationSkillsDraftIntegrity.IsValidReceiptLedger([receipt], binding.WorkspaceId, committedRevision),
            "The refresh-failure fixture must contain a Core-valid committed projection and receipt ledger.");
        Require(CreationSkillsPhoneAuthority.ReceiptMatches(receipt, preview, committedState, committedOverview, idempotencyKey)
                && CreationSkillsPhoneAuthority.ReceiptMatchesBeforeActivation(receipt, preview, committedState,
                    fixture.Overview, idempotencyKey),
            "The receipt must match the exact Core preview and committed draft before and after activation.");
        Require(!CreationSkillsPhoneAuthority.ReceiptMatches(
                receipt with { ReceiptDigest = CanonicalDigest('9') }, preview, committedState, committedOverview, idempotencyKey),
            "The receipt gate must reject a forged receipt digest.");
        CharacterCreationSkillsReceipt wrongBudget = receipt with { KnowledgePointsRemaining = receipt.KnowledgePointsRemaining + 1 };
        wrongBudget = wrongBudget with { ReceiptDigest = CharacterCreationSkillsDigest.ComputeReceipt(wrongBudget) };
        Require(!CreationSkillsPhoneAuthority.ReceiptMatches(wrongBudget, preview, committedState, committedOverview, idempotencyKey)
                && !CreationSkillsPhoneAuthority.ReceiptMatchesBeforeActivation(wrongBudget, preview, committedState,
                    fixture.Overview, idempotencyKey),
            "Re-sealing a receipt cannot authorize a knowledge budget that differs from Core's preview.");
        CreationSkillsPhoneConfirmResult result = CreationSkillsPhoneAuthority
            .CommittedRefreshRequired(receipt, committedState, ["presenter-refresh-failed"]);
        Require(
            result.Outcome == CharacterCreationFoundationOutcomes.Success
            && result.Receipt == receipt
            && result.RefreshedState == committedState,
            "A validated durable commit must not be relabeled as an uncommitted conflict.");
        Require(
            result.Blockers.Contains(
                CharacterCreationSkillsBlockers.PostCommitRefreshRequired,
                StringComparer.Ordinal),
            "A durable commit with a failed phone refresh must carry explicit recovery semantics.");
        return Task.CompletedTask;
    }

    private static SkillsFixture NewSkillsFixture()
    {
        AttributesFixture attributesFixture = NewAttributesFixture();
        CharacterWorkspaceId workspaceId = attributesFixture.State.Binding.WorkspaceId;
        CharacterCreationPrerequisiteDraft prerequisite = attributesFixture.State.PrerequisiteDraft!;
        // Skills evaluates knowledge points from the retained Attributes rows.
        // Keep the shared BOD/AGI-only Attributes fixture scoped to its own tests.
        CharacterCreationAttributeAllocation[] attributeAllocations =
        [
            .. attributesFixture.Allocations,
            new("INT", 2, 0),
            new("LOG", 1, 0)
        ];
        CharacterCreationAttributeProjection[] attributeProjections =
        [
            .. attributesFixture.Preview.Attributes,
            NewAttribute("INT", current: 3, priorityPoints: 2),
            NewAttribute("LOG", current: 2, priorityPoints: 1)
        ];
        CharacterCreationAttributesDraft attributes = new(
            CharacterCreationAttributesSchemas.DraftV1,
            workspaceId,
            DraftRevision: 5,
            BaseContentRevision: 5,
            attributesFixture.State.Binding.RawCharacterXmlDigest,
            prerequisite.DraftRevision,
            prerequisite.DraftDigest,
            prerequisite.AuthorityDigest,
            "11111111-1111-1111-1111-111111111111",
            CanonicalDigest('4'),
            HalvesNormalAttributePoints: false,
            NormalPointTotal: 10,
            NormalPointUsed: 4,
            SpecialPointTotal: 0,
            SpecialPointUsed: 0,
            CreationKarmaTotal: 25,
            CreationKarmaUsed: 0,
            attributeAllocations,
            attributeProjections,
            ["metatypes.xml#human"],
            CharacterEffectsApplied: false,
            string.Empty);
        attributes = attributes with
        {
            DraftDigest = CharacterCreationSkillsDigest.Compute(attributes with { DraftDigest = string.Empty })
        };
        string effectiveInputs = CanonicalDigest('6');
        var specialization = new CharacterCreationSkillSpecializationOption(
            "spec-pistols",
            "Semi-Automatics",
            "skills.xml#pistols/spec:semi-automatics");
        string activeId = "11111111-1111-1111-1111-111111111111";
        string[] activeAnchors = [$"skills.xml#skill:{activeId}"];
        var active = new CharacterCreationSkillCatalogEntry(
            activeId,
            CharacterCreationSkillKinds.Active,
            "Pistols",
            "Combat Active",
            "AGI",
            SkillGroup: null,
            IsExotic: false,
            CharacterCreationStandardPrioritySkillsRules.ComputeCatalogProjectionDigest(
                effectiveInputs,
                activeId,
                CharacterCreationSkillKinds.Active,
                "Pistols",
                "Combat Active",
                "AGI",
                null,
                false,
                [specialization],
                activeAnchors),
            [specialization],
            activeAnchors);
        string languageId = "22222222-2222-2222-2222-222222222222";
        string[] languageAnchors = [$"skills.xml#skill:{languageId}"];
        var language = new CharacterCreationSkillCatalogEntry(
            languageId,
            CharacterCreationSkillKinds.Knowledge,
            "English",
            "Language",
            "INT",
            SkillGroup: null,
            IsExotic: false,
            CharacterCreationStandardPrioritySkillsRules.ComputeCatalogProjectionDigest(
                effectiveInputs,
                languageId,
                CharacterCreationSkillKinds.Knowledge,
                "English",
                "Language",
                "INT",
                null,
                false,
                [],
                languageAnchors,
                canBeNativeLanguage: true),
            [],
            languageAnchors)
        {
            CanBeNativeLanguage = true
        };
        string runtimeDigest = CharacterCreationStandardPrioritySkillsRules.ComputeRuntimeDigest(
            usePointsOnBrokenGroups: false,
            strictSkillGroupsInCreateMode: false,
            specializationsBreakSkillGroups: true);
        var authority = new CharacterCreationSkillsAuthority(
            CharacterCreationSkillsSchemas.AuthorityV1,
            "standard",
            effectiveInputs,
            CanonicalDigest('7'),
            CharacterCreationStandardPrioritySkillsRules.KnowledgePointsExpression,
            6,
            6,
            6,
            1,
            false,
            false,
            true,
            [active],
            [language],
            [],
            [],
            ["priorities.xml#category:Skills", "settings.xml#setting:standard", "skills.xml"],
            [],
            true,
            runtimeDigest,
            string.Empty);
        authority = authority with
        {
            AuthorityDigest = CharacterCreationSkillsDigest.Compute(
                authority with { AuthorityDigest = string.Empty })
        };
        CharacterCreationSkillsBinding binding = new(
            workspaceId,
            ContentRevision: 6,
            SavedRevision: 6,
            attributesFixture.State.Binding.RawCharacterXmlDigest,
            new string('b', 64),
            prerequisite.DraftRevision,
            prerequisite.DraftDigest,
            prerequisite.AuthorityDigest,
            attributes.DraftRevision,
            attributes.DraftDigest,
            authority.AuthorityDigest,
            authority.RuntimeDigest,
            CharacterCreationSkillsDigest.Compute(Array.Empty<CharacterCreationKnowledgePointContribution>()));
        CharacterCreationSkillAllocation[] allocations =
        [
            new(activeId, CharacterCreationSkillKinds.Active, 2, specialization.OptionId, false),
            new(languageId, CharacterCreationSkillKinds.Knowledge, null, null, true)
        ];
        CharacterCreationBudgetState stateActiveBudget = NewBudget("active-skills", 28, 0);
        CharacterCreationBudgetState stateGroupBudget = NewBudget("skill-groups", 2, 0);
        CharacterCreationBudgetState stateKnowledgeBudget = NewBudget("knowledge-skills", 10, 0);
        var state = new CharacterCreationSkillsState(
            CharacterCreationSkillsSchemas.SnapshotV1,
            binding,
            authority,
            prerequisite,
            attributes,
            PendingDraft: null,
            [],
            [],
            [],
            stateActiveBudget,
            stateGroupBudget,
            stateKnowledgeBudget,
            IntuitionUnaugmented: 3,
            LogicUnaugmented: 2,
            [],
            CanEdit: true,
            SnapshotDigest: string.Empty)
        {
            SelectedActiveSkillPoints = 28,
            SelectedSkillGroupPoints = 2
        };
        state = state with
        {
            SnapshotDigest = CharacterCreationSkillsDigest.Compute(
                state with { SnapshotDigest = string.Empty })
        };
        var session = CharacterCreationSkillsService.CreateDraftSession(state);
        Require(session is not null, "The Skills fixture must open a validated Core draft session.");
        var preview = session!.Preview(allocations, []);
        Require(preview.Outcome == CharacterCreationFoundationOutcomes.Success
                && preview.Value is { CanConfirm: true } && preview.Blockers.Count == 0,
            $"Core must project the Skills fixture selections: {string.Join(",", preview.Blockers)}");
        return new SkillsFixture(
            state,
            NewCreationOverview(workspaceId, 6, 6),
            preview.Value!,
            allocations,
            active,
            language,
            specialization);
    }

    private static AttributesFixture NewAttributesFixture()
    {
        CharacterWorkspaceId workspaceId = new("attributes-phone-authority");
        CharacterCreationMetatypeAttributeProjection[] heritageAttributes =
        [
            new("BOD", 1, 6, 10),
            new("AGI", 1, 6, 10)
        ];
        CharacterCreationPrerequisiteDraft prerequisite = new(
            CharacterCreationPrerequisiteSchemas.DraftV1,
            workspaceId,
            DraftRevision: 4,
            BaseContentRevision: 4,
            CanonicalDigest('1'),
            CanonicalDigest('2'),
            CharacterCreationBuildMethods.Priority,
            "223a11ff-80e0-428b-89a9-6ef1c243b8b6",
            "Standard",
            ["A", "B", "C", "D", "E"],
            SumToTenTarget: null,
            [],
            CreationKarmaTotal: 25,
            CreationKarmaUsed: 0,
            ["priority.xml#standard"],
            CanonicalDigest('3'))
        {
            HeritageSelection = new CharacterCreationPriorityHeritageSelection(
                "human",
                CharacterCreationPriorityChildKinds.Metatype,
                "priority-heritage",
                "11111111-1111-1111-1111-111111111111",
                MetavariantSourceId: null,
                "Human",
                MetavariantName: null,
                SpecialAttributePoints: 0,
                KarmaCost: 0,
                HalvesNormalAttributePoints: false,
                heritageAttributes,
                CanonicalDigest('4'),
                CanonicalDigest('5'),
                ["metatypes.xml#human"]),
            TalentSelection = new CharacterCreationPriorityTalentSelection(
                "mundane",
                "priority-talent",
                "Mundane",
                "Mundane",
                SpecialAttributePoints: 0,
                Magic: null,
                Resonance: null,
                Depth: null,
                [],
                CanonicalDigest('6'),
                ["priority.xml#mundane"]),
            EffectiveNormalAttributePoints = 10,
            TotalSpecialAttributePoints = 0
        };
        CharacterCreationAttributesBinding binding = new(
            workspaceId,
            ContentRevision: 5,
            SavedRevision: 5,
            CanonicalDigest('1'),
            new string('a', 64),
            prerequisite.DraftRevision,
            prerequisite.DraftDigest,
            prerequisite.AuthorityDigest);
        CharacterCreationAttributeAllocation[] allocations =
        [
            new("BOD", 1, 0),
            new("AGI", 0, 0)
        ];
        CharacterCreationAttributeProjection[] attributes =
        [
            NewAttribute("BOD", current: 2, priorityPoints: 1),
            NewAttribute("AGI", current: 1, priorityPoints: 0)
        ];
        CharacterCreationBudgetState normal = NewBudget("normal", 10, 1);
        CharacterCreationBudgetState special = NewBudget("special", 0, 0);
        CharacterCreationBudgetState karma = NewBudget("karma", 25, 0);
        CharacterCreationAttributesState state = new(
            CharacterCreationAttributesSchemas.SnapshotV1,
            binding,
            prerequisite,
            PendingDraft: null,
            attributes,
            normal,
            special,
            karma,
            MaxNumberMaxAttributesCreate: 1,
            [],
            CanEdit: true,
            CanonicalDigest('7'))
        {
            KarmaAttribute = 5
        };
        CharacterCreationAttributesPreview preview = new(
            CharacterCreationAttributesSchemas.PreviewV1,
            binding,
            attributes,
            normal,
            special,
            karma,
            [],
            RequiresExplicitConfirmation: true,
            CanConfirm: true,
            CanonicalDigest('8'));
        return new AttributesFixture(
            state,
            NewCreationOverview(workspaceId, 5, 5),
            preview,
            allocations);
    }

    private static CharacterCreationAttributeProjection NewAttribute(
        string id,
        int current,
        int priorityPoints)
        => new(
            id,
            CharacterCreationAttributeCategories.Normal,
            Minimum: 1,
            Maximum: 6,
            AugmentedMaximum: 10,
            current,
            PriorityPointsSpent: priorityPoints,
            KarmaLevels: 0,
            PriorityPointCost: priorityPoints,
            KarmaCost: 0,
            IsEnabled: true,
            [],
            [$"metatypes.xml#human:{id}"]);

    private static CharacterCreationBudgetState NewBudget(
        string id,
        decimal total,
        decimal used)
        => new(
            id,
            id,
            total,
            used,
            total - used,
            IsExact: true,
            [],
            "points");

    private static Task WizardMetricsReserveSpaceForLabelsAndWrapExactValuesAsync()
    {
        foreach (string caption in new[] { "Settings profile", "Einstellungsprofil", "Perfil de configuración" })
        foreach (string value in new[]
        {
            "223a11ff-80e0-428b-89a9-6ef1c243b8b6",
            new string('a', 64), "1", "1000 nuyen", "", " "
        })
        {
            Grid metric = NativeTheme.Metric(caption, value);
            Label[] labels = metric.Children.OfType<Label>().ToArray();
            Require(metric.ColumnDefinitions.Count == 2
                && metric.ColumnDefinitions.All(column => column.Width.IsStar)
                && metric.ColumnDefinitions[0].Width.Value == metric.ColumnDefinitions[1].Width.Value,
                "A long value must not claim unbounded Auto width or squeeze the caption column.");
            Require(labels.Length == 2 && labels[0].Text == caption
                && labels[1].Text == (string.IsNullOrWhiteSpace(value) ? "—" : value),
                "Metric labels and nonempty values must remain exact, without truncating identifiers.");
            Require(Grid.GetColumn(labels[0]) == 0 && Grid.GetColumn(labels[1]) == 1
                && labels[0].LineBreakMode == LineBreakMode.WordWrap
                && labels[1].LineBreakMode == LineBreakMode.CharacterWrap
                && labels[1].HorizontalTextAlignment == TextAlignment.End,
                "Captions should word-wrap while identifiers wrap inside the bounded trailing column.");
            Require(metric.HeightRequest == -1
                && labels.All(label => label.HeightRequest == -1 && label.MaxLines == -1
                    && label.FontAutoScalingEnabled),
                "Narrow screens and accessibility font scaling must be allowed to grow the metric row.");
        }
        return Task.CompletedTask;
    }

    private static async Task VehicleWorkshopOrdinaryConfirmationAsync()
    {
        foreach (bool duringShell in new[] { false, true })
        foreach (string change in new[] { "none", "owner", "owner-aba", "workspace", "workspace-aba",
                     "dirty", "revision", "receipt", "bytes", "page" })
        {
            using var fixture = new VehicleOrdinaryConfirmationFixture();
            var displayed = fixture.Coordinator.ReviewCareerVehicleWorkshop();
            var entry = fixture.Coordinator.CaptureCareerSocialEntry();
            Require(displayed.CanConfirm && entry is not null, "Ordinary fixture requires a current review.");
            var before = (fixture.ResolveCalls, fixture.PrepareCalls, fixture.RecoverCalls);
            bool visible = true;
            async Task ChangeAsync()
            {
                await Task.Yield();
                if (change == "page") visible = false;
                else fixture.Change(change);
            }
            if (duringShell) fixture.BeforeShell = ChangeAsync;
            else fixture.BeforeRefresh = ChangeAsync;
            var result = await fixture.Coordinator.ConfirmCareerVehicleWorkshopAsync(displayed, entry!, () => visible);
            Require(fixture.ResolveCalls - before.ResolveCalls == 2
                && fixture.PrepareCalls - before.PrepareCalls == 3
                && fixture.RecoverCalls - before.RecoverCalls == 1,
                "Ordinary confirmation must not repeat full receipt resolution after either await.");
            Require(fixture.Commits == 1 && fixture.WorkspaceWrites == 1 && fixture.RefreshCalls == 1,
                "Ordinary refresh performs exactly one purchase and durable save.");
            if (change == "none")
                Require(result.HasAppliedReceipt && result.Notice == Sr5CareerVehicleWorkshopNotices.CommitApplied
                    && fixture.ShellSyncs == 1, "Unchanged ordinary confirmation returns the verified receipt.");
            else
                Require(!result.HasAppliedReceipt && result.Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
                    && fixture.ShellSyncs == (duringShell ? 1 : 0),
                    $"Changed {change} must expire the receipt after {(duringShell ? "shell" : "presenter")} await.");
        }
    }

    private sealed class VehicleOrdinaryConfirmationFixture : IDisposable,
        ICharacterVehicleWorkshopAuthority, ICharacterSourceDataResolver, ICharacterSourceDataContext,
        ISr5CareerVehicleWorkshopWorkspaceStore, ISr5CareerVehicleWorkshopCheckpointStore
    {
        private readonly CharacterWorkspaceId _workspace = new("965a602783bd413a9dd022b7f5025a71");
        private readonly string _digest = new('a', 64);
        private readonly CharacterVehicleWorkshopCatalog _catalog;
        private string _xml = "<character><nuyen>100000</nuyen></character>";
        private long _revision = 7;
        private CharacterVehicleWorkshopCommitReceipt? _receipt;
        private Sr5CareerVehicleWorkshopCheckpoint? _checkpoint;
        private readonly Microsoft.Maui.Storage.IPreferences _prior = Microsoft.Maui.Storage.Preferences.Default;
        private readonly System.Reflection.MethodInfo _setPreferences = typeof(Microsoft.Maui.Storage.Preferences)
            .GetMethod("SetDefault", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.NonPublic)!;
        private readonly AfterRunAuthorityHarness.ControlledLinkedOwner _owners = new();
        public RunnerSessionCoordinator Coordinator { get; }
        private CharacterOverviewState State { get; set; }
        public int ResolveCalls { get; private set; }
        public int PrepareCalls { get; private set; }
        public int RecoverCalls { get; private set; }
        public int Commits { get; private set; }
        public int WorkspaceWrites { get; private set; }
        public int RefreshCalls { get; private set; }
        public int ShellSyncs { get; private set; }
        public Func<Task>? BeforeRefresh { get; set; }
        public Func<Task>? BeforeShell { get; set; }

        public VehicleOrdinaryConfirmationFixture()
        {
            _setPreferences.Invoke(null, [new AfterRunAuthorityHarness.RuntimePreferences()]);
            var owner = _owners.Capture();
            var creation = NewCreationOverview(_workspace, 7, 7);
            State = creation with { Profile = creation.Profile! with { Created = true },
                Rules = new CharacterRulesSection("SR5", "", "", 0, 0, 0, 0, []),
                DisplayOwnerContext = owner, Session = creation.Session with { OwnerContext = owner } };
            var binding = new CharacterVehicleWorkshopSourceBinding("SR5", "standard",
                CharacterVehicleWorkshopRules.SemanticsVersion, _digest, _digest, _digest, _digest, _digest,
                false, 1, false, 1, true);
            CharacterVehicleWorkshopChassisEntry chassis = new(new(Guid.NewGuid()),
                CharacterVehicleChassisKind.Vehicle, CharacterVehicleChassisPosture.Stock, "Test vehicle", "Groundcraft",
                4, 3, 2, 2, 100, 80, 3, 10, 4, 8, 3, 4, 4,
                10000m, new(6, CharacterVehicleWorkshopLegality.Legal, false), "R5", "100", "",
                CharacterVehicleWorkshopProjectionStatus.Exact, "", [], [])
                { SourceDroneModificationSlots = 4, SourceAdditionalModificationSlots = 0,
                    SourceCategoryModificationSlots = new(0, 0, 0, 0, 0, 0, false) };
            var catalog = new CharacterVehicleWorkshopCatalog(binding, [chassis], [], [], "");
            _catalog = catalog with { DeclaredCatalogDigest = CharacterVehicleWorkshopRules.ComputeCatalogDigest(catalog) };
            var presenter = ResourcesDisclosureDependencyProxy.Create<IVehicleRecoveryPresenter>((method, args) =>
                method == "get_State" ? State : method == "LoadAsync" ? RefreshAsync(args!)
                    : throw new InvalidOperationException(method));
            var client = ResourcesDisclosureDependencyProxy.Create<IResourcesDisclosureClient>((method, args) =>
                method == "CaptureOwnerContext" ? _owners.Capture() : throw new InvalidOperationException(method));
            var shell = ResourcesDisclosureDependencyProxy.Create<Chummer.Presentation.Shell.IShellPresenter>((method, args) =>
            {
                if (method == "get_State") return Chummer.Presentation.Shell.ShellState.Empty with { OwnerContext = _owners.Capture() };
                if (method == "SyncWorkspaceContextAsync") { ShellSyncs++; return BeforeShell?.Invoke() ?? Task.CompletedTask; }
                throw new InvalidOperationException(method);
            });
            Coordinator = new(presenter, client, null!, null!, null!, null!, null!, shell,
                ResourcesDisclosureDependencyProxy.Create<Chummer.Presentation.Shell.IShellSurfaceResolver>((method, args) =>
                    method == "Resolve" ? Chummer.Presentation.Shell.ShellSurfaceState.Empty : throw new InvalidOperationException(method)),
                null!, null!, null!, null!, StrictPageProxy.Create<Chummer.Android.Platform.IAndroidAccountLinkService>(), null!, null!,
                careerVehicleWorkshopService: new(this, this, this, this), damageJournalOwnerAccessor: _owners);
        }

        private async Task RefreshAsync(object?[] args)
        {
            Require(Equals(args[0], State.DisplayOwnerContext) && Equals(args[1], _workspace)
                && _owners.ActiveLeases == 0, "Ordinary refresh runs outside the owner lease.");
            RefreshCalls++;
            SetRevision(_revision, _revision);
            if (BeforeRefresh is { } before) await before();
        }
        private void SetRevision(long content, long saved)
            => State = State with { Session = State.Session with { OpenWorkspaces = State.Session.OpenWorkspaces
                .Select(workspace => workspace.Id == State.WorkspaceId
                    ? workspace with { ContentRevision = content, SavedRevision = saved } : workspace).ToArray() } };
        public void Change(string change)
        {
            switch (change)
            {
                case "owner": _owners.Set(new("other-owner")); break;
                case "owner-aba":
                    _owners.Set(new("other-owner")); _owners.Set(Chummer.Contracts.Owners.OwnerScope.LocalSingleUser); break;
                case "workspace": State = State with { WorkspaceId = new("other-runner") }; break;
                case "workspace-aba":
                    State = State with { WorkspaceId = new("other-runner") };
                    Coordinator.CaptureAfterRunRewardBinding(Guid.NewGuid());
                    State = State with { WorkspaceId = _workspace }; break;
                case "dirty": SetRevision(9, 8); break;
                case "revision": SetRevision(9, 9); break;
                case "receipt": _checkpoint = _checkpoint! with { Receipt = _receipt! with { NuyenDelta = -1 } }; break;
                case "bytes": _xml = "<character><nuyen>1</nuyen></character>"; break;
            }
        }
        public ICharacterSourceDataContext? TryCreateContext(string xml) => this;
        public bool TryResolveVehicleWorkshopCatalog(out CharacterVehicleWorkshopCatalog catalog)
        { ResolveCalls++; catalog = _catalog; return true; }
        public bool TryResolveCyberwareGradeDeviceRating(string gradeName, string improvementSource, out int deviceRating)
            => throw new InvalidOperationException("Workshop confirmation must not reprice cyberware.");
        public bool TryResolveVehicleModBonuses(string sourceId, string name, out CharacterVehicleModSourceBonuses bonuses)
            => throw new InvalidOperationException("Workshop confirmation must use the reviewed catalog.");
        public CharacterVehicleWorkshopPreparation Prepare(string xml, long revision, CharacterVehicleWorkshopCatalog catalog)
        {
            PrepareCalls++;
            return new(true, [], revision, CharacterVehicleWorkshopRules.ComputeCharacterDigest(xml),
                revision == 7 ? 100000m : 90000m, catalog.Binding, catalog.DeclaredCatalogDigest,
                catalog.Chassis, catalog.Modifications, catalog.WeaponMountComponents, []);
        }
        public CharacterVehicleWorkshopQuote Quote(CharacterVehicleWorkshopPreparation preparation, CharacterVehicleWorkshopSelection selection)
            => CharacterVehicleWorkshopRules.Quote(preparation, selection);
        public CharacterVehicleWorkshopCommitResult Commit(string xml, long revision, CharacterVehicleWorkshopCatalog catalog,
            CharacterVehicleWorkshopCommitCommand command)
        {
            Commits++;
            string output = "<character><nuyen>90000</nuyen><vehicle/></character>";
            string digest = CharacterVehicleWorkshopRules.ComputeCharacterDigest(output);
            var receipt = new CharacterVehicleWorkshopCommitReceipt(8, digest, 7, command.ExpectedCharacterDigest,
                100000m, catalog.DeclaredCatalogDigest, command.ExpectedQuoteDigest,
                CharacterVehicleWorkshopRules.ComputeIdempotencyKeyDigest(command.IdempotencyKey),
                CharacterVehicleWorkshopRules.ComputeCommandDigest(command), command.Selection.NewVehicleInstanceId,
                command.NewExpenseId, -10000m, _digest, _digest, true, "");
            _receipt = receipt with { ReceiptDigest = CharacterVehicleWorkshopRules.ComputeReceiptDigest(receipt) };
            return new(CharacterVehicleWorkshopCommitStatus.Committed, "", 7, 8, command.ExpectedCharacterDigest,
                digest, output, command.Selection.NewVehicleInstanceId, command.NewExpenseId, -10000m, _receipt);
        }
        public CharacterVehicleWorkshopCommitResult Recover(string xml, long revision, CharacterVehicleWorkshopCatalog catalog,
            CharacterVehicleWorkshopCommitCommand command)
        {
            RecoverCalls++;
            return new(CharacterVehicleWorkshopCommitStatus.Recovered, "", 7, 8, command.ExpectedCharacterDigest,
                CharacterVehicleWorkshopRules.ComputeCharacterDigest(xml), xml,
                command.Selection.NewVehicleInstanceId, command.NewExpenseId, -10000m, _receipt);
        }
        public CharacterVehicleWorkshopCommitResult Undo(string xml, long revision, CharacterVehicleWorkshopCatalog catalog,
            CharacterVehicleWorkshopUndoCommand command) => throw new InvalidOperationException("Unexpected Undo.");
        public Action? BeforeRead { get; set; }
        public Sr5CareerVehicleWorkshopWorkspaceSnapshot? Read(CharacterWorkspaceId id)
        {
            BeforeRead?.Invoke();
            return id == _workspace ? new(id, _revision, _revision, new WorkspaceDocument(_xml, RulesetDefaults.Sr5)) : null;
        }
        public Sr5CareerVehicleWorkshopWorkspaceWriteResult ReplaceAndCheckpoint(Sr5CareerVehicleWorkshopWorkspaceSnapshot expected, string xml)
        { WorkspaceWrites++; _xml = xml; _revision++; return new(true, false, _revision, _revision, ""); }
        Sr5CareerVehicleWorkshopCheckpoint? ISr5CareerVehicleWorkshopCheckpointStore.Read(CharacterWorkspaceId id) => _checkpoint;
        public int CheckpointWrites { get; private set; }
        public void Write(Sr5CareerVehicleWorkshopCheckpoint checkpoint)
        {
            CheckpointWrites++;
            _checkpoint = checkpoint;
        }
        public void Clear(CharacterWorkspaceId id) => throw new InvalidOperationException("Unexpected receipt clear.");
        public void Dispose() { Coordinator.Dispose(); _setPreferences.Invoke(null, [_prior]); }
    }

    private static async Task VehicleWorkshopPresenterRecoveryAsync()
    {
        using (var fixture = new VehiclePresenterRecoveryFixture())
        {
            var entry = fixture.Coordinator.CaptureCareerSocialEntry();
            Require(entry is not null, "Recovery fixture requires a clean owner-bound Career entry.");
            var snapshot = fixture.Coordinator.LoadCareerVehicleWorkshop();
            Require(snapshot.RequiresPresenterRefresh && !snapshot.IsReady && snapshot.HasAppliedReceipt,
                "Saved revision 8 with presenter 7 must offer receipt-bound recovery, not an endless stale blocker.");
            using (var ui = new AfterRunAuthorityHarness.IssuedPageUiContext())
            {
                await ui.RunAsync(async () =>
                {
                    var page = await OpenWorkshopAsync(ui, fixture);
                    try
                    {
                        await page.JoinPageWorkAsync().WaitAsync(TimeSpan.FromSeconds(10));
                        var body = (VerticalStackLayout)((ScrollView)page.Content!).Content;
                        Require(body.Children.OfType<Button>().Select(button => button.AutomationId)
                            .SequenceEqual(["career-vehicle-workshop-refresh-saved"]),
                            "The stale receipt page offers reload without purchase, Undo or reopen controls.");
                    }
                    finally { ResourcesDisclosureLifecycle(page, "OnDisappearing"); }
                });
            }
            var action = new Sr5CareerVehicleWorkshopPresenterRefreshAction(snapshot);
            var recovered = await fixture.Coordinator.RefreshCareerVehicleWorkshopPresenterAsync(action, entry, () => true);
            Require(recovered.IsReady && recovered.HasAppliedReceipt && fixture.State.ContentRevision == 8
                && fixture.RefreshCalls == 1 && fixture.ShellSyncs == 1,
                "One verified reload recovers the receipt at the durable revision.");
            await fixture.Coordinator.RefreshCareerVehicleWorkshopPresenterAsync(action, entry, () => true);
            Require(fixture.RefreshCalls == 1 && fixture.Mutations == 0,
                "Retained recovery callbacks cannot refresh twice or repeat a purchase.");
        }
        using (var fixture = new VehiclePresenterRecoveryFixture { FailRefresh = true })
        {
            var entry = fixture.Coordinator.CaptureCareerSocialEntry();
            var snapshot = fixture.Coordinator.LoadCareerVehicleWorkshop();
            var action = new Sr5CareerVehicleWorkshopPresenterRefreshAction(snapshot);
            var failed = await fixture.Coordinator.RefreshCareerVehicleWorkshopPresenterAsync(action, entry, () => true);
            Require(failed.Notice == Sr5CareerVehicleWorkshopNotices.PresenterRefreshFailed
                && fixture.RefreshCalls == 1 && fixture.ShellSyncs == 0 && fixture.State.ContentRevision == 7,
                "Presenter failure leaves explicit recovery and does not retry automatically.");
            await fixture.Coordinator.RefreshCareerVehicleWorkshopPresenterAsync(action, entry, () => true);
            Require(fixture.RefreshCalls == 1 && fixture.Coordinator.LoadCareerVehicleWorkshop().RequiresPresenterRefresh,
                "Failed callbacks stay retired while a fresh user action can recover later.");
            fixture.FailRefresh = false;
            var retry = await fixture.Coordinator.RefreshCareerVehicleWorkshopPresenterAsync(
                new(fixture.Coordinator.LoadCareerVehicleWorkshop()), entry, () => true);
            Require(retry.IsReady && fixture.RefreshCalls == 2 && fixture.Mutations == 0,
                "A fresh explicit retry recovers without repeating the durable purchase.");
        }
        using (var fixture = new VehiclePresenterRecoveryFixture { FailCheckpoint = true })
        {
            var failed = fixture.Coordinator.LoadCareerVehicleWorkshop();
            Require(!failed.IsReady && !failed.RequiresPresenterRefresh
                && failed.Notice == Sr5CareerVehicleWorkshopNotices.PresenterRefreshFailed
                && fixture.RefreshCalls == 0 && fixture.Mutations == 0,
                "Persistent checkpoint failure leaves close/reopen guidance without a refresh or commit loop.");
        }
        foreach (string change in new[] { "owner", "owner-aba", "workspace", "workspace-aba", "dirty", "revision", "receipt", "page" })
        {
            using var fixture = new VehiclePresenterRecoveryFixture();
            var entry = fixture.Coordinator.CaptureCareerSocialEntry();
            var snapshot = fixture.Coordinator.LoadCareerVehicleWorkshop();
            fixture.Change(change);
            var result = await fixture.Coordinator.RefreshCareerVehicleWorkshopPresenterAsync(
                new(snapshot), entry, () => change != "page");
            Require(!result.IsReady && fixture.RefreshCalls == 0 && fixture.Mutations == 0,
                change + ": a stale recovery binding must not reload or mutate.");
        }
        foreach (string change in new[] { "owner", "owner-aba", "workspace", "workspace-aba", "dirty", "receipt", "page" })
        {
            using var fixture = new VehiclePresenterRecoveryFixture();
            var entry = fixture.Coordinator.CaptureCareerSocialEntry();
            var snapshot = fixture.Coordinator.LoadCareerVehicleWorkshop();
            var started = NewSignal();
            var release = NewSignal();
            bool visible = true;
            fixture.BeforeRefresh = async () => { started.SetResult(); await release.Task; };
            var pending = fixture.Coordinator.RefreshCareerVehicleWorkshopPresenterAsync(new(snapshot), entry, () => visible);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (change == "page") visible = false; else fixture.Change(change);
            release.SetResult();
            var result = await pending;
            Require(!result.IsReady && fixture.ShellSyncs == 0 && fixture.Mutations == 0,
                change + ": recheck the original receipt and visible context after presenter await.");
        }
        using (var fixture = new VehiclePresenterRecoveryFixture())
        {
            var entry = fixture.Coordinator.CaptureCareerSocialEntry();
            var snapshot = fixture.Coordinator.LoadCareerVehicleWorkshop();
            var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_workspaceActivationGate",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(fixture.Coordinator)!;
            await gate.WaitAsync();
            Task<Sr5CareerVehicleWorkshopSnapshot> pending;
            try
            {
                pending = fixture.Coordinator.RefreshCareerVehicleWorkshopPresenterAsync(new(snapshot), entry, () => true);
                fixture.Change("owner");
            }
            finally { gate.Release(); }
            Require(!(await pending).IsReady && fixture.RefreshCalls == 0,
                "An owner change while queued must be refused after acquiring the activation gate.");
        }
        using (var fixture = new VehiclePresenterRecoveryFixture())
        {
            var entry = fixture.Coordinator.CaptureCareerSocialEntry();
            var snapshot = fixture.Coordinator.LoadCareerVehicleWorkshop();
            bool visible = true;
            fixture.BeforeShell = async () => { await Task.Yield(); visible = false; };
            var result = await fixture.Coordinator.RefreshCareerVehicleWorkshopPresenterAsync(new(snapshot), entry, () => visible);
            Require(!result.IsReady && fixture.RefreshCalls == 1 && fixture.ShellSyncs == 1 && fixture.Mutations == 0,
                "Navigation during shell synchronization cannot publish a successful stale recovery.");
        }
    }

    private static async Task<Sr5CareerVehicleWorkshopPage> OpenWorkshopAsync(
        AfterRunAuthorityHarness.IssuedPageUiContext ui, VehiclePresenterRecoveryFixture fixture)
    {
        typeof(RunnerSessionCoordinator).GetField("_initialized",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(fixture.Coordinator, true);
        var page = new Sr5CareerVehicleWorkshopPage(fixture.Coordinator);
        await ui.BeginAsyncVoid(() => ResourcesDisclosureLifecycle(page, "OnAppearing"))
            .WaitAsync(TimeSpan.FromSeconds(10));
        return page;
    }

    private static async Task CheckChassisSelectionAsync(
        AfterRunAuthorityHarness.IssuedPageUiContext ui, string change)
    {
        using var fixture = new VehicleOrdinaryConfirmationFixture();
        typeof(RunnerSessionCoordinator).GetField("_initialized",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(fixture.Coordinator, true);
        var page = new Sr5CareerVehicleChassisPage(fixture.Coordinator);
        var root = new ContentPage();
        var navigation = new NavigationPage(root);
        await navigation.PushAsync(page, animated: false);
        var window = new Window(navigation);
        using var alerts = new AfterRunAuthorityHarness.IssuedPageAlerts(page, window);
        await alerts.PreflightAsync();
        alerts.Messages.Clear();
        var entered = NewSignal();
        var release = NewSignal();
        int uiThread = Environment.CurrentManagedThreadId;
        Task? pending = null;
        try
        {
            await ui.BeginAsyncVoid(() => ResourcesDisclosureLifecycle(page, "OnAppearing"))
                .WaitAsync(TimeSpan.FromSeconds(10));
            await page.JoinPageWorkAsync().WaitAsync(TimeSpan.FromSeconds(10));
            var host = (Grid)page.Content!;
            var progress = host.Children.OfType<ActivityIndicator>().Single();
            var choices = host.Children.OfType<Grid>().Single();
            var results = (VerticalStackLayout)choices.Children.OfType<ScrollView>().Single().Content!;
            var card = results.Children.OfType<Border>().Single();
            var select = ((Grid)card.Content!).Children.OfType<Button>().Single();
            // The retained control was drawn against Editing. A different page
            // can since have put the same draft into a pending confirmation.
            Sr5CareerVehicleWorkshopCheckpoint? applying = null;
            var store = (ISr5CareerVehicleWorkshopCheckpointStore)fixture;
            if (change == "applying")
            {
                var review = fixture.Coordinator.ReviewCareerVehicleWorkshop();
                Require(review.CanConfirm && review.Checkpoint?.Command is not null,
                    "The pending checkpoint must contain a real reviewed command.");
                applying = review.Checkpoint! with { Phase = Sr5CareerVehicleWorkshopPhase.Applying, Receipt = null };
                store.Write(applying);
            }
            int writes = fixture.CheckpointWrites;
            int reader = uiThread;
            fixture.BeforeRead = () =>
            {
                fixture.BeforeRead = null;
                reader = Environment.CurrentManagedThreadId;
                entered.TrySetResult();
                if (reader != uiThread && !release.Task.Wait(TimeSpan.FromSeconds(10)))
                    throw new TimeoutException("Timed out waiting for the chassis picker dispatcher.");
            };
            pending = ui.BeginAsyncVoid(() => ((IButtonController)select).SendClicked());
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Require(reader != uiThread && progress.IsVisible && progress.IsRunning && !choices.IsEnabled
                && fixture.CheckpointWrites == writes, "Check the chassis in the background before changing the draft.");
            if (change == "depart") ResourcesDisclosureLifecycle(page, "OnDisappearing");
            else if (change is "workspace" or "revision") fixture.Change(change);
            release.TrySetResult();
            await pending.WaitAsync(TimeSpan.FromSeconds(10));
            pending = null;
            await page.JoinPageWorkAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Require(!progress.IsVisible && !progress.IsRunning && choices.IsEnabled
                && fixture.CheckpointWrites == writes + (change == "none" ? 1 : 0)
                && (applying is null || ReferenceEquals(store.Read(applying.WorkspaceId), applying))
                && ReferenceEquals(navigation.CurrentPage, change == "none" ? root : page)
                && fixture.Commits == 0 && fixture.RecoverCalls == 0 && fixture.WorkspaceWrites == 0
                && alerts.Messages.Count == 0,
                $"Only a current chassis selection can update a draft and navigate back ({change}).");
        }
        finally
        {
            release.TrySetResult();
            if (pending is not null) await pending.WaitAsync(TimeSpan.FromSeconds(10));
            ResourcesDisclosureLifecycle(page, "OnDisappearing");
        }
    }

    private static async Task VehicleWorkshopPresenterRecoveryPageAsync()
    {
        using var ui = new AfterRunAuthorityHarness.IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (string change in new[] { "depart", "workspace", "revision", "applying", "none" })
                await CheckChassisSelectionAsync(ui, change);

            foreach (string change in new[] { "depart", "workspace" })
            {
                using var fixture = new VehiclePresenterRecoveryFixture();
                var started = NewSignal();
                var releaseRead = NewSignal();
                int dispatcher = Environment.CurrentManagedThreadId;
                int reader = dispatcher;
                fixture.BeforeRead = () =>
                {
                    reader = Environment.CurrentManagedThreadId;
                    started.TrySetResult();
                    if (reader != dispatcher && !releaseRead.Task.Wait(TimeSpan.FromSeconds(10)))
                        throw new TimeoutException("UI did not respond during vehicle workshop loading.");
                };
                var page = await OpenWorkshopAsync(ui, fixture);
                var body = (VerticalStackLayout)((ScrollView)page.Content!).Content;
                try
                {
                    await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    Require(reader != dispatcher && body.Children.OfType<ActivityIndicator>().Single().IsRunning
                        && !body.Children.OfType<Button>().Any(),
                        "The workshop must return to the dispatcher with progress before the workspace read finishes.");
                    if (change == "depart") ResourcesDisclosureLifecycle(page, "OnDisappearing");
                    else fixture.Change(change);
                    releaseRead.TrySetResult();
                    await page.JoinPageWorkAsync().WaitAsync(TimeSpan.FromSeconds(10));
                    Require(!body.Children.OfType<ActivityIndicator>().Any(progress => progress.IsRunning)
                        && !body.Children.OfType<Button>().Any()
                        && !body.Children.OfType<Border>().Any() && fixture.Mutations == 0
                        && fixture.RefreshCalls == 0 && fixture.ShellSyncs == 0,
                        "A late read cannot offer controls for a departed page or a different runner.");
                }
                finally
                {
                    releaseRead.TrySetResult();
                    if (change != "depart") ResourcesDisclosureLifecycle(page, "OnDisappearing");
                    await page.JoinPageWorkAsync().WaitAsync(TimeSpan.FromSeconds(10));
                }
            }

            foreach (bool dismissBeforeReload in new[] { false, true })
            {
                using var fixture = new VehiclePresenterRecoveryFixture();
                // This fixture supplies the initialized owner/display; startup IO is
                // outside the saved-receipt page lifecycle under test.
                typeof(RunnerSessionCoordinator).GetField("_initialized",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .SetValue(fixture.Coordinator, true);
                var page = new Sr5CareerVehicleWorkshopPage(fixture.Coordinator);
                var root = new ContentPage();
                var navigation = new NavigationPage(root);
                await navigation.PushAsync(page, animated: false);
                var window = new Window(navigation);
                using var alerts = new AfterRunAuthorityHarness.IssuedPageAlerts(page, window);
                await alerts.PreflightAsync();
                alerts.Messages.Clear();
                var release = NewSignal();
                Task? pending = null;
                try
                {
                    await ui.BeginAsyncVoid(() => ResourcesDisclosureLifecycle(page, "OnAppearing"))
                        .WaitAsync(TimeSpan.FromSeconds(10));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    await page.JoinPageWorkAsync().WaitAsync(TimeSpan.FromSeconds(10));
                    var body = (VerticalStackLayout)((ScrollView)page.Content!).Content;
                    var reload = body.Children.OfType<Button>().Single();
            Require(ReferenceEquals(navigation.CurrentPage, page)
                        && reload.AutomationId == "career-vehicle-workshop-refresh-saved" && reload.IsEnabled
                        && !body.Children.OfType<Border>().Any(card => card.AutomationId == "career-vehicle-workshop-receipt")
                        && fixture.RefreshCalls == 0 && fixture.ShellSyncs == 0 && fixture.Mutations == 0,
                        "Visible stale receipt offers only Reload saved runner without charging or refreshing on appearance.");
                    if (!dismissBeforeReload)
                    {
                        var started = NewSignal();
                        fixture.BeforeRefresh = async () => { started.SetResult(); await release.Task; };
                        pending = ui.BeginAsyncVoid(() => ((IButtonController)reload).SendClicked());
                        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        int notifications = 0;
                        fixture.Coordinator.Changed += (_, _) => notifications++;
                        fixture.NotifyPresenterChanged();
                        await Task.Yield();
                        Require(ReferenceEquals(body.Children.OfType<Button>().Single(), reload)
                            && notifications > 0 && fixture.RefreshCalls == 1 && fixture.ShellSyncs == 0,
                            "Presenter notification during reload must retain the active button until its await completes.");
                        release.SetResult();
                        await pending.WaitAsync(TimeSpan.FromSeconds(10));
                        pending = null;
                        await ui.DrainDispatchedAsyncVoidAsync();
                        await page.JoinPageWorkAsync().WaitAsync(TimeSpan.FromSeconds(10));
                        var recovered = fixture.Coordinator.LoadCareerVehicleWorkshop();
                        Require(recovered.IsReady && recovered.HasAppliedReceipt && !recovered.RequiresPresenterRefresh
                            && recovered.Preparation!.AvailableNuyen == 90000
                            && recovered.Checkpoint!.Receipt!.NuyenDelta == -10000
                            && fixture.State.ContentRevision == 8 && fixture.State.SavedRevision == 8
                            && fixture.RefreshCalls == 1 && fixture.ShellSyncs == 1 && fixture.Mutations == 0,
                            "The real reload click recovers the durable receipt and balance without a second charge.");
                        Require(body.Children.OfType<Border>().Count(card =>
                                card.AutomationId == "career-vehicle-workshop-receipt") == 1
                            && body.Children.OfType<Button>().Select(button => button.AutomationId)
                                .SequenceEqual(["career-vehicle-workshop-undo", "career-vehicle-workshop-reopen"])
                            && body.Children.OfType<Button>().All(button => button.IsEnabled)
                            && reload.Parent is null,
                            "Completed reload replaces recovery with the saved receipt and available Undo/reopen controls.");
                    }
                    ResourcesDisclosureLifecycle(page, "OnDisappearing");
                    Require(ReferenceEquals(await navigation.PopAsync(animated: false), page)
                && ReferenceEquals(navigation.CurrentPage, root),
                        "Retained reload must be exercised after the workshop is dismissed from navigation.");
                    var dismissedChildren = body.Children.ToArray();
                    await ui.BeginAsyncVoid(() => ((IButtonController)reload).SendClicked())
                        .WaitAsync(TimeSpan.FromSeconds(10));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(fixture.RefreshCalls == (dismissBeforeReload ? 0 : 1)
                        && fixture.ShellSyncs == (dismissBeforeReload ? 0 : 1) && fixture.Mutations == 0
                        && fixture.State.ContentRevision == (dismissBeforeReload ? 7 : 8)
                        && body.Children.SequenceEqual(dismissedChildren) && alerts.Messages.Count == 0,
                        "A dismissed page's retained reload, including an unused callback, cannot refresh, charge or redraw.");
                }
                finally
                {
                    release.TrySetResult();
                    if (pending is not null) await pending.WaitAsync(TimeSpan.FromSeconds(10));
                    ResourcesDisclosureLifecycle(page, "OnDisappearing");
                }
            }
        });
    }

    private sealed class VehiclePresenterRecoveryFixture : IDisposable,
        ICharacterVehicleWorkshopAuthority, ICharacterSourceDataResolver, ICharacterSourceDataContext,
        ISr5CareerVehicleWorkshopWorkspaceStore, ISr5CareerVehicleWorkshopCheckpointStore
    {
        private readonly CharacterWorkspaceId _workspace = new("965a602783bd413a9dd022b7f5025a70");
        private readonly string _digest = new('a', 64);
        private readonly CharacterVehicleWorkshopCatalog _catalog;
        private readonly CharacterVehicleWorkshopCommitCommand _command;
        private readonly CharacterVehicleWorkshopCommitReceipt _receipt;
        private Sr5CareerVehicleWorkshopCheckpoint? _checkpoint;
        private readonly Microsoft.Maui.Storage.IPreferences _prior = Microsoft.Maui.Storage.Preferences.Default;
        private readonly System.Reflection.MethodInfo _setPreferences = typeof(Microsoft.Maui.Storage.Preferences)
            .GetMethod("SetDefault", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.NonPublic)!;
        private readonly AfterRunAuthorityHarness.ControlledLinkedOwner _owners = new();
        public RunnerSessionCoordinator Coordinator { get; }
        public CharacterOverviewState State { get; private set; }
        public int RefreshCalls { get; private set; }
        public int ShellSyncs { get; private set; }
        public int Mutations { get; private set; }
        public bool FailRefresh { get; set; }
        public bool FailCheckpoint { get; set; }
        public Func<Task>? BeforeRefresh { get; set; }
        public Func<Task>? BeforeShell { get; set; }
        public Action NotifyPresenterChanged { get; }

        public VehiclePresenterRecoveryFixture()
        {
            _setPreferences.Invoke(null, [new AfterRunAuthorityHarness.RuntimePreferences()]);
            var owner = _owners.Capture();
            var creation = NewCreationOverview(_workspace, 7, 7);
            State = creation with { Profile = creation.Profile! with { Created = true },
                Rules = new CharacterRulesSection("SR5", "", "", 0, 0, 0, 0, []),
                DisplayOwnerContext = owner, Session = creation.Session with { OwnerContext = owner } };
            var binding = new CharacterVehicleWorkshopSourceBinding("SR5", "standard",
                CharacterVehicleWorkshopRules.SemanticsVersion, _digest, _digest, _digest, _digest, _digest,
                false, 1, false, 1, true);
            _catalog = new(binding, [], [], [], _digest);
            var selection = Sr5CareerVehicleWorkshopService.EmptySelection;
            _command = new(7, _digest, _digest, _digest, "presenter-recovery", Guid.NewGuid(), DateTimeOffset.UtcNow, selection);
            _receipt = new(8, _digest, 7, _digest, 100000, _digest, _digest,
                CharacterVehicleWorkshopRules.ComputeIdempotencyKeyDigest(_command.IdempotencyKey),
                CharacterVehicleWorkshopRules.ComputeCommandDigest(_command), selection.NewVehicleInstanceId,
                _command.NewExpenseId, -10000, _digest, _digest, true, _digest);
            _checkpoint = new(Sr5CareerVehicleWorkshopSchemas.CheckpointV1, _workspace, 7,
                _digest, _digest, selection, Sr5CareerVehicleWorkshopPhase.Applying, _command, _receipt);
            var presenter = VehicleRecoveryPresenterProxy.Create((method, args) =>
                method == "get_State" ? State : method == "LoadAsync" ? RefreshAsync(args!)
                    : throw new InvalidOperationException("Unexpected recovery presenter call: " + method));
            NotifyPresenterChanged = ((VehicleRecoveryPresenterProxy)(object)presenter).NotifyStateChanged;
            var client = ResourcesDisclosureDependencyProxy.Create<IResourcesDisclosureClient>((method, args) =>
                method == "CaptureOwnerContext" ? _owners.Capture()
                    : throw new InvalidOperationException("Unexpected recovery client call: " + method));
            var shell = ResourcesDisclosureDependencyProxy.Create<Chummer.Presentation.Shell.IShellPresenter>((method, args) =>
            {
                if (method == "get_State") return Chummer.Presentation.Shell.ShellState.Empty with { OwnerContext = _owners.Capture() };
                if (method == "SyncWorkspaceContextAsync") { ShellSyncs++; return BeforeShell?.Invoke() ?? Task.CompletedTask; }
                throw new InvalidOperationException("Unexpected recovery shell call: " + method);
            });
            Coordinator = new(presenter, client, null!, null!, null!, null!, null!, shell,
                ResourcesDisclosureDependencyProxy.Create<Chummer.Presentation.Shell.IShellSurfaceResolver>((method, args) =>
                    method == "Resolve" ? Chummer.Presentation.Shell.ShellSurfaceState.Empty
                        : throw new InvalidOperationException(method)),
                null!, null!, null!, null!, StrictPageProxy.Create<Chummer.Android.Platform.IAndroidAccountLinkService>(), null!, null!,
                careerVehicleWorkshopService: new(this, this, this, this), damageJournalOwnerAccessor: _owners);
        }

        private async Task RefreshAsync(object?[] args)
        {
            Require(Equals(args[0], State.DisplayOwnerContext) && Equals(args[1], _workspace)
                && _owners.ActiveLeases == 0, "Refresh must use the exact owner/workspace outside the store lease.");
            RefreshCalls++;
            if (BeforeRefresh is { } before) await before();
            if (FailRefresh) throw new InvalidOperationException("Simulated presenter failure.");
            if (!State.IsDirty) SetRevision(8, 8);
        }
        private void SetRevision(long content, long saved)
            => State = State with { Session = State.Session with { OpenWorkspaces = State.Session.OpenWorkspaces
                .Select(workspace => workspace.Id == State.WorkspaceId
                    ? workspace with { ContentRevision = content, SavedRevision = saved } : workspace).ToArray() } };
        public void Change(string change)
        {
            switch (change)
            {
                case "owner": _owners.Set(new("other-owner")); break;
                case "owner-aba":
                    _owners.Set(new("other-owner")); _owners.Set(Chummer.Contracts.Owners.OwnerScope.LocalSingleUser); break;
                case "workspace": State = State with { WorkspaceId = new("other-runner") }; break;
                case "workspace-aba":
                    State = State with { WorkspaceId = new("other-runner") };
                    Coordinator.CaptureAfterRunRewardBinding(Guid.NewGuid());
                    State = State with { WorkspaceId = _workspace }; break;
                case "dirty": SetRevision(9, 7); break;
                case "revision": SetRevision(9, 9); break;
                case "receipt": _checkpoint = _checkpoint! with { Receipt = _receipt with { NuyenDelta = -1 } }; break;
            }
        }
        public ICharacterSourceDataContext? TryCreateContext(string xml) => this;
        public bool TryResolveVehicleWorkshopCatalog(out CharacterVehicleWorkshopCatalog catalog) { catalog = _catalog; return true; }
        public bool TryResolveCyberwareGradeDeviceRating(string gradeName, string improvementSource, out int deviceRating)
            => throw new InvalidOperationException("Workshop receipt recovery must not reprice cyberware.");
        public bool TryResolveVehicleModBonuses(string sourceId, string name, out CharacterVehicleModSourceBonuses bonuses)
            => throw new InvalidOperationException("Workshop receipt recovery must not resolve new modification bonuses.");
        public CharacterVehicleWorkshopPreparation Prepare(string xml, long revision, CharacterVehicleWorkshopCatalog catalog)
            => new(true, [], revision, _digest, 90000, catalog.Binding, _digest, [], [], [], []);
        public CharacterVehicleWorkshopQuote Quote(CharacterVehicleWorkshopPreparation preparation, CharacterVehicleWorkshopSelection selection)
            => CharacterVehicleWorkshopRules.Quote(preparation, selection);
        public CharacterVehicleWorkshopCommitResult Recover(string xml, long revision, CharacterVehicleWorkshopCatalog catalog,
            CharacterVehicleWorkshopCommitCommand command)
            => new(CharacterVehicleWorkshopCommitStatus.Recovered, "", 7, 8, _digest, _digest, xml,
                command.Selection.NewVehicleInstanceId, command.NewExpenseId, -10000, _receipt);
        public CharacterVehicleWorkshopCommitResult Commit(string xml, long revision, CharacterVehicleWorkshopCatalog catalog,
            CharacterVehicleWorkshopCommitCommand command) { Mutations++; throw new InvalidOperationException("Recovery attempted Commit."); }
        public CharacterVehicleWorkshopCommitResult Undo(string xml, long revision, CharacterVehicleWorkshopCatalog catalog,
            CharacterVehicleWorkshopUndoCommand command) { Mutations++; throw new InvalidOperationException("Recovery attempted Undo."); }
        public Action? BeforeRead { get; set; }
        public Sr5CareerVehicleWorkshopWorkspaceSnapshot? Read(CharacterWorkspaceId id)
        {
            BeforeRead?.Invoke();
            return id == _workspace ? new(id, 8, 8, new WorkspaceDocument("<character/>", RulesetDefaults.Sr5)) : null;
        }
        public Sr5CareerVehicleWorkshopWorkspaceWriteResult ReplaceAndCheckpoint(Sr5CareerVehicleWorkshopWorkspaceSnapshot expected, string xml)
        { Mutations++; throw new InvalidOperationException("Recovery attempted a workspace write."); }
        Sr5CareerVehicleWorkshopCheckpoint? ISr5CareerVehicleWorkshopCheckpointStore.Read(CharacterWorkspaceId id) => _checkpoint;
        public void Write(Sr5CareerVehicleWorkshopCheckpoint checkpoint)
        {
            if (FailCheckpoint) throw new InvalidOperationException("Simulated persistent checkpoint failure.");
            _checkpoint = checkpoint;
        }
        public void Clear(CharacterWorkspaceId id) => throw new InvalidOperationException("Recovery cleared its receipt.");
        public void Dispose() { Coordinator.Dispose(); _setPreferences.Invoke(null, [_prior]); }
    }

    private static Task CareerCommerceNavigationDoesNotLoadAuthoritiesAsync()
    {
        var workspaceId = new CharacterWorkspaceId("career-commerce-navigation");
        CharacterOverviewState creation = NewCreationOverview(workspaceId, 7, 7);
        CharacterOverviewState ready = creation with
        {
            Profile = creation.Profile! with { Created = true },
            Rules = new CharacterRulesSection("SR5", "", "", 0, 0, 0, 0, [])
        };
        foreach (int registered in new[] { 0, 1, 2, 4, 7 })
        {
            CharacterOverviewState state = ready;
            using var coordinator = new RunnerSessionCoordinator(
                StrictPageProxy.Create<ICharacterOverviewPresenter>(() => state),
                null!, null!, null!, null!, null!, null!,
                StrictPageProxy.Create<Chummer.Presentation.Shell.IShellPresenter>(),
                null!, null!, null!, null!, null!,
                StrictPageProxy.Create<Chummer.Android.Platform.IAndroidAccountLinkService>(), null!, null!,
                // Real services with deliberately unavailable IO dependencies:
                // drawing either menu must never invoke their Load methods.
                careerCyberwarePurchaseService: (registered & 1) != 0
                    ? new Sr5CareerCyberwarePurchaseService(null!, null!, null!) : null,
                careerCustomDrugRecipeService: (registered & 2) != 0
                    ? new Sr5CareerCustomDrugRecipeService(null!, null!, null!) : null,
                careerVehicleWorkshopService: (registered & 4) != 0
                    ? new Sr5CareerVehicleWorkshopService(null!, null!, null!, null!) : null);

            Require(coordinator.CanEnterCareerCommerce == (registered != 0),
                "The parent menu must include vehicle-only installations, not just Cyberware/drugs.");
            var page = new Sr5CareerCommerceHubPage(coordinator);
            var refresh = typeof(Sr5CareerCommerceHubPage).GetMethod("Refresh",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            for (int redraw = 0; redraw < 3; redraw++)
            {
                refresh.Invoke(page, null);
                var body = (VerticalStackLayout)((ScrollView)page.Content!).Content;
                Button[] buttons = body.Children.OfType<Border>()
                    .Where(card => card.Content is Grid)
                    .SelectMany(card => ((Grid)card.Content!).Children.OfType<Button>()).ToArray();
                foreach ((string id, int mask) in new[]
                {
                    ("sr5-career-purchase-cyberware", 1),
                    ("sr5-career-custom-drug-recipe", 2),
                    ("sr5-career-vehicle-workshop", 4)
                })
                    Require(buttons.Single(button => button.AutomationId == id).IsEnabled
                        == ((registered & mask) != 0), "Only installed commerce lanes should be navigable.");
            }

            foreach (CharacterOverviewState blocked in new[]
            {
                ready with { WorkspaceId = null },
                ready with { Profile = creation.Profile },
                ready with { Rules = ready.Rules! with { GameEdition = "SR6" } },
                ready with { IsBusy = true },
                ready with { Error = "workspace unavailable" },
                NewCreationOverview(workspaceId, 8, 7) with { Profile = ready.Profile, Rules = ready.Rules },
                NewCreationOverview(workspaceId, 0, 0) with { Profile = ready.Profile, Rules = ready.Rules }
            })
            {
                state = blocked;
                Require(!coordinator.CanEnterCareerCommerce
                    && !coordinator.CanEnterCareerCyberwarePurchase
                    && !coordinator.CanEnterCareerCustomDrugRecipe
                    && !coordinator.CanEnterCareerVehicleWorkshop,
                    "Missing, unsaved, non-Career, wrong-edition, busy or invalid states must block navigation.");
                refresh.Invoke(page, null);
            }
        }
        return Task.CompletedTask;
    }

    private static async Task ResourcesTechnicalDisclosureIsReadOnlyAndLocalizedAsync()
    {
        using var ui = new AfterRunAuthorityHarness.IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousCulture = System.Globalization.CultureInfo.CurrentUICulture;
            try
            {
                foreach ((string locale, string show, string hide) in new[]
                {
                    ("en-GB", "Show technical details", "Hide technical details"),
                    ("de-AT", "Technische Details anzeigen", "Technische Details ausblenden"),
                    ("es-MX", "Mostrar detalles técnicos", "Ocultar detalles técnicos")
                })
                foreach (bool blocked in new[] { false, true })
                foreach (bool cached in new[] { false, true })
                {
                    System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(locale);
                    ResourcesFixture fixture = NewResourcesFixture();
                    var state = blocked ? fixture.State with { CanEdit = false } : fixture.State;
                    var resources = new DisclosureResourcesPresenter(fixture.Load with { State = state })
                    {
                        UiThreadId = Environment.CurrentManagedThreadId
                    };
                    using var host = new ResourcesDisclosureHost(fixture.Overview);
                    var coordinator = host.Coordinator;
                    var page = new CreationResourcesPage(coordinator, resources, host.Overview, null, cached ? state : null);
                    var window = new Window(new NavigationPage(page));
                    using var alerts = new AfterRunAuthorityHarness.IssuedPageAlerts(page, window);
                    await alerts.PreflightAsync();
                    alerts.Messages.Clear();
                    try
                    {
                        // Join NativePageBase's actual async-void appearance, including the
                        // Resources background authority read and its final current-owner render.
                        await ui.BeginAsyncVoid(() => ResourcesDisclosureLifecycle(page, "OnAppearing"))
                            .WaitAsync(TimeSpan.FromSeconds(30));
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(alerts.Messages.Count == 0,
                            $"{locale}/{blocked}/{cached}: Resources appearance reported an error.");
                        host.RequireInitialized();
                        Require(coordinator.IsCreationCatalogDisplayCurrent(host.Display),
                            "Resources fixture did not admit the original owner/display through the coordinator.");
                        int initialLoads = cached && !blocked ? 0 : 1;
                        Require(resources.Loads == initialLoads,
                            "Resources appearance did not use exactly its cached authority or one background load.");
                        var refresh = typeof(CreationResourcesPage).GetMethod("Refresh",
                            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                        var body = (VerticalStackLayout)((ScrollView)page.Content!).Content;
                        var toggle = body.Children.OfType<Button>().Single(button =>
                            button.AutomationId == "creation-resources-technical-details-toggle");
                        int toggleIndex = body.Children.IndexOf(toggle);
                        var details = (VerticalStackLayout)body.Children[toggleIndex + 1];
                        Require(toggle.Text == show && !details.IsVisible,
                            $"{locale}: Resources diagnostics were not initially collapsed.");
                        Require(body.Children.IndexOf(body.Children.Single(item =>
                            item is Border { AutomationId: "creation-resources-budget" })) < toggleIndex,
                            "Technical data displaced the useful budget.");
                        if (blocked)
                            Require(body.Children.IndexOf(body.Children.Single(item =>
                                item is Border { AutomationId: "creation-resources-blockers" })) < toggleIndex,
                                "Blocked Resources did not retain blockers before diagnostic access.");
                        ((IButtonController)toggle).SendClicked();
                        Require(details.IsVisible && toggle.Text == hide,
                            $"{locale}: Actual disclosure click did not reveal diagnostics.");
                        var expected = new Dictionary<string, string>
                        {
                            ["creation-resources-binding-content-revision"] = "8",
                            ["creation-resources-binding-saved-revision"] = "8",
                            ["creation-resources-binding-snapshot-digest"] = state.SnapshotDigest,
                            ["creation-resources-binding-raw-character-xml-digest"] = state.Binding.RawCharacterXmlDigest,
                            ["creation-resources-binding-auxiliary-state-digest"] = state.Binding.AuxiliaryStateDigest,
                            ["creation-resources-binding-prerequisite-draft-digest"] = state.Binding.PrerequisiteDraftDigest,
                            ["creation-resources-budget-priority-nuyen"] = "50000",
                            ["creation-resources-budget-karma-investment"] = "0",
                            ["creation-resources-budget-total-starting-nuyen"] = "50000"
                        };
                        if (!blocked)
                        {
                            expected["creation-resources-authority-digest"] = state.Binding.AuthorityDigest;
                            expected["creation-resources-source-digest"] = state.Binding.SourceDigest;
                            expected["creation-resources-rules-digest"] = state.Binding.RulesDigest;
                            expected["creation-resources-runtime-digest"] = state.Binding.RuntimeDigest;
                        }
                        void AssertExactDetails()
                        {
                            Label[] labels = details.Children.OfType<VerticalStackLayout>()
                                .SelectMany(row => row.Children.OfType<Label>())
                                .Where(label => !string.IsNullOrEmpty(label.AutomationId)).ToArray();
                            Require(labels.Length == expected.Count, "Resources duplicated or omitted diagnostic values.");
                            foreach ((string id, string value) in expected)
                            {
                                Label label = labels.Single(candidate => candidate.AutomationId == id);
                                Require(label.Text == value && label.LineBreakMode == LineBreakMode.CharacterWrap,
                                    $"Resources {id} lost its full text or character wrapping.");
                            }
                            Button[] options = body.Children.OfType<VerticalStackLayout>()
                                .SelectMany(layout => layout.Children.OfType<Border>())
                                .Select(border => border.Content).OfType<Grid>()
                                .SelectMany(grid => grid.Children.OfType<Button>())
                                .Where(button => button.AutomationId?.StartsWith(
                                    "creation-resources-option-", StringComparison.Ordinal) == true).ToArray();
                            Require(options.Length == (blocked ? 0 : 1),
                                "Resources disclosure hid an available option or exposed a blocked conversion.");
                            if (!blocked)
                                Require(options[0].AutomationId == "creation-resources-option-karma-0" && options[0].IsEnabled,
                                    "Resources disclosure changed the exact available conversion option.");
                        }
                        AssertExactDetails();
                        ((IButtonController)toggle).SendClicked();
                        Require(!details.IsVisible && toggle.Text == show,
                            $"{locale}: Second read-only click did not collapse diagnostics.");
                        Require(resources.Loads == initialLoads,
                            "Disclosure clicks reloaded Core or ignored the exact cached authority.");
                        refresh.Invoke(page, null);
                        Require(body.Children.OfType<Button>().Count(button =>
                            button.AutomationId == "creation-resources-technical-details-toggle") == 1,
                            "Repeated Resources refresh duplicated its disclosure control.");
                        AssertExactDetails();
                        Require(!details.IsVisible, "Repeated Resources refresh did not collapse diagnostics.");
                        var currentToggle = body.Children.OfType<Button>().Single(button =>
                            button.AutomationId == "creation-resources-technical-details-toggle");
                        Require(!ReferenceEquals(toggle, currentToggle) && toggle.Parent is null,
                            "Repeated Resources refresh did not detach the old disclosure control.");
                        ((IButtonController)toggle).SendClicked();
                        Require(!details.IsVisible && currentToggle.Text == show,
                            "A departed Resources control changed the replacement disclosure state.");
                        ((IButtonController)currentToggle).SendClicked();
                        Require(details.IsVisible && currentToggle.Text == hide,
                            "Rejecting the departed control disabled the current disclosure.");
                        Require(resources.Loads == initialLoads && alerts.Messages.Count == 0,
                            "Resources refresh or detached/current disclosure clicks performed an extra load or failed.");
                        Require(ReferenceEquals(coordinator.State, host.Display),
                            "Read-only disclosure replaced the original overview.");
                    }
                    finally
                    {
                        ResourcesDisclosureLifecycle(page, "OnDisappearing");
                    }
                }
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentUICulture = previousCulture;
            }
        });
    }

    private static void ResourcesDisclosureLifecycle(NativePageBase page, string method)
        => typeof(NativePageBase).GetMethod(method,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.DeclaredOnly,
            binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(page, null);

    private sealed class DisclosureResourcesPresenter(CharacterCreationResourcesInteractionLoadResult load)
        : ICharacterCreationResourcesInteractionPresenter
    {
        private int _loads;
        public int Loads => Volatile.Read(ref _loads);
        public int UiThreadId { get; init; }
        public CharacterCreationResourcesInteractionLoadResult Load(CharacterOverviewState overview)
        {
            Require(Environment.CurrentManagedThreadId != UiThreadId,
                "Resources authority was loaded on the managed UI thread.");
            Interlocked.Increment(ref _loads);
            return load;
        }
        public CharacterCreationResourcesInteractionPrepareResult Prepare(CharacterOverviewState overview, string optionId)
            => throw new InvalidOperationException("Read-only disclosure attempted to prepare a mutation.");
        public CharacterCreationResourcesInteractionConfirmResult Confirm(CharacterOverviewState overview,
            CharacterCreationResourcesConfirmation confirmation)
            => throw new InvalidOperationException("Read-only disclosure attempted to confirm a mutation.");
        public CharacterCreationResourcesInteractionReceiptLookupResult LookupReceipt(CharacterOverviewState overview,
            string idempotencyKey)
            => throw new InvalidOperationException("Read-only disclosure attempted to recover a mutation.");
    }

    // Controlled outer presenter/account inputs; the coordinator initializes
    // normally and the real page owns all authority/loading/appearance state.
    private sealed class ResourcesDisclosureHost : IDisposable
    {
        private readonly string _directory = Directory.CreateTempSubdirectory("resources-disclosure-").FullName;
        private readonly Microsoft.Maui.Storage.IPreferences _priorPreferences = Microsoft.Maui.Storage.Preferences.Default;
        private readonly System.Reflection.MethodInfo _setPreferences = typeof(Microsoft.Maui.Storage.Preferences)
            .GetMethod("SetDefault", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Static)!;
        private int _overviewInitializations;
        private int _shellInitializations;
        private int _shellSynchronizations;
        public CharacterOverviewState Display { get; }
        public ICharacterOverviewPresenter Overview { get; }
        public RunnerSessionCoordinator Coordinator { get; }

        public ResourcesDisclosureHost(CharacterOverviewState original)
        {
            var owner = new Chummer.Application.Owners.OwnerContextStamp(
                new Chummer.Contracts.Owners.OwnerScope("resources-disclosure"), "controlled-disclosure-host", 1);
            Display = original with
            {
                DisplayOwnerContext = owner,
                Session = original.Session with { OwnerContext = owner }
            };
            var shellState = Chummer.Presentation.Shell.ShellState.Empty with
            {
                OwnerContext = owner,
                ActiveWorkspaceId = Display.WorkspaceId
            };
            Overview = ResourcesDisclosureDependencyProxy.Create<ICharacterOverviewPresenter>((method, args) =>
            {
                if (method == "get_State") return Display;
                if (method == "InitializeAsync") { _overviewInitializations++; return Task.CompletedTask; }
                throw new InvalidOperationException("Unexpected Resources overview call: " + method);
            });
            var shell = ResourcesDisclosureDependencyProxy.Create<Chummer.Presentation.Shell.IShellPresenter>((method, args) =>
            {
                if (method == "get_State") return shellState;
                if (method == "InitializeAsync") { _shellInitializations++; return Task.CompletedTask; }
                if (method == "SyncWorkspaceContextAsync")
                {
                    Require(args is { Length: 3 } && Equals(args[0], owner) && Equals(args[1], Display.WorkspaceId),
                        "Resources initialization lost the exact owner/workspace shell binding.");
                    _shellSynchronizations++;
                    return Task.CompletedTask;
                }
                throw new InvalidOperationException("Unexpected Resources shell call: " + method);
            });
            var client = ResourcesDisclosureDependencyProxy.Create<IResourcesDisclosureClient>((method, args) =>
                method == "CaptureOwnerContext" ? owner
                    : throw new InvalidOperationException("Read-only Resources fixture called the client: " + method));
            var account = ResourcesDisclosureDependencyProxy.Create<Chummer.Android.Platform.IAndroidAccountLinkService>((method, args) =>
                method == "InitializeAsync" ? Task.CompletedTask
                    : throw new InvalidOperationException("Unexpected Resources account call: " + method));
            _setPreferences.Invoke(null, [new AfterRunAuthorityHarness.RuntimePreferences()]);
            try
            {
                Coordinator = new RunnerSessionCoordinator(Overview, client,
                    null!, null!, null!, null!, null!, shell,
                    ResourcesDisclosureDependencyProxy.Create<Chummer.Presentation.Shell.IShellSurfaceResolver>((method, args) =>
                        method == "Resolve" ? Chummer.Presentation.Shell.ShellSurfaceState.Empty
                            : throw new InvalidOperationException("Unexpected Resources surface call: " + method)),
                    new Chummer.Presentation.Shell.DefaultCommandAvailabilityEvaluator(),
                    null!, null!, null!, account,
                    new CharacterRosterFavoritePresenter(new FileCharacterRosterFavoriteStore(_directory)),
                    new ApplicationDeleteConfirmationPresenter(new FileApplicationDeleteConfirmationStore(_directory, new Version(0, 1))));
            }
            catch
            {
                _setPreferences.Invoke(null, [_priorPreferences]);
                Directory.Delete(_directory, recursive: true);
                throw;
            }
        }

        public void RequireInitialized()
            => Require(_overviewInitializations == 1 && _shellInitializations == 1 && _shellSynchronizations == 1,
                "Resources appearance did not initialize and synchronize its actual coordinator exactly once.");

        public void Dispose()
        {
            Coordinator.Dispose();
            _setPreferences.Invoke(null, [_priorPreferences]);
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static ResourcesFixture NewResourcesFixture()
    {
        var workspaceId = new CharacterWorkspaceId("resources-authority-runner");
        const long revision = 8;
        string contentDigest = CanonicalDigest('1');
        string auxiliaryDigest = new string('2', 64);
        string prerequisiteDigest = CanonicalDigest('3');
        string sourceDigest = CanonicalDigest('4');
        string profileDigest = CanonicalDigest('5');
        string rulesDigest = CanonicalDigest('6');
        string runtimeDigest = CanonicalDigest('7');

        var priority = new CharacterCreationResourcePriorityOption(
            "11111111-1111-1111-1111-111111111111",
            "D",
            50_000m,
            CanonicalDigest('8'),
            [CharacterCreationResourcesSourceAnchors.PriorityCatalog],
            string.Empty);
        priority = priority with
        {
            OptionDigest = CharacterCreationResourcesRules.ComputePriorityOptionDigest(priority)
        };
        var authority = new CharacterCreationResourcesAuthority(
            CharacterCreationResourcesSchemas.AuthorityV1,
            RulesetDefaults.Sr5,
            "standard",
            CharacterCreationBuildMethods.Priority,
            2_000m,
            10,
            5_000m,
            12,
            UnrestrictedNuyen: false,
            [priority],
            CharacterCreationResourcesSourceAnchors.All,
            [],
            IsAuthoritative: true,
            sourceDigest,
            profileDigest,
            rulesDigest,
            runtimeDigest,
            string.Empty);
        authority = authority with
        {
            AuthorityDigest = CharacterCreationResourcesRules.ComputeAuthorityDigest(authority)
        };
        var option = new CharacterCreationResourceAllocationOption(
            "karma:0",
            KarmaInvestment: 0,
            NuyenFromKarma: 0m,
            TotalStartingNuyen: 50_000m,
            IsEnabled: true,
            [],
            [CharacterCreationResourcesSourceAnchors.Step],
            string.Empty);
        option = option with
        {
            OptionDigest = CharacterCreationResourcesRules.ComputeAllocationOptionDigest(option)
        };
        var budget = new CharacterCreationResourcesBudget(
            PriorityNuyen: 50_000m,
            KarmaInvestment: 0,
            NuyenFromKarma: 0m,
            TotalStartingNuyen: 50_000m,
            KnownPurchaseCost: 0m,
            RemainingNuyen: 50_000m,
            Overspend: 0m,
            CarryoverLimit: 5_000m,
            CarryoverExcess: 45_000m,
            IsExact: true,
            [],
            [CharacterCreationResourcesSourceAnchors.Step]);
        var binding = new CharacterCreationResourcesBinding(
            workspaceId,
            WorkspaceRevision: revision,
            ContentRevision: revision,
            SavedRevision: revision,
            contentDigest,
            auxiliaryDigest,
            PrerequisiteDraftRevision: 1,
            prerequisiteDigest,
            authority.AuthorityDigest,
            sourceDigest,
            rulesDigest,
            runtimeDigest);
        var state = new CharacterCreationResourcesInteractionState(
            binding,
            authority,
            PrerequisiteDraft: null,
            PendingDraft: null,
            [option],
            budget,
            [],
            CanEdit: true,
            CanonicalDigest('9'));
        CharacterOverviewState overview = NewCreationOverview(workspaceId, revision, revision) with
        {
            CreationWizard = new CharacterCreationWizardSnapshot(
                CharacterCreationWizardSchemas.SnapshotV1,
                workspaceId.Value,
                WorkspaceRevision: revision,
                contentDigest,
                SourceDigest: CanonicalDigest('f'),
                RulesetDefaults.Sr5,
                RuntimeFingerprint: string.Empty,
                CharacterCreationBuildMethods.Priority,
                CharacterCreated: false,
                CharacterCreationWizardStepIds.Resources,
                [ConservativeStage(CharacterCreationWizardStepIds.Resources)],
                [],
                new Dictionary<string, IReadOnlyList<CharacterCreationLegalOption>>(),
                [],
                [],
                CanFinalize: false,
                CanonicalDigest('a'))
        };
        return new ResourcesFixture(
            state,
            overview,
            new CharacterCreationResourcesInteractionLoadResult(
                CharacterCreationResourcesOutcomes.Available,
                state,
                []));
    }

    internal static CharacterOverviewState NewCreationOverview(
        CharacterWorkspaceId workspaceId,
        long contentRevision,
        long savedRevision)
    {
        OpenWorkspaceState openWorkspace = new(
            workspaceId,
            "Attributes Runner",
            "Authority Probe",
            DateTimeOffset.UtcNow,
            RulesetDefaults.Sr5,
            contentRevision,
            savedRevision);
        return CharacterOverviewState.Empty with
        {
            WorkspaceId = workspaceId,
            OpenWorkspaces = [openWorkspace],
            Session = new WorkspaceSessionState(workspaceId, [openWorkspace], [workspaceId]),
            Profile = new CharacterProfileSection(
                "Attributes Runner",
                "Authority Probe",
                string.Empty,
                "Human",
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                "5.225.0",
                "5.225.0",
                CharacterCreationBuildMethods.Priority,
                string.Empty,
                Created: false,
                Adept: false,
                Magician: false,
                Technomancer: false,
                AI: false,
                MainMugshotIndex: 0,
                MugshotCount: 0)
        };
    }

    private static string CanonicalDigest(char value)
        => $"sha256:{new string(value, 64)}";

    private sealed record SkillsFixture(
        CharacterCreationSkillsState State,
        CharacterOverviewState Overview,
        CharacterCreationSkillsPreview Preview,
        IReadOnlyList<CharacterCreationSkillAllocation> Allocations,
        CharacterCreationSkillCatalogEntry ActiveSource,
        CharacterCreationSkillCatalogEntry LanguageSource,
        CharacterCreationSkillSpecializationOption Specialization);

    private sealed record AttributesFixture(
        CharacterCreationAttributesState State,
        CharacterOverviewState Overview,
        CharacterCreationAttributesPreview Preview,
        IReadOnlyList<CharacterCreationAttributeAllocation> Allocations);

    private sealed record ResourcesFixture(
        CharacterCreationResourcesInteractionState State,
        CharacterOverviewState Overview,
        CharacterCreationResourcesInteractionLoadResult Load);

    private static async Task QueuedOlderUnfocusedCannotOverwriteActionInputAsync()
    {
        NativeDialogInteractionGate gate = new();
        long generation = gate.BeginRender();
        TaskCompletionSource blockerEntered = NewSignal();
        TaskCompletionSource releaseBlocker = NewSignal();
        TaskCompletionSource actionEntered = NewSignal();
        TaskCompletionSource releaseAction = NewSignal();
        List<string> sequence = [];
        string presenterValue = "presenter";
        string currentControlValue = "typed-current";
        int actionCount = 0;
        int failureCount = 0;

        Task blocker = gate.RunFieldUpdateAsync(generation, async () =>
        {
            sequence.Add("blocker");
            blockerEntered.SetResult();
            await releaseBlocker.Task;
        });
        await blockerEntered.Task;

        Task olderUnfocused = gate.RunFieldUpdateAsync(generation, () =>
        {
            presenterValue = "typed-older-capture";
            sequence.Add("older-unfocused");
            return Task.CompletedTask;
        });
        Require(gate.TryClaimAction(), "The first action claim must succeed.");
        Task action = gate.RunClaimedActionAsync(
            async () =>
            {
                sequence.Add("flush");
                Require(
                    presenterValue == "typed-older-capture",
                    "A field update queued before the tap must run before the flush.");
                presenterValue = currentControlValue;
                actionCount++;
                actionEntered.SetResult();
                await releaseAction.Task;
                gate.BeginRender();
            },
            _ =>
            {
                failureCount++;
                return Task.CompletedTask;
            });

        releaseBlocker.SetResult();
        await actionEntered.Task;
        Task staleAfterAction = gate.RunFieldUpdateAsync(generation, () =>
        {
            presenterValue = "stale-overwrite";
            sequence.Add("stale-after-action");
            return Task.CompletedTask;
        });
        releaseAction.SetResult();
        await Task.WhenAll(blocker, olderUnfocused, action, staleAfterAction);

        Require(actionCount == 1, "The action must execute exactly once.");
        Require(failureCount == 0, "The valid action must not use the failure path.");
        Require(
            presenterValue == currentControlValue,
            "The action-bound flush must win with the exact current control value.");
        Require(!sequence.Contains("stale-after-action"), "The old generation must be ignored after the action.");
        Require(
            sequence.IndexOf("older-unfocused") < sequence.IndexOf("flush"),
            "Invocation order must be preserved at the action boundary.");
    }

    private static Task StaleGenerationAndSameIdShapeChangesFailClosedAsync()
    {
        NativeDialogInteractionGate gate = new();
        long firstGeneration = gate.BeginRender();
        NativeDialogFieldBinding binding = NewBinding(firstGeneration);
        Require(Matches(binding, firstGeneration), "The exact rendered shape must match.");

        long secondGeneration = gate.BeginRender();
        Require(
            !Matches(binding, secondGeneration),
            "A same-dialog, same-field binding from an older render must fail closed.");

        NativeDialogFieldBinding current = NewBinding(secondGeneration);
        Require(
            !current.Matches(
                secondGeneration,
                "dialog",
                "field",
                "Alias",
                "Enter alias",
                "text",
                true,
                false,
                "full",
                "default",
                ""),
            "An Entry-to-Editor shape change must fail closed even when the input type is unchanged.");
        Require(
            !current.Matches(
                secondGeneration,
                "dialog",
                "field",
                "Alias",
                "Enter alias",
                "text",
                false,
                false,
                "hidden",
                "default",
                ""),
            "A layout change must fail closed.");
        Require(
            !current.Matches(
                secondGeneration,
                "dialog",
                "field",
                "Alias",
                "Enter alias",
                "text",
                false,
                false,
                "full",
                "detail",
                ""),
            "A visual-kind change must fail closed.");
        return Task.CompletedTask;
    }

    private static Task ReadOnlyTransitionFailsClosedAsync()
    {
        NativeDialogInteractionGate gate = new();
        long generation = gate.BeginRender();
        NativeDialogFieldBinding binding = NewBinding(generation);
        Require(
            !binding.Matches(
                generation,
                "dialog",
                "field",
                "Alias",
                "Enter alias",
                "text",
                false,
                true,
                "full",
                "default",
                ""),
            "An editable field that becomes read-only must fail closed.");
        return Task.CompletedTask;
    }

    private static async Task DoubleTapExecutesExactlyOnceAsync()
    {
        NativeDialogInteractionGate gate = new();
        gate.BeginRender();
        Require(gate.TryClaimAction(), "The first tap must claim the action.");
        Require(!gate.TryClaimAction(), "A second tap must not claim an in-flight action.");
        int actionCount = 0;
        int failureCount = 0;
        await gate.RunClaimedActionAsync(
            () =>
            {
                actionCount++;
                gate.BeginRender();
                return Task.CompletedTask;
            },
            _ =>
            {
                failureCount++;
                return Task.CompletedTask;
            });
        Require(actionCount == 1, "A double tap must execute one action.");
        Require(failureCount == 0, "The double-tap guard must not report a failure.");
    }

    private static async Task CloseWaitsForClaimedActionAsync()
    {
        NativeDialogInteractionGate gate = new();
        gate.BeginRender();
        Require(gate.TryClaimAction(), "The action claim must succeed before the close race.");
        TaskCompletionSource actionEntered = NewSignal();
        TaskCompletionSource releaseAction = NewSignal();
        List<string> sequence = [];

        Task action = gate.RunClaimedActionAsync(
            async () =>
            {
                sequence.Add("action-start");
                actionEntered.SetResult();
                await releaseAction.Task;
                sequence.Add("action-end");
            },
            _ => Task.CompletedTask);
        await actionEntered.Task;

        Task close = gate.RunCloseAsync(() =>
        {
            sequence.Add("close");
            return Task.CompletedTask;
        });
        await Task.Yield();
        Require(!close.IsCompleted, "Close must wait for the claimed action.");
        Require(!gate.TryClaimAction(), "A close request must reject any further action claim.");

        releaseAction.SetResult();
        await Task.WhenAll(action, close);
        Require(
            sequence.SequenceEqual(["action-start", "action-end", "close"]),
            "Close must run after the action without interleaving.");
        Require(gate.IsClosed, "The serialized close must permanently close the interaction gate.");
    }

    private static async Task FailureRerendersBeforeQueueAdvancesAsync()
    {
        NativeDialogInteractionGate gate = new();
        long failedGeneration = gate.BeginRender();
        Require(gate.TryClaimAction(), "The failing action claim must succeed.");
        int executeCount = 0;
        int failureCount = 0;
        int staleMutationCount = 0;
        List<string> sequence = [];

        Task action = gate.RunClaimedActionAsync(
            () =>
            {
                sequence.Add("flush-invalid");
                throw new InvalidOperationException("invalid value");
            },
            _ =>
            {
                failureCount++;
                sequence.Add("rerender");
                gate.BeginRender();
                return Task.CompletedTask;
            });
        Task stale = gate.RunFieldUpdateAsync(failedGeneration, () =>
        {
            staleMutationCount++;
            return Task.CompletedTask;
        });
        await Task.WhenAll(action, stale);

        Require(executeCount == 0, "An invalid flush must not execute the action.");
        Require(failureCount == 1, "The invalid flush must invoke one failure rerender.");
        Require(staleMutationCount == 0, "The rerender must invalidate callbacks queued behind the failure.");
        Require(sequence.SequenceEqual(["flush-invalid", "rerender"]), "Rerender must occur inside the action boundary.");
    }

    private static NativeDialogFieldBinding NewBinding(long generation)
        => new(
            generation,
            "dialog",
            "field",
            "Alias",
            "Enter alias",
            "text",
            false,
            false,
            "full",
            "default",
            "");

    private static bool Matches(NativeDialogFieldBinding binding, long generation)
        => binding.Matches(
            generation,
            "dialog",
            "field",
            "Alias",
            "Enter alias",
            "text",
            false,
            false,
            "full",
            "default",
            "");

    private static TaskCompletionSource NewSignal()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class FakePlayReviewClock : IPlayReviewClock
    {
        public DateTimeOffset UtcNow { get; set; }

        public long MonotonicMilliseconds { get; set; }
    }

    private sealed class FakePlayReviewStateStore : IPlayReviewStateStore
    {
        public FakePlayReviewStateStore(PlayReviewState state)
        {
            State = state;
        }

        public PlayReviewState State { get; private set; }

        public PlayReviewState Load() => State;

        public void Save(PlayReviewState state) => State = state;
    }

    private sealed class FakePlayReviewLauncher : IPlayReviewLauncher
    {
        public PlayReviewInstallContext InstallContext { get; init; } = new(
            PlayReviewPolicy.CanonicalApplicationId,
            PlayReviewPolicy.GooglePlayInstallerPackage,
            "test-install",
            IsReleaseBuild: true);

        public bool IsRuntimeAvailable { get; init; }

        public bool ThrowOnRequest { get; init; }

        public int RequestCount { get; private set; }

        public Task RequestReviewAsync(CancellationToken cancellationToken = default)
        {
            RequestCount++;
            return ThrowOnRequest
                ? Task.FromException(new InvalidOperationException("simulated Play failure"))
                : Task.CompletedTask;
        }

        public Task OpenStoreListingAsync(CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}

// DispatchProxy requires a public base/interface. Only outer fixture inputs are
// adapted here; unexpected calls (including all workspace mutations) fail closed.
public interface IResourcesDisclosureClient : Chummer.Presentation.IChummerClient,
    Chummer.Presentation.IOwnerBoundWorkspaceMutationClient, Chummer.Presentation.Shell.IOwnerBoundShellStateClient { }

public interface IVehicleRecoveryPresenter : ICharacterOverviewPresenter,
    IOwnerBoundWorkspaceRefreshPresenter { }

public class VehicleRecoveryPresenterProxy : System.Reflection.DispatchProxy
{
    private Func<string, object?[]?, object?> _invoke = null!;
    private EventHandler? _stateChanged;

    public static IVehicleRecoveryPresenter Create(Func<string, object?[]?, object?> invoke)
    {
        var instance = Create<IVehicleRecoveryPresenter, VehicleRecoveryPresenterProxy>();
        ((VehicleRecoveryPresenterProxy)(object)instance)._invoke = invoke;
        return instance;
    }

    public void NotifyStateChanged() => _stateChanged?.Invoke(this, EventArgs.Empty);

    protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args)
    {
        string name = method?.Name ?? throw new InvalidOperationException("Missing recovery presenter method.");
        if (name == "add_StateChanged") { _stateChanged += (EventHandler)args![0]!; return null; }
        if (name == "remove_StateChanged") { _stateChanged -= (EventHandler)args![0]!; return null; }
        return _invoke(name, args);
    }
}

public class ResourcesDisclosureDependencyProxy : System.Reflection.DispatchProxy
{
    private Func<string, object?[]?, object?> _invoke = null!;
    public static T Create<T>(Func<string, object?[]?, object?> invoke) where T : class
    {
        var instance = Create<T, ResourcesDisclosureDependencyProxy>();
        ((ResourcesDisclosureDependencyProxy)(object)instance)._invoke = invoke;
        return instance;
    }
    protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args)
    {
        string name = method?.Name ?? throw new InvalidOperationException("Missing Resources fixture method.");
        if (name.StartsWith("add_", StringComparison.Ordinal) || name.StartsWith("remove_", StringComparison.Ordinal)) return null;
        return _invoke(name, args);
    }
}
