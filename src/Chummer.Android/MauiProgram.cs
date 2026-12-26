using Chummer.Android.Platform;
using Chummer.Android.Native;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
using Chummer.Android.Proof;
#endif
using Chummer.Application.Characters;
using Chummer.Application.LifeModules;
using Chummer.Application.Owners;
using Chummer.Application.Tools;
using Chummer.Application.Workspaces;
using Chummer.Desktop.Runtime;
using Chummer.Infrastructure.Files;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Chummer.Presentation.OriginBooks;
using Chummer.Presentation.Shell;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Chummer.Android;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        PhoneLocalePolicy.InitializeFromPreferences(Preferences.Default);
        var startup = new AndroidStartupServices(CreateRuntimeServices);
        MauiAppBuilder builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>();
#if ANDROID
        builder.ConfigureMauiHandlers(handlers =>
        {
            handlers.AddHandler<Shell, PhoneShellRenderer>();
            handlers.AddHandler<LoadingVideoView, LoadingVideoHandler>();
        });
#endif

        builder.Services.AddSingleton(startup);
        builder.ConfigureContainer(new AndroidStartupServiceProviderFactory(startup));
#if DEBUG
        builder.Logging.AddDebug();
#endif
        return builder.Build();
    }

    private static IServiceProvider CreateRuntimeServices()
    {
        // AndroidStartupServices runs this on its existing worker before pages
        // are created, keeping the first owner's disk commit off the UI path.
        try { _ = new PreferencesSr5CareerCheckpointOwnerAuthority(); }
        catch
        {
            // Owner-dependent operations remain blocked, but the app can open.
            System.Diagnostics.Trace.TraceError("The local Career checkpoint owner could not be prepared.");
        }
        var problemLog = new NativeProblemLog(
            Path.Combine(FileSystem.AppDataDirectory, "diagnostics"),
            $"{AppInfo.Current.VersionString}+{AppInfo.Current.BuildString}");
        var problemOutbox = new NativeProblemOutbox(
            Path.Combine(FileSystem.AppDataDirectory, "diagnostics"),
            internalTestBuild: NativeProblemPolicy.InternalTestBuild);
        NativeProblemReporter.InitializeEarlyMeasurements(problemLog, problemOutbox);
        string contentPath;
        try { contentPath = AndroidBundledContentMaterializer.Materialize(); }
        catch
        {
            problemLog.CollectRecoveryPhases(); // Best effort before startup propagates its original failure.
            problemLog.Dispose();
            throw;
        }
        Environment.SetEnvironmentVariable("CHUMMER_REQUIRE_CONTENT_BUNDLE", "true");
        string statePath = Path.Combine(FileSystem.AppDataDirectory, "state");
        Directory.CreateDirectory(statePath);
        Environment.SetEnvironmentVariable("CHUMMER_STATE_PATH", statePath);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(_ => problemLog);
        services.AddSingleton(_ => problemOutbox);
        services.AddSingleton(_ => new NativeProblemHttpTransport(NativeProblemHttpTransport.CreateClient()));
        services.AddSingleton(provider => new NativeProblemReporter(
            provider.GetRequiredService<NativeProblemLog>(), provider.GetRequiredService<NativeProblemOutbox>(),
            provider.GetRequiredService<NativeProblemHttpTransport>().SendAsync));
        services.AddSingleton<IAndroidDocumentService, AndroidDocumentService>();
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        services.AddSingleton<Api36ProofStatePublisher>();
#endif
        services.AddSingleton<IAndroidImageDocumentService, AndroidImageDocumentService>();
        services.AddSingleton<IAndroidLinkedCharacterFileService, AndroidLinkedCharacterFileService>();
        services.AddSingleton<IAndroidSystemService, AndroidSystemService>();
        services.AddSingleton<IAndroidPdfShareService, AndroidPdfShareService>();
        services.AddSingleton(AndroidAccountLinkHttpTransport.CreateDefault());
        services.AddSingleton<IAndroidAccountLinkKeyMetadataStore,
            MauiSecureAndroidAccountLinkKeyMetadataStore>();
#if ANDROID
        services.AddSingleton<IAndroidDeviceKeyStore>(_ => new AndroidKeystoreDeviceKeyStore());
#else
        services.AddSingleton<IAndroidDeviceKeyStore>(_ => new UnavailableAndroidDeviceKeyStore());
#endif
        services.AddSingleton<AndroidAccountLinkKeyAuthority>();
        services.AddSingleton<AndroidAccountLinkService>(provider =>
        {
            var account = new AndroidAccountLinkService(
                provider.GetRequiredService<AndroidAccountLinkHttpTransport>(),
                provider.GetRequiredService<IAndroidSystemService>(),
                provider.GetRequiredService<AndroidAccountLinkKeyAuthority>(),
                provider.GetRequiredService<IAndroidAccountLinkKeyMetadataStore>());
            account.ConfigureRuleEnvironmentTransfers(statePath,
                () => (FileWorkspaceStore)provider.GetRequiredService<IWorkspaceStore>(),
                () => (IOwnerContextLeaseAccessor)provider.GetRequiredService<IOwnerContextAccessor>());
#if ANDROID
            // Admissions must survive process death but must never be backed up
            // or exported with a character. Missing private storage fails closed.
            string? suggestionDirectory = global::Android.App.Application.Context.NoBackupFilesDir?.AbsolutePath;
            if (!string.IsNullOrWhiteSpace(suggestionDirectory))
            {
                account.LifeModuleSuggestionFences = new LifeModuleSuggestionFenceStore(suggestionDirectory);
                account.ConfigureLifeModuleSuggestionConsent(suggestionDirectory);
            }
#endif
            return account;
        });
        services.AddSingleton<IAndroidAccountLinkService>(provider =>
            provider.GetRequiredService<AndroidAccountLinkService>());
#if ANDROID
        services.AddSingleton(provider => new AndroidOriginChapterNotifications(
            provider.GetRequiredService<AndroidAccountLinkService>()));
#endif
        services.AddSingleton<IAndroidWorkspaceContinuationTransport>(provider =>
            provider.GetRequiredService<AndroidAccountLinkService>());
        // Hub transport and public-catalog composition are not present in this graph. Bind the
        // exact Presentation contract and keep the missing list capability separately fail-closed.
        services.AddSingleton<IShadowArchivePresentationClient,
            UnavailableShadowArchivePresentationClient>();
        services.AddSingleton<ShadowArchivePresenter>();
        services.AddSingleton<IShadowArchivePublicCatalogPort,
            UnavailableShadowArchivePublicCatalogPort>();
        services.AddSingleton<IPlayReviewClock, SystemPlayReviewClock>();
        services.AddSingleton<IPlayReviewStateStore>(
            new FilePlayReviewStateStore(statePath));
        services.AddSingleton<IPlayReviewLauncher, AndroidPlayReviewLauncher>();
        services.AddSingleton<IPlayReviewService>(provider =>
            new PlayReviewService(
                provider.GetRequiredService<IPlayReviewStateStore>(),
                provider.GetRequiredService<IPlayReviewClock>(),
                provider.GetRequiredService<IPlayReviewLauncher>(),
                $"{AppInfo.Current.VersionString}+{AppInfo.Current.BuildString}",
                AutomaticPlayReviewEnabled()));
        services.AddSingleton<ICharacterRosterFavoriteStore>(
            new FileCharacterRosterFavoriteStore(statePath));
        services.AddSingleton<CharacterRosterFavoritePresenter>();
        services.AddSingleton<IApplicationDeleteConfirmationStore>(
            new FileApplicationDeleteConfirmationStore(
                statePath,
                typeof(MauiProgram).Assembly.GetName().Version ?? new Version(0, 0)));
        services.AddSingleton<ApplicationDeleteConfirmationPresenter>();
        services.AddSingleton(new FileOriginDossierDraftTimelineStore(statePath));
        services.AddSingleton<IOriginDossierDraftTimelineStore>(provider =>
            provider.GetRequiredService<FileOriginDossierDraftTimelineStore>());
        services.AddSingleton(new LifeModuleCompletionDraftStore(statePath));
        services.AddSingleton(new OriginBookReadingStore(statePath));
        services.AddSingleton(new OriginBookSceneStore(statePath));
        services.AddSingleton<ISr5AfterRunManualProposalBackend>(
            new FileSr5AfterRunManualProposalBackend(statePath));
        services.AddSingleton<IAndroidAfterRunWorkspaceSnapshotSource>(provider =>
            new AndroidAfterRunWorkspaceSnapshotSource(
                provider.GetRequiredService<IWorkspaceStore>(),
                provider.GetRequiredService<Chummer.Application.Owners.IOwnerContextAccessor>()));
        services.AddSingleton<Sr5AfterRunManualProposalSource>(provider =>
            new Sr5AfterRunManualProposalSource(
                provider.GetRequiredService<IAndroidAfterRunWorkspaceSnapshotSource>(),
                provider.GetRequiredService<ISr5AfterRunManualProposalBackend>()));
        services.AddSingleton<
            ICharacterAfterRunSettlementProposalProjectionSource>(provider =>
                provider.GetRequiredService<Sr5AfterRunManualProposalSource>());
        services.AddSingleton<IAndroidAfterRunProposalCatalog>(provider =>
            provider.GetRequiredService<Sr5AfterRunManualProposalSource>());
        services.AddSingleton<ISr5AfterRunManualProposalAuthority>(provider =>
            provider.GetRequiredService<Sr5AfterRunManualProposalSource>());
        services.AddSingleton<IAndroidCareerSkillGroupSettingsCatalog,
            PreferencesAndroidCareerSkillGroupSettingsCatalog>();
        services.AddSingleton<ICharacterCareerSkillGroupAdvanceWorkspace>(provider =>
            new AndroidCharacterCareerSkillGroupAdvanceWorkspace(
                provider.GetRequiredService<Chummer.Application.Workspaces.IWorkspaceStore>(),
                provider.GetRequiredService<ICharacterSourceDataResolver>(),
                provider.GetRequiredService<IAndroidCareerSkillGroupSettingsCatalog>(),
                provider.GetRequiredService<Chummer.Application.Owners.IOwnerContextAccessor>()));
        services.AddChummerLocalRuntimeClient(
            contentPath,
            contentPath,
            "android", useLocalRosterMetadata: true);
        // Both Local Play journals reject linked ancestors. Rebase only Android's
        // OS-owned application root; never resolve links inside files/state.
        // ISessionPlayStore resolves this same concrete singleton through Core DI.
        services.RemoveAll<FileSessionLedgerStore>();
        services.AddSingleton(_ => new FileSessionLedgerStore(LocalPlayStateDirectory(statePath)));
        // Android's private persistent state root admits saved rule environments
        // through Core's owner-leased current-display reads and restore service.
        // Origin custody is app-owned and excluded from Android backup/closure transfer.
        // It survives process restarts and updates. Cross-installation historical recovery
        // is unsupported; importing a closure cannot enroll its origin.
        AndroidWorkspaceOriginTrustBootstrap.Register(services);
        services.RemoveAll<FileWorkspaceStore.OriginTrustDomain>();
#if ANDROID
        services.AddSingleton<FileWorkspaceStore.OriginTrustDomain>(provider =>
        {
            string root = Path.Combine(global::Android.App.Application.Context.NoBackupFilesDir!.AbsolutePath, "workspace-origin-custody");
            return provider.GetService<WorkspaceOriginTrustConfiguration>() is { } trusted
                ? (trusted with { SyncDirectory = AndroidPrivateFileDurability.SyncDirectory }).Create(root)
                : new FileWorkspaceStore.OriginTrustDomain(root);
        });
#else
        services.AddSingleton<FileWorkspaceStore.OriginTrustDomain>(_ =>
            throw new PlatformNotSupportedException("Android private origin custody requires Android."));
#endif
        services.RemoveAll<IWorkspaceStore>();
        services.AddSingleton<IWorkspaceStore>(provider =>
            FileWorkspaceStore.CreateWithRetainedRuleSources(statePath,
                provider.GetRequiredService<ICharacterFileQueries>(),
                provider.GetRequiredService<FileWorkspaceStore.OriginTrustDomain>()));
        // The shared runtime's desktop credential cache is not the Android
        // account. Override only after its default composition has completed.
        services.RemoveAll<IOwnerContextAccessor>();
        services.RemoveAll<IOwnerContextLeaseAccessor>();
        services.AddSingleton<AndroidAccountOwnerContextAccessor>();
        services.AddSingleton<IOwnerContextAccessor>(provider =>
            provider.GetRequiredService<AndroidAccountOwnerContextAccessor>());
        services.AddSingleton<IOwnerContextLeaseAccessor>(provider =>
            provider.GetRequiredService<AndroidAccountOwnerContextAccessor>());
        services.AddSingleton(provider => new AndroidLocalRunnerAdoptionService(statePath,
            provider.GetRequiredService<IWorkspaceStore>(), provider.GetRequiredService<IOwnerContextAccessor>(),
            provider.GetRequiredService<IOwnerBoundLifeModuleOriginService>(),
            provider.GetRequiredService<OriginBookReadingStore>(), provider.GetRequiredService<OriginBookSceneStore>(),
            provider.GetRequiredService<FileOriginDossierDraftTimelineStore>(),
            provider.GetRequiredService<LifeModuleCompletionDraftStore>(), provider.GetRequiredService<ICharacterFileQueries>()));
        services.RemoveAll<IDesktopWorkspaceRoamingSync>();
        services.RemoveAll<IOwnerBoundDesktopWorkspaceRoamingSync>();
        services.AddSingleton<IOwnerBoundWorkspaceRuleEnvironmentClient>(provider => new WorkspaceRuleEnvironmentClient(
            provider.GetRequiredService<Chummer.Application.Workspaces.IWorkspaceStore>(),
            provider.GetRequiredService<IOwnerContextAccessor>(),
            provider.GetRequiredService<Chummer.Application.Characters.ICharacterSourceDataResolver>(),
            provider.GetRequiredService<Chummer.Application.Characters.ICharacterFileQueries>()));
        services.AddSingleton(_ => new AndroidRuleEnvironmentTransferJournal(statePath));
        services.AddSingleton<AndroidWorkspaceContinuationRoamingSync>(provider => new(
            provider.GetRequiredService<IOwnerContextLeaseAccessor>(),
            provider.GetRequiredService<WorkspaceContinuationExportService>(),
            provider.GetRequiredService<IAndroidWorkspaceContinuationTransport>(), statePath,
            provider.GetRequiredService<IOwnerBoundWorkspaceRuleEnvironmentClient>()));
        services.AddSingleton<IDesktopWorkspaceRoamingSync>(provider =>
            provider.GetRequiredService<AndroidWorkspaceContinuationRoamingSync>());
        services.AddSingleton<IOwnerBoundDesktopWorkspaceRoamingSync>(provider =>
            provider.GetRequiredService<AndroidWorkspaceContinuationRoamingSync>());
        services.AddSingleton(CreationCompletionCustodyJournal.CreateForCurrentApplication());
        services.AddSingleton(AndroidLinkedCharacterIntentJournal.CreateForCurrentApplication(statePath));
        services.AddSingleton<IAndroidLinkedWorkspaceReader>(provider => new AndroidLinkedWorkspaceReader(
            provider.GetRequiredService<Chummer.Presentation.IChummerClient>(),
            provider.GetRequiredService<IWorkspaceStore>(),
            provider.GetRequiredService<Chummer.Application.Owners.IOwnerContextAccessor>(),
            provider.GetRequiredService<IRulesetWorkspaceCodecResolver>()));
        // The reward service uses the runtime's actual workspace store, never a
        // second Android store or a generic XML/currency mutation substitute.
        services.AddSingleton<ICharacterAfterRunRewardService>(provider =>
            new WorkspaceCharacterAfterRunRewardService(provider.GetRequiredService<IWorkspaceStore>(),
                provider.GetRequiredService<IOwnerContextLeaseAccessor>()));
        services.AddSingleton(Sr5AfterRunRewardCheckpointStore.CreateDefault(statePath));
        // Reputation is registered by the Core runtime over its actual store
        // and source resolver. Android only adds its app-private intent journal.
        services.AddSingleton<CharacterComplexFormThreadingService>();
        // Core registers ICharacterSustainedSpellService over the actual owner-bound workspace store.
        services.AddSingleton(provider => Sr5BeforeRunSustainedSpellJournal.CreateDefault(
            statePath, provider.GetRequiredService<ICharacterSustainedSpellService>()));
        services.AddSingleton(provider => Sr5BeforeRunGearJournal.CreateDefault(
            statePath, provider.GetRequiredService<ICharacterCareerGearEquipmentService>()));
        services.AddSingleton(provider => Sr5CareerReputationJournal.CreateDefault(
            statePath, provider.GetRequiredService<ICharacterCareerReputationService>()));
        services.AddSingleton(new CareerLifestyleMaintenanceJournal(
            Path.Combine(statePath, "career-lifestyle-maintenance")));
        services.AddSingleton<ICharacterSr5NaturalRecoveryService>(provider => new CharacterSr5NaturalRecoveryService(
            provider.GetRequiredService<IWorkspaceStore>(), provider.GetRequiredService<ICharacterSourceDataResolver>(),
            new Sr5NaturalRecoveryOwnerAdmission(provider.GetRequiredService<IOwnerContextLeaseAccessor>())));
        services.AddSingleton<ISr5SessionRecoveryBridge>(provider => new Sr5SessionRecoveryBridge(
            (FileWorkspaceStore)provider.GetRequiredService<IWorkspaceStore>(),
            (Chummer.Application.Session.WorkspaceSessionPlayAuthorityResolver)provider.GetRequiredService<Chummer.Application.Session.ISessionPlayAuthorityResolver>(),
            provider.GetRequiredService<ICharacterSourceDataResolver>(),
            provider.GetRequiredService<IOwnerContextLeaseAccessor>(),
            provider.GetRequiredService<Chummer.Application.Session.ISessionPlayStore>(),
            provider.GetRequiredService<Chummer.Application.Session.DurableSessionPlayService>()));
        services.AddSingleton(new Sr5NaturalRecoveryJournal(
            Path.Combine(statePath, "natural-recovery")));
        services.AddSingleton(_ => new Chummer.Presentation.Overview.Sr5LocalPlayJournal(
            Path.Combine(LocalPlayStateDirectory(statePath), "sr5-local-play-requests")));
        services.AddSingleton(new CareerLifestylePaymentJournal(
            Path.Combine(statePath, "career-lifestyle-payments")));
        services.AddSingleton(new CareerContactsJournal(
            Path.Combine(statePath, "career-contacts")));
        services.AddSingleton<ICharacterCareerCustomDrugPurchaseService, CharacterCareerCustomDrugPurchaseService>();
        services.AddSingleton(new CareerCustomDrugPurchaseJournal(
            Path.Combine(statePath, "career-custom-drug-purchases")));
        services.AddSingleton<ICharacterCareerGearPurchaseService, WorkspaceCharacterCareerGearPurchaseService>();
        services.AddSingleton(new CareerGearPurchaseJournal(
            Path.Combine(statePath, "career-gear-purchases")));
        services.AddSingleton<ICharacterCareerFreeSpriteConversionService, CharacterCareerFreeSpriteConversionService>();
        services.AddSingleton(new CareerFreeSpriteConversionJournal(
            Path.Combine(statePath, "career-free-sprite-conversion")));
        services.AddSingleton(new CareerSpiritFetteringJournal(
            Path.Combine(statePath, "career-spirit-fettering")));
        services.AddSingleton(new CareerMartialAcquisitionJournal(
            Path.Combine(statePath, "career-martial-acquisition")));
        services.AddSingleton(new CareerFocusBondingJournal(
            Path.Combine(statePath, "career-focus-bonding")));
        // Core owns one lease across learning confirmation and reconciliation.
        services.RemoveAll<ICharacterCareerSpellLearningService>();
        services.AddSingleton<ICharacterCareerSpellLearningService>(provider =>
            new CharacterCareerSpellLearningService(provider.GetRequiredService<IWorkspaceStore>(),
                provider.GetRequiredService<ICharacterSourceDataResolver>(), provider.GetRequiredService<IOwnerContextAccessor>()));
        services.RemoveAll<ICharacterCareerComplexFormLearningService>();
        services.AddSingleton<ICharacterCareerComplexFormLearningService>(provider =>
            new CharacterCareerComplexFormLearningService(provider.GetRequiredService<IWorkspaceStore>(),
                provider.GetRequiredService<ICharacterSourceDataResolver>(), provider.GetRequiredService<IOwnerContextAccessor>()));
        services.AddSingleton(new CareerSpellLearningJournal(
            Path.Combine(statePath, "career-spell-learning")));
        services.AddSingleton(new CareerComplexFormLearningJournal(
            Path.Combine(statePath, "career-complex-form-learning")));
        // Core registers the commerce service/authority. Its owner dependency resolves to the
        // actual Android IOwnerContextLeaseAccessor registered above; do not add an adapter lease.
        // The typed sale service is registered by Core over its guarded workspace store.
        services.AddSingleton(new CareerGearSaleJournal(Path.Combine(statePath, "career-gear-sales")));
        services.AddSingleton(new CareerImplantCommerceJournal(
            Path.Combine(statePath, "career-implant-commerce")));
        services.AddSingleton<OriginDossierLifeModulePhoneRuntime>();
        services.AddSingleton<ICareerQualityAtomicWorkspace,
            AndroidCareerQualityAtomicWorkspace>();
        services.AddSingleton<CareerCommerceOwnerAdmission>();
        services.AddSingleton<ISr5CareerCyberwarePurchaseCheckpointStore,
            PreferencesSr5CareerCyberwarePurchaseCheckpointStore>();
        services.AddSingleton<ISr5CareerCyberwareWorkspaceStore,
            AndroidSr5CareerCyberwareWorkspaceStore>();
        services.AddSingleton<Sr5CareerCyberwarePurchaseService>();
        services.AddSingleton<ISr5CareerAugmentationWorkspaceStore>(provider =>
            (ISr5CareerAugmentationWorkspaceStore)provider.GetRequiredService<ISr5CareerCyberwareWorkspaceStore>());
        services.AddSingleton<ISr5CareerAugmentationOwnerContext, AndroidSr5CareerAugmentationOwnerContext>();
        services.AddSingleton<ISr5CareerAugmentationPurchaseJournal>(new Sr5CareerAugmentationPurchaseJournal(
            Path.Combine(statePath, "career-bioware-purchases")));
        services.AddSingleton<Sr5CareerAugmentationPurchaseService>();
        services.AddSingleton<ISr5CareerCustomDrugRecipeCheckpointStore,
            PreferencesSr5CareerCustomDrugRecipeCheckpointStore>();
        services.AddSingleton<ISr5CareerCustomDrugWorkspaceStore,
            AndroidSr5CareerCustomDrugWorkspaceStore>();
        services.AddSingleton<Sr5CareerCustomDrugRecipeService>();
        services.AddSingleton<ISr5CareerVehicleWorkshopCheckpointStore,
            PreferencesSr5CareerVehicleWorkshopCheckpointStore>();
        services.AddSingleton<ISr5CareerVehicleWorkshopWorkspaceStore,
            AndroidSr5CareerVehicleWorkshopWorkspaceStore>();
        services.AddSingleton<Sr5CareerVehicleWorkshopService>();
        services.AddSingleton<IShellBootstrapDataProvider, ShellBootstrapDataProvider>();
        services.AddSingleton<IWorkspaceOverviewStateFactory>(provider =>
            new WorkspaceOverviewStateFactory(
                provider.GetRequiredService<ICharacterCreationFoundationService>(),
                provider.GetService<ICharacterCreationContactsService>(),
                provider.GetService<ICharacterCreationQualitiesService>(),
                provider.GetService<ICharacterCreationMagicResonanceService>(),
                ownerBoundCreationContactsService: provider.GetRequiredService<IOwnerBoundCharacterCreationContactsService>(),
                ownerBoundCreationFinalizationService: provider.GetRequiredService<IOwnerBoundCharacterCreationFinalizationService>(),
                ownerBoundCreationLifestylesReader: provider.GetRequiredService<IOwnerBoundCharacterCreationLifestylesReader>(),
                ownerBoundFoundationReader: provider.GetRequiredService<IOwnerBoundCharacterCreationLifeModuleFinalizationService>(),
                ownerBoundCreationQualitiesService: provider.GetRequiredService<IOwnerBoundCharacterCreationQualitiesService>(),
                ownerBoundCreationMagicResonanceService: provider.GetRequiredService<IOwnerBoundCharacterCreationMagicResonanceService>()));
        services.AddSingleton<ICharacterCreationFoundationInteractionPresenter>(provider =>
            new CharacterCreationFoundationInteractionPresenter(
                provider.GetRequiredService<ICharacterCreationFoundationService>()));
        services.AddSingleton<ICharacterCreationContactsInteractionPresenter>(provider =>
            new CharacterCreationContactsInteractionPresenter(
                provider.GetRequiredService<ICharacterCreationContactsService>(),
                provider.GetRequiredService<IOwnerBoundCharacterCreationContactsService>()));
        services.AddSingleton<ICharacterCreationLifestylesInteractionPresenter>(provider =>
            new CharacterCreationLifestylesInteractionPresenter(
                provider.GetRequiredService<ICharacterCreationLifestylesService>(),
                provider.GetRequiredService<IOwnerBoundCharacterCreationLifestylesService>()));
        services.AddSingleton<ICharacterCreationResourcesInteractionPresenter>(provider =>
            new CharacterCreationResourcesInteractionPresenter(
                provider.GetRequiredService<ICharacterCreationResourcesService>(),
                provider.GetRequiredService<IOwnerBoundCharacterCreationResourcesService>()));
        services.AddSingleton<ICharacterCreationGearInteractionPresenter>(provider =>
            new CharacterCreationGearInteractionPresenter(
                provider.GetRequiredService<ICharacterCreationGearService>(),
                provider.GetRequiredService<IOwnerBoundCharacterCreationGearService>()));
        services.AddSingleton<ICharacterCreationLoadoutInteractionPresenter, CharacterCreationLoadoutInteractionPresenter>();
        services.AddSingleton<IWorkspaceOperationCoordinator, WorkspaceOperationCoordinator>();
        services.AddChummerWorkspaceRecovery();
        services.AddSingleton<ICharacterOverviewPresenter, CharacterOverviewPresenter>();
        services.AddSingleton<IShellPresenter, ShellPresenter>();
        services.AddSingleton<ICommandAvailabilityEvaluator, DefaultCommandAvailabilityEvaluator>();
        services.AddSingleton<IShellSurfaceResolver, ShellSurfaceResolver>();
        services.AddSingleton<WorkspaceContinuationCompletionReader>();
        services.AddAndroidCareerMagic(statePath);
        services.AddSingleton(new Sr6CareerAttributePendingStore(Path.Combine(statePath, "sr6-career-attributes")));
        services.AddSingleton<Chummer.Application.Characters.ICharacterCareerSpecializationService,
            Chummer.Infrastructure.Workspaces.WorkspaceCharacterCareerSpecializationService>();
        services.AddSingleton(Sr5CareerSpecializationJournal.CreateForStateDirectory(statePath));
        // Explicit edition-era policy for SR5 Origin, independent of the device
        // clock. A campaign-year override needs its own bound setting authority.
        services.AddSingleton(new OriginLifeModuleSuggestionSetting("sr5", 2075));
        services.AddSingleton(new Sr5RccConfigurationJournal(
            Path.Combine(LocalPlayStateDirectory(statePath), "sr5-rcc-configuration")));
        services.AddSingleton<OwnerBoundCharacterCreationContactsRebaseService>();
        services.AddSingleton<Chummer.Application.Session.ISessionDroneManeuverReader, Chummer.Infrastructure.Workspaces.WorkspaceDroneManeuverReader>();
        services.AddSingleton<RunnerSessionCoordinator>();
        services.AddSingleton(new Sr5RunContactsJournal(Path.Combine(statePath, "run-contact-plan")));
        services.AddSingleton(new Sr5DrugDoseJournal(Path.Combine(statePath, "play-drug-dose")));
        services.AddTransient<HomePage>();
        services.AddTransient<ShadowArchivePage>();
        services.AddTransient<RunnersPage>();
        services.AddTransient<PhoneStoriesPage>();
        services.AddTransient<RosterFavoritesPage>();
        services.AddTransient<ApplicationSettingsPage>();
        services.AddTransient<BuildPage>();
        services.AddTransient<TabletBuildPage>();
        services.AddTransient<PlayPage>();
        services.AddTransient<CampaignPage>();
        services.AddTransient<MorePage>();
        services.AddTransient<PhoneMorePage>();
        services.AddTransient<MainShell>();
        services.AddSingleton<Func<MainShell>>(provider =>
            () => provider.GetRequiredService<MainShell>());

        ServiceProvider runtime = services.BuildServiceProvider();
        runtime.GetRequiredService<NativeProblemReporter>().Start();
        return runtime;
    }

    private static bool AutomaticPlayReviewEnabled()
    {
#if CHUMMER_PLAY_REVIEW_ENABLED
        const bool buildEnabled = true;
#else
        const bool buildEnabled = false;
#endif
        return buildEnabled
               && !string.Equals(
                   Environment.GetEnvironmentVariable("CHUMMER_DISABLE_PLAY_REVIEW"),
                   "1",
                   StringComparison.Ordinal);
    }

    private static string LocalPlayStateDirectory(string stateDirectory)
    {
#if ANDROID
        string applicationRoot = global::Android.App.Application.Context.ApplicationInfo?.DataDir
            ?? throw new IOException("The private application data root is unavailable.");
        using var root = new Java.IO.File(applicationRoot);
        return AndroidLinkedCharacterIntentJournal.RebasePrivateStateDirectory(
            stateDirectory, applicationRoot, root.CanonicalPath);
#else
        return stateDirectory;
#endif
    }

}
