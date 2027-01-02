using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Chummer.Android.Platform;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
using Chummer.Android.Proof;
#endif
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Tools;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Api;
using Chummer.Contracts.Characters;
using Chummer.Contracts.LifeModules;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Presentation;
using Chummer.Contracts.Rulesets;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;

namespace Chummer.Android.Native;

public sealed record NativePlaySnapshot(
    int PhysicalDamage,
    int StunDamage,
    int LastPool,
    IReadOnlyList<int> LastRoll,
    int Hits,
    bool Glitch,
    string Notes)
{
    public static NativePlaySnapshot Empty { get; } = new(0, 0, 6, [], 0, false, string.Empty);
}

public sealed record NativeWorkspaceAuthoritySnapshot(
    string WorkspaceId,
    long ContentRevision,
    long SavedRevision,
    string PayloadSha256,
    string DocumentSha256)
{
    public bool Matches(CharacterOverviewState state)
        => state.WorkspaceId is { } workspaceId
           && string.Equals(WorkspaceId, workspaceId.Value, StringComparison.Ordinal)
           && ContentRevision == state.ContentRevision
           && SavedRevision == state.SavedRevision;
}

public sealed record NativeDurableSaveNotice(
    CharacterWorkspaceId WorkspaceId,
    long SavedRevision)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public OwnerContextStamp? OriginalOwner { get; init; }

    internal string? FeedbackText { get; init; }

    public bool Matches(CharacterOverviewState state)
        => state.Error is null
           && state.DisplayOwnerContext == OriginalOwner
           && state.WorkspaceId is { } activeWorkspaceId
           && string.Equals(WorkspaceId.Value, activeWorkspaceId.Value, StringComparison.Ordinal)
           && SavedRevision > 0
           && state.ContentRevision == SavedRevision
           && state.SavedRevision == SavedRevision;
}

public static class AndroidE2EAuthority
{
    private static int _enabled;
    private static long _generation;

    public static bool Enabled => Volatile.Read(ref _enabled) != 0;
    public static long Generation => Volatile.Read(ref _generation);
    public static event EventHandler? Changed;

    internal static void ConfigureForCurrentProcess(bool enabled)
    {
        int requested = enabled ? 1 : 0;
        if (Interlocked.Exchange(ref _enabled, requested) != requested)
        {
            Interlocked.Increment(ref _generation);
            Changed?.Invoke(null, EventArgs.Empty);
        }
    }
}

internal sealed record NativeCreationBootstrapTimingSnapshot(
    long StartedTimestamp,
    long LoadStartedTimestamp,
    long WorkspaceStatePublishedTimestamp,
    string? PublishedWorkspaceId)
{
    public bool LoadStartObserved => LoadStartedTimestamp > 0;
    public bool WorkspaceStatePublished => WorkspaceStatePublishedTimestamp > 0;
}

internal enum NativeCreationBootstrapObservation
{
    None,
    LoadStarted,
    WorkspaceStatePublished
}

internal sealed class NativeCreationBootstrapTiming
{
    private readonly object _sync = new();
    private long _loadStartedTimestamp;
    private long _workspaceStatePublishedTimestamp;
    private string? _publishedWorkspaceId;

    public NativeCreationBootstrapTiming()
    {
        StartedTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    public long StartedTimestamp { get; }

    public NativeCreationBootstrapObservation Observe(CharacterOverviewState state)
    {
        long observedTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        lock (_sync)
        {
            if (_loadStartedTimestamp == 0 && state.IsBusy)
            {
                _loadStartedTimestamp = observedTimestamp;
                return NativeCreationBootstrapObservation.LoadStarted;
            }

            if (_loadStartedTimestamp > 0
                && _workspaceStatePublishedTimestamp == 0
                && !state.IsBusy
                && state.Error is null
                && state.WorkspaceId is { } workspaceId
                && state.Profile?.Created == false)
            {
                _workspaceStatePublishedTimestamp = observedTimestamp;
                _publishedWorkspaceId = workspaceId.Value;
                return NativeCreationBootstrapObservation.WorkspaceStatePublished;
            }

            return NativeCreationBootstrapObservation.None;
        }
    }

    public NativeCreationBootstrapTimingSnapshot Snapshot()
    {
        lock (_sync)
        {
            return new NativeCreationBootstrapTimingSnapshot(
                StartedTimestamp,
                _loadStartedTimestamp,
                _workspaceStatePublishedTimestamp,
                _publishedWorkspaceId);
        }
    }
}

public sealed record NativeAccountErasureResult(
    AndroidAccountErasureReceipt Receipt,
    bool LocalRunnersRemoved,
    bool LocalRunnersRequested = true)
{
    internal OwnerContextStamp? OriginalOwner { get; init; }
    internal AndroidAccountLinkSnapshot? PostAccount { get; init; }
}

// A local, one-use UI intent. It contains no grant or remotely usable credential
// and cannot be restored from JSON or moved to another coordinator instance.
public sealed class NativeAccountErasureRequest
{
    private readonly object _issuer;
    private int _claimed;
    internal NativeAccountErasureRequest(object issuer, OwnerContextStamp? owner,
        AndroidAccountLinkSnapshot account, OpenWorkspaceState[] workspaces, AndroidLinkedGroup[] groups)
    {
        _issuer = issuer;
        OriginalOwner = owner;
        OriginalAccount = account;
        Workspaces = workspaces;
        Groups = groups;
    }
    internal OwnerContextStamp? OriginalOwner { get; }
    internal AndroidAccountLinkSnapshot OriginalAccount { get; }
    internal OpenWorkspaceState[] Workspaces { get; }
    internal AndroidLinkedGroup[] Groups { get; }
    internal bool TryClaim(object issuer)
        => ReferenceEquals(_issuer, issuer) && Interlocked.CompareExchange(ref _claimed, 1, 0) == 0;
}

// One confirmation belongs to the exact rendered runner and account epoch.
public sealed class NativeRunnerDeletionRequest
{
    private readonly object _issuer;
    private int _claimed;
    internal NativeRunnerDeletionRequest(object issuer, OwnerContextStamp owner, OpenWorkspaceState workspace,
        long? expectedRevision = null)
    {
        _issuer = issuer;
        Owner = owner;
        Workspace = workspace;
        ExpectedRevision = expectedRevision ?? workspace.ContentRevision;
    }
    internal OwnerContextStamp Owner { get; }
    internal OpenWorkspaceState Workspace { get; }
    internal long ExpectedRevision { get; }
    internal bool TryClaim(object issuer)
        => ReferenceEquals(_issuer, issuer) && Interlocked.CompareExchange(ref _claimed, 1, 0) == 0;
}

public enum NativeWorkspaceActivationKind
{
    LocalFile,
    OnlineCharacter,
    WorkspaceSwitch
}

public sealed record NativeWorkspaceActivationReceipt(
    NativeWorkspaceActivationKind Kind,
    CharacterWorkspaceId WorkspaceId)
{
    public OwnerContextStamp? OriginalOwner { get; init; }
    public long? ExpectedContentRevision { get; init; }
    public long? ExpectedSavedRevision { get; init; }
    public bool Matches(
        CharacterOverviewState state,
        NativeWorkspaceActivationKind expectedKind)
        => Kind == expectedKind
           && (OriginalOwner is null || state.DisplayOwnerContext == OriginalOwner && state.Session.OwnerContext == OriginalOwner)
           && (ExpectedContentRevision is null || state.ContentRevision == ExpectedContentRevision)
           && (ExpectedSavedRevision is null || state.SavedRevision == ExpectedSavedRevision)
           && state.WorkspaceId is { } activeWorkspaceId
           && string.Equals(
               WorkspaceId.Value,
               activeWorkspaceId.Value,
               StringComparison.Ordinal);
}

public sealed record CharacterNotesEditRequest(
    CharacterWorkspaceId WorkspaceId,
    long ExpectedContentRevision,
    string CharacterNotes,
    string GameNotes,
    string GroupNotes)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public OwnerContextStamp? OriginalOwner { get; init; }
}

public sealed record CreationPrerequisitePhoneConfirmResult(
    string Outcome,
    CharacterCreationPrerequisiteReceipt? Receipt,
    CharacterCreationPrerequisiteState? RefreshedState,
    IReadOnlyList<string> Blockers);

public sealed record CreationContactPhoneConfirmResult(
    string Outcome,
    CharacterCreationContactPreparedPreview PreparedPreview,
    CharacterCreationContactReceipt? Receipt,
    CharacterCreationContactsInteractionState? RefreshedState,
    bool RecoveredByReceiptLookup,
    IReadOnlyList<string> Blockers);

public sealed record CreationLifestylePhoneConfirmResult(
    string Outcome,
    CharacterCreationLifestylePreparedPreview PreparedPreview,
    CharacterCreationLifestyleReceipt? Receipt,
    CharacterCreationLifestylesInteractionState? RefreshedState,
    bool RecoveredByReceiptLookup,
    IReadOnlyList<string> Blockers);

public sealed record CreationAttributesPhoneConfirmResult(
    string Outcome,
    CharacterCreationAttributesReceipt? Receipt,
    CharacterCreationAttributesState? RefreshedState,
    IReadOnlyList<string> Blockers);

public sealed record CreationSkillsPhoneConfirmResult(
    string Outcome,
    CharacterCreationSkillsReceipt? Receipt,
    CharacterCreationSkillsState? RefreshedState,
    IReadOnlyList<string> Blockers);

public sealed record CreationQualitiesPhoneConfirmResult(
    string Outcome,
    CharacterCreationQualitiesDraftReceipt? Receipt,
    CharacterCreationQualitiesState? RefreshedState,
    IReadOnlyList<string> Blockers,
    bool MutationOutcomeKnown);

public static class CreationQualitiesPhoneOutcomes
{
    public const string Applied = "applied";
    public const string RejectedBeforeMutation = "rejected-before-mutation";
    public const string OutcomeUnknown = "outcome-unknown";
}

public static class CreationQualitiesPhoneBlockers
{
    public const string PostCommitRefreshRequired =
        "creation-qualities-post-commit-refresh-required";
    public const string OutcomeUnknown =
        "creation-qualities-commit-outcome-unknown";
}

public sealed record CreationMagicResonancePhoneConfirmResult(
    string Outcome,
    CharacterCreationMagicResonanceConfirmation? Confirmation,
    IReadOnlyList<string> Blockers,
    bool MutationOutcomeKnown);

public static class CreationMagicResonancePhoneOutcomes
{
    public const string Applied = "applied";
    public const string RejectedBeforeMutation = "rejected-before-mutation";
    public const string OutcomeUnknown = "outcome-unknown";
}

public static class CreationMagicResonancePhoneBlockers
{
    public const string PostCommitRefreshRequired =
        "creation-magic-resonance-post-commit-refresh-required";
    public const string OutcomeUnknown =
        "creation-magic-resonance-commit-outcome-unknown";
}

public sealed partial class RunnerSessionCoordinator : IDisposable
{
    private const string CreateCharacterActionId = "create_character";
    private const string CreationBootstrapTimingLogTag = "ChummerBootstrap";
    private const string CreationBootstrapTimingLogPrefix =
        "CHUMMER_CREATION_BOOTSTRAP_TIMING ";
    private const string WorkspaceAuthorityDigestSchema =
        "chummer.android.workspace-document-authority/v1";
    private const string WorkspaceVerificationUnavailableNotice =
        "Workspace verification unavailable. Recent-file attribution was not recorded.";
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);
    private const string SelectedGroupPreferenceKey = "chummer.android.selected-group.v1";
    private const string SelectedWorkspacePreferenceKey = "chummer.android.selected-workspace.v1";
    private const string CharacterSettingsCatalogPreferenceKey = "chummer.android.character-settings-catalog.v1";
    private const string RosterLocatorPreferencePrefix = "chummer.android.roster-locator.v1.";
    private readonly ICharacterOverviewPresenter _presenter;
    private readonly ICharacterCreationResourcesInteractionPresenter? _creationResourcesPresenter;
    private readonly ICharacterCreationGearInteractionPresenter? _creationGearPresenter;
    private readonly ICharacterCreationLoadoutInteractionPresenter? _creationLoadoutPresenter;
    private readonly IChummerClient _client;
    private readonly IOwnerContextAccessor? _damageJournalOwnerAccessor;
    private readonly IWorkspaceOperationCoordinator _workspaceOperationCoordinator;
    private readonly ICharacterCreationFoundationInteractionPresenter _foundationInteractionPresenter;
    private readonly OriginDossierLifeModulePhoneRuntime? _originLifeModuleRuntime;
    private readonly ICharacterCreationContactsInteractionPresenter _creationContactsPresenter;
    private readonly ICharacterCreationLifestylesInteractionPresenter _creationLifestylesPresenter;
    private readonly IOwnerBoundCharacterCreationPrerequisiteService? _ownerBoundPrerequisiteService;
    private readonly IOwnerBoundCharacterCreationAttributesService? _ownerBoundAttributesService;
    private readonly IOwnerBoundCharacterCreationSkillsService? _ownerBoundSkillsService;
    private readonly IOwnerBoundCharacterCreationQualitiesService? _ownerBoundQualitiesService;
    private readonly IOwnerBoundCharacterCreationMagicResonanceService? _ownerBoundMagicResonanceService;
    private readonly ICharacterCreationFinalizationService? _creationFinalizationService;
    private readonly IOwnerBoundCharacterCreationFinalizationService? _ownerBoundFinalizationService;
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CharacterCreationFinalizationBinding, CharacterOverviewState> _finalizationLoads = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CharacterCreationFinalizationReview, CharacterOverviewState> _finalizationReviews = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CharacterCreationFinalizationReceipt, CharacterOverviewState> _finalizationReceipts = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<PrimaryArmEditorState, CharacterOverviewState> _primaryArmEditors = new();
    private readonly Sr5CareerCyberwarePurchaseService? _careerCyberwarePurchaseService;
    private readonly Sr5CareerCustomDrugRecipeService? _careerCustomDrugRecipeService;
    private readonly Sr5CareerVehicleWorkshopService? _careerVehicleWorkshopService;
    private readonly ICharacterCareerSkillGroupAdvanceService? _careerSkillGroupService;
    private readonly ICharacterAfterRunSettlementService? _afterRunSettlementService;
    private readonly IAndroidAfterRunProposalCatalog? _afterRunProposalCatalog;
    private readonly ICareerQualityAtomicWorkspace? _careerQualityWorkspace;
    private readonly IShellPresenter _shellPresenter;
    private readonly IShellSurfaceResolver _surfaceResolver;
    private readonly ICommandAvailabilityEvaluator _availability;
    private readonly IAndroidDocumentService _documents;
    private readonly IAndroidLinkedCharacterFileService _linkedCharacters;
    private readonly AndroidLinkedCharacterIntentJournal? _linkedJournal;
    private readonly IAndroidLinkedWorkspaceReader? _linkedWorkspaceReader;
    private readonly IAndroidSystemService _system;
    private readonly IAndroidAccountLinkService _account;
    private readonly CharacterRosterFavoritePresenter _rosterFavoritePresenter;
    private readonly ApplicationDeleteConfirmationPresenter _applicationSettingsPresenter;
    private readonly RookConversationStore _rookConversations = new();
    internal TabletInspectorDraftStore TabletInspectorDrafts { get; } = new();
    private readonly SemaphoreSlim _initializeGate = new(1, 1);
    private readonly SemaphoreSlim _workspaceActivationGate = new(1, 1);
    private readonly SemaphoreSlim _outputGate = new(1, 1);
    private readonly SemaphoreSlim _shellSyncGate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _workspaceAuthoritySync = new();
    private Task? _accountInitialization;
    private volatile bool _workspaceOwnerInitializationPending;
    private int _workspaceOwnerInitializationRequested;
    private int _workspaceOwnerInitializationScheduled;
    private bool _initialized;
    private bool _disposed;
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<WorkspaceOutputBinding, object> _handledOutputs = new();
    private readonly AsyncLocal<OutputRequest?> _outputRequest = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<WorkspaceOutputBinding, OutputCancellation> _outputCancellations = new();
    private (WorkspaceOutputBinding Binding, object Receipt, string Notice)? _outputNotice;

    private sealed record OutputRequest(WorkspaceOutputBinding? PreviousBinding, CancellationToken CancellationToken);
    private sealed record OutputCancellation(CancellationToken CancellationToken);
    private const string AccountRecoveryPendingNotice = "Account recovery is still finishing.";
    private string? _notice;
    private NativeDurableSaveNotice? _durableSaveNotice;
    private long _careerNonstructuralSaveOperation;
    private sealed record CareerNonstructuralSaveAttempt(CharacterOverviewState Original, long Selection, long Operation);
    private string _persistedCharacterSettingsCatalogJson = string.Empty;
    private IReadOnlyList<AndroidOnlineCharacter> _onlineCharacters = [];
    private IReadOnlyList<AndroidLinkedGroup> _groups = [];
    private IReadOnlyList<AndroidChronicleProject> _chronicles = [];
    private NativePlaySnapshot _play = NativePlaySnapshot.Empty;
    private NativeWorkspaceAuthoritySnapshot? _workspaceAuthority;
    private long _workspaceAuthorityOptInGeneration;
    private long _workspaceAuthorityEpoch;
    private sealed record NativeSurfaceProjection(ShellSurfaceState State, OwnerContextStamp? Owner);
    private NativeSurfaceProjection _surface = new(ShellSurfaceState.Empty, null);
    private CharacterWorkspaceId? _characterNotesWorkspaceId;
    private OwnerContextStamp? _characterNotesOwner;
    private long _characterNotesRevision;
    private string _characterNotes = string.Empty;
    private string _gameNotes = string.Empty;
    private string _groupNotes = string.Empty;
    private CharacterRosterFavoriteState _rosterFavorites = CharacterRosterFavoriteState.Empty;
    private ApplicationDeleteConfirmationState _applicationSettings = ApplicationDeleteConfirmationState.Default;

    public RunnerSessionCoordinator(
        ICharacterOverviewPresenter presenter,
        IChummerClient client,
        IWorkspaceOperationCoordinator workspaceOperationCoordinator,
        ICharacterCreationFoundationInteractionPresenter foundationInteractionPresenter,
        ICharacterCreationContactsInteractionPresenter creationContactsPresenter,
        ICharacterCreationLifestylesInteractionPresenter creationLifestylesPresenter,
        ICharacterCreationPrerequisiteService creationPrerequisiteService,
        IShellPresenter shellPresenter,
        IShellSurfaceResolver surfaceResolver,
        ICommandAvailabilityEvaluator availability,
        IAndroidDocumentService documents,
        IAndroidLinkedCharacterFileService linkedCharacters,
        IAndroidSystemService system,
        IAndroidAccountLinkService account,
        CharacterRosterFavoritePresenter rosterFavoritePresenter,
        ApplicationDeleteConfirmationPresenter applicationSettingsPresenter,
        ICharacterCreationAttributesService? creationAttributesService = null,
        ICharacterCreationSkillsService? creationSkillsService = null,
        ICharacterCreationQualitiesService? creationQualitiesService = null,
        ICareerQualityAtomicWorkspace? careerQualityWorkspace = null,
        ICharacterCareerSkillGroupAdvanceService? careerSkillGroupService = null,
        ICharacterAfterRunSettlementService? afterRunSettlementService = null,
        IAndroidAfterRunProposalCatalog? afterRunProposalCatalog = null,
        ICharacterCreationMagicResonanceService? creationMagicResonanceService = null,
        OriginDossierLifeModulePhoneRuntime? originLifeModuleRuntime = null,
        ICharacterCreationFinalizationService? creationFinalizationService = null,
        Sr5CareerCyberwarePurchaseService? careerCyberwarePurchaseService = null,
        Sr5CareerCustomDrugRecipeService? careerCustomDrugRecipeService = null,
        Sr5CareerVehicleWorkshopService? careerVehicleWorkshopService = null,
        ICharacterAfterRunRewardService? afterRunRewardService = null,
        Sr5AfterRunRewardCheckpointStore? afterRunRewardCheckpoints = null,
        ICharacterCareerReputationService? careerReputationService = null,
        Sr5CareerReputationJournal? careerReputationJournal = null,
        AndroidLinkedCharacterIntentJournal? linkedCharacterJournal = null,
        IAndroidLinkedWorkspaceReader? linkedWorkspaceReader = null,
        IOwnerBoundCharacterCreationFinalizationService? ownerBoundCreationFinalizationService = null,
        IOwnerContextAccessor? damageJournalOwnerAccessor = null,
        IOwnerBoundCharacterCreationPrerequisiteService? ownerBoundCreationPrerequisiteService = null,
        CareerCommerceOwnerAdmission? commerceOwnerAdmission = null,
        IOwnerBoundCharacterCreationKarmaMetatypeService? ownerBoundCreationKarmaService = null,
        ISr6CreationFoundationService? sr6CreationFoundationService = null,
        IOwnerBoundCharacterCreationLifeModuleFinalizationService? lifeModuleFinalizationService = null,
        LifeModuleCompletionDraftStore? lifeModuleInputDrafts = null,
        Chummer.Application.LifeModules.IOwnerBoundLifeModuleBookService? lifeModuleBookService = null,
        OriginBookReadingStore? originBookReadings = null,
        OriginBookSceneStore? originBookScenes = null,
        IAndroidImageDocumentService? originSceneDocuments = null,
        IOwnerBoundCharacterCreationAttributesService? ownerBoundCreationAttributesService = null,
        IOwnerBoundCharacterCreationSkillsService? ownerBoundCreationSkillsService = null,
        IOwnerBoundCharacterCreationQualitiesService? ownerBoundCreationQualitiesService = null,
        IOwnerBoundCharacterCreationMagicResonanceService? ownerBoundCreationMagicResonanceService = null,
        AndroidLocalRunnerAdoptionService? localRunnerAdoptionService = null,
        ICharacterCreationResourcesInteractionPresenter? creationResourcesPresenter = null,
        ICharacterCreationGearInteractionPresenter? creationGearPresenter = null,
        IOwnerBoundCharacterCreationCompletionReader? creationCompletionReader = null,
        IOwnerBoundCharacterCreationCompletionService? creationCompletionService = null,
        ICharacterCreationLoadoutInteractionPresenter? creationLoadoutPresenter = null,
        CreationCompletionCustodyJournal? completionCustody = null,
        WorkspaceContinuationExportService? completionContinuationExporter = null,
        WorkspaceContinuationCompletionReader? nativeCompletionReader = null,
        ICareerMagicTransactions? careerMagicTransactions = null,
        CareerMagicPendingStore? careerMagicPendingStore = null,
        IAndroidPdfShareService? pdfShareService = null,
        ICharacterCareerLifestylePaymentService? careerLifestylePayments = null,
        CareerLifestylePaymentJournal? careerLifestylePaymentJournal = null,
        ICharacterCareerContactsService? careerContacts = null,
        CareerContactsJournal? careerContactsJournal = null,
        ICharacterCareerGearPurchaseService? careerGearPurchases = null,
        CareerGearPurchaseJournal? careerGearPurchaseJournal = null,
        ICharacterCareerSpellLearningService? careerSpellLearning = null,
        CareerSpellLearningJournal? careerSpellLearningJournal = null,
        Sr5CareerAugmentationPurchaseService? careerAugmentationPurchaseService = null,
        ICharacterCareerCustomDrugPurchaseService? careerCustomDrugPurchases = null,
        CareerCustomDrugPurchaseJournal? careerCustomDrugPurchaseJournal = null,
        ICharacterCareerComplexFormLearningService? careerComplexFormLearning = null,
        CareerComplexFormLearningJournal? careerComplexFormLearningJournal = null,
        ICharacterCareerImplantCommerceService? careerImplantCommerce = null,
        CareerImplantCommerceJournal? careerImplantCommerceJournal = null,
        ICharacterCareerLifestyleMaintenanceService? careerLifestyleMaintenance = null,
        CareerLifestyleMaintenanceJournal? careerLifestyleMaintenanceJournal = null,
        ICharacterCareerSpiritFetteringService? careerSpiritFettering = null,
        CareerSpiritFetteringJournal? careerSpiritFetteringJournal = null,
        ICharacterCareerFocusBondingService? careerFocusBonding = null,
        CareerFocusBondingJournal? careerFocusBondingJournal = null,
        ICharacterCareerGearEquipmentService? careerGearEquipmentService = null,
        Sr5BeforeRunGearJournal? beforeRunGearJournal = null,
        ICharacterCareerGearSaleService? careerGearSale = null,
        CareerGearSaleJournal? careerGearSaleJournal = null,
        ICharacterCareerSpecializationService? careerSpecialization = null,
        Sr5CareerSpecializationJournal? specializationJournal = null,
        IOwnerBoundWorkspaceRuleEnvironmentClient? ruleEnvironments = null,
        AndroidRuleEnvironmentTransferJournal? ruleEnvironmentJournal = null,
        ICharacterSr5NaturalRecoveryService? naturalRecovery = null,
        Sr5NaturalRecoveryJournal? naturalRecoveryJournal = null,
        ISessionClient? localPlayClient = null,
        Sr5LocalPlayJournal? localPlayJournal = null,
        Chummer.Application.Content.IActiveRuntimeStatusService? localPlayRuntime = null,
        ICharacterCareerMartialAcquisitionService? careerMartialAcquisition = null,
        CareerMartialAcquisitionJournal? careerMartialAcquisitionJournal = null,
        IRulesetWorkspaceCodecResolver? careerContactsWorkspaceCodecs = null,
        ICharacterSustainedSpellService? sustainedSpellService = null,
        Sr5BeforeRunSustainedSpellJournal? sustainedSpellJournal = null,
        AndroidWorkspaceContinuationRoamingSync? continuationRoaming = null,
        ISr5SessionRecoveryBridge? sessionRecovery = null,
        ICharacterCareerFreeSpriteConversionService? careerFreeSpriteConversion = null,
        CareerFreeSpriteConversionJournal? careerFreeSpriteConversionJournal = null,
        Chummer.Application.LifeModules.ILifeModulesCatalogService? lifeModuleSuggestionCatalog = null,
        OriginLifeModuleSuggestionSetting? lifeModuleSuggestionSetting = null,
        CharacterCreationAugmentationService? creationAugmentationService = null,
        ICharacterSourceDataResolver? legacyQualityRecoverySources = null,
        Chummer.Application.Session.ISessionRccConfigurationService? rccService = null,
        Chummer.Application.Session.ISessionPlayStore? rccPlayStore = null,
        Sr5RccConfigurationJournal? rccJournal = null,
        CharacterComplexFormThreadingService? complexFormThreadingService = null,
        OwnerBoundCharacterCreationContactsRebaseService? contactsRebaseService = null,
        IWorkspaceService? runContactWorkspaces = null,
        Sr5RunContactsJournal? runContactsJournal = null,
        Chummer.Application.Session.ISessionDroneManeuverReader? droneManeuverReader = null,
        Sr5DrugDoseJournal? drugDoseJournal = null,
        ISr6CareerAttributeAdvancementService? sr6CareerAttributes = null,
        Sr6CareerAttributePendingStore? sr6CareerAttributePending = null)
    {
        _sr6CareerAttributes = sr6CareerAttributes;
        _sr6CareerAttributePending = sr6CareerAttributePending;
        _runContactWorkspaces = runContactWorkspaces as IWorkspaceWizardMutationCapability;
        _quickActionWeapons = runContactWorkspaces as IWorkspaceCurrentWeaponsCapability;
        _runContactsJournal = runContactsJournal;
        _drugDoseJournal = drugDoseJournal;
        _drugDoseWorkspaces = runContactWorkspaces;
        _contactsRebaseService = contactsRebaseService;
        _careerSpecialization = careerSpecialization;
        _specializationJournal = specializationJournal;
        _ruleEnvironments = ruleEnvironments;
        _ruleEnvironmentJournal = ruleEnvironmentJournal;
        _continuationRoaming = continuationRoaming;
        _careerAugmentationPurchaseService = careerAugmentationPurchaseService;
        _creationAugmentationService = creationAugmentationService;
        _legacyQualityRecoverySources = legacyQualityRecoverySources;
        _complexFormThreadingService = complexFormThreadingService;
        _careerGearSale = careerGearSale;
        _careerGearSaleJournal = careerGearSaleJournal;
        _careerImplantCommerce = careerImplantCommerce;
        _careerImplantCommerceJournal = careerImplantCommerceJournal;
        _careerComplexFormLearning = careerComplexFormLearning;
        _careerComplexFormLearningJournal = careerComplexFormLearningJournal;
        _careerSpellLearning = careerSpellLearning;
        _careerSpellLearningJournal = careerSpellLearningJournal;
        _careerFreeSpriteConversion = careerFreeSpriteConversion;
        _careerFreeSpriteConversionJournal = careerFreeSpriteConversionJournal;
        _careerSpiritFettering = careerSpiritFettering;
        _careerSpiritFetteringJournal = careerSpiritFetteringJournal;
        _careerFocusBonding = careerFocusBonding;
        _careerFocusBondingJournal = careerFocusBondingJournal;
        _careerMartialAcquisition = careerMartialAcquisition;
        _careerMartialAcquisitionJournal = careerMartialAcquisitionJournal;
        _careerContactsWorkspaceCodecs = careerContactsWorkspaceCodecs;
        _careerCustomDrugPurchases = careerCustomDrugPurchases;
        _careerCustomDrugPurchaseJournal = careerCustomDrugPurchaseJournal;
        _careerGearPurchases = careerGearPurchases;
        _careerGearPurchaseJournal = careerGearPurchaseJournal;
        _careerContacts = careerContacts;
        _careerContactsJournal = careerContactsJournal;
        _careerLifestyleMaintenance = careerLifestyleMaintenance;
        _careerLifestyleMaintenanceJournal = careerLifestyleMaintenanceJournal;
        _sessionRecovery = sessionRecovery;
        _naturalRecovery = naturalRecovery;
        _naturalRecoveryJournal = naturalRecoveryJournal;
        _rccService = rccService;
        _rccPlayStore = rccPlayStore;
        _rccJournal = rccJournal;
        _droneManeuverReader = droneManeuverReader;
        _localPlayClient = localPlayClient;
        _localPlayJournal = localPlayJournal;
        _localPlayRuntime = localPlayRuntime;
        _careerLifestylePayments = careerLifestylePayments;
        _careerLifestyleJournal = careerLifestylePaymentJournal;
        _pdfShare = pdfShareService;
        _careerMagicTransactions = careerMagicTransactions;
        _careerMagicPendingStore = careerMagicPendingStore;
        _completionCustody = completionCustody;
        _completionContinuationExporter = completionContinuationExporter;
        _nativeCompletionReader = nativeCompletionReader;
        _localRunnerAdoption = localRunnerAdoptionService;
        _presenter = presenter;
        _creationResourcesPresenter = creationResourcesPresenter;
        _creationGearPresenter = creationGearPresenter;
        _creationLoadoutPresenter = creationLoadoutPresenter;
        _client = client;
        // Maui's existing IOwnerContextAccessor registration is the same issuing
        // accessor used by Core. Hosts that omit this capability fail closed.
        _damageJournalOwnerAccessor = damageJournalOwnerAccessor;
        _commerceOwnerAdmission = commerceOwnerAdmission;
        _workspaceOperationCoordinator = workspaceOperationCoordinator;
        _foundationInteractionPresenter = foundationInteractionPresenter;
        _originLifeModuleRuntime = originLifeModuleRuntime;
        _creationContactsPresenter = creationContactsPresenter;
        _creationLifestylesPresenter = creationLifestylesPresenter;
        _ownerBoundPrerequisiteService = ownerBoundCreationPrerequisiteService;
        _ownerBoundKarmaService = ownerBoundCreationKarmaService;
        _sr6FoundationService = sr6CreationFoundationService;
        _lifeModuleFinalizationService = lifeModuleFinalizationService;
        LifeModuleInputDrafts = lifeModuleInputDrafts;
        _lifeModuleBookService = lifeModuleBookService;
        _originBookReadings = originBookReadings;
        _originBookScenes = originBookScenes;
        _originSceneDocuments = originSceneDocuments;
        _ownerBoundAttributesService = ownerBoundCreationAttributesService;
        _ownerBoundSkillsService = ownerBoundCreationSkillsService;
        _ownerBoundQualitiesService = ownerBoundCreationQualitiesService;
        _ownerBoundMagicResonanceService = ownerBoundCreationMagicResonanceService;
        _creationFinalizationService = creationFinalizationService;
        _ownerBoundFinalizationService = ownerBoundCreationFinalizationService;
        _creationCompletionReader = creationCompletionReader;
        _creationCompletionService = creationCompletionService;
        _careerCyberwarePurchaseService = careerCyberwarePurchaseService;
        _careerCustomDrugRecipeService = careerCustomDrugRecipeService;
        _careerVehicleWorkshopService = careerVehicleWorkshopService;
        _careerSkillGroupService = careerSkillGroupService;
        _afterRunSettlementService = afterRunSettlementService;
        _afterRunProposalCatalog = afterRunProposalCatalog;
        _careerQualityWorkspace = careerQualityWorkspace;
        _shellPresenter = shellPresenter;
        _surfaceResolver = surfaceResolver;
        _availability = availability;
        _documents = documents;
        _linkedCharacters = linkedCharacters;
        _linkedJournal = linkedCharacterJournal;
        _linkedWorkspaceReader = linkedWorkspaceReader;
        _system = system;
        _account = account;
        _lifeModuleSuggestionCatalog = lifeModuleSuggestionCatalog;
        _lifeModuleSuggestionSetting = lifeModuleSuggestionSetting;
        _rosterFavoritePresenter = rosterFavoritePresenter;
        _applicationSettingsPresenter = applicationSettingsPresenter;
        InitializeAfterRunRewardHost(afterRunRewardService, afterRunRewardCheckpoints);
        InitializeCareerReputationHost(careerReputationService, careerReputationJournal);
        _careerGearEquipmentService = careerGearEquipmentService;
        _beforeRunGearJournal = beforeRunGearJournal;
        _sustainedSpellService = sustainedSpellService;
        _sustainedSpellJournal = sustainedSpellJournal;
        _presenter.StateChanged += OnPresenterStateChanged;
        _shellPresenter.StateChanged += OnShellStateChanged;
        if (_continuationRoaming is not null) _continuationRoaming.ProgressChanged += OnContinuationSyncProgressChanged;
        _account.Changed += OnAccountChanged;
        AndroidE2EAuthority.Changed += OnE2EAuthorityChanged;
    }

    public event EventHandler? Changed;

    // Presentation lifetime only, never mutation/owner admission. These reads
    // must not enter State or the owner/activation gates: a journal writer can
    // still own its lease while a page receives Changed or an elapsed tick.
    private long _saveFeedbackContextGeneration;
    private SaveFeedbackDisplayContext? _saveFeedbackDisplayContext;
    private sealed record SaveFeedbackDisplayContext(
        OwnerContextStamp? DisplayOwner, OwnerContextStamp? SessionOwner,
        CharacterWorkspaceId? Workspace, CharacterWorkspaceId? SessionWorkspace,
        OwnerContextStamp? ShellOwner, CharacterWorkspaceId? ShellWorkspace);

    internal (long Notifications, long Selection, long Authority) SaveFeedbackContext
        => (Volatile.Read(ref _saveFeedbackContextGeneration),
            Interlocked.Read(ref _afterRunRewardSelectionGeneration), AndroidE2EAuthority.Generation);

    public CharacterOverviewState State
    {
        get
        {
            CharacterOverviewState state = _presenter.State;
            if (!TryCaptureNativeDisplayOwner(out OwnerContextStamp? owner))
                return CharacterOverviewState.Empty;
            // Retire exposure, not the presenter's draft. The complete stamp
            // also fences late publication across A -> B -> A transitions.
            if (owner is not null
                && (state.Session.OwnerContext != owner
                    || (state.DisplayOwnerContext is { } displayOwner
                        ? displayOwner != owner
                        : state.WorkspaceId is not null || state.Profile is not null)))
                return CharacterOverviewState.Empty;
            return state;
        }
    }

    private bool TryCaptureNativeDisplayOwner(out OwnerContextStamp? owner)
    {
        try { return TryCaptureWorkspaceOwner(out owner); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            owner = null;
            return false;
        }
    }

    // Journal-only synchronous admission. Never retain this lease across await,
    // UI work or Core mutation dispatch. Capture alone cannot manufacture a lease.
    internal bool TryAcquireDamageJournalOwner(OwnerContextStamp? expected,
        CharacterWorkspaceId workspaceId, out IOwnerContextLease? lease)
    {
        lease = null;
        if (expected is not { IsValid: true } stamp
            || _damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor owners
            || !Matches()) return false;
        IOwnerContextLease? acquired = null;
        try
        {
            if (!owners.TryAcquire(stamp, out acquired) || acquired is null) return false;
            if (!Matches() || acquired.Stamp != stamp) return false;
            lease = acquired;
            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return false;
        }
        finally
        {
            if (lease is null) acquired?.Dispose();
        }

        bool Matches()
        {
            CharacterOverviewState state = State;
            if (_disposed || state.WorkspaceId != workspaceId || state.IsBusy
                || state.Error is not null || state.ConflictState is not null
                || state.DisplayOwnerContext != expected || state.Session.OwnerContext != expected
                || _shellPresenter.State.OwnerContext != expected
                || _client is not IOwnerBoundWorkspaceMutationClient bound) return false;
            try { return bound.CaptureOwnerContext() == expected; }
            catch (Exception exception) when (exception is not OutOfMemoryException) { return false; }
        }
    }

    /// <summary>
    /// Captures the exact current document bytes and document metadata for the read-only SR5
    /// Career action chooser. This does not enable the debug authority cache and grants no
    /// mutation capability; callers must still double-read around their typed projections.
    /// </summary>
    internal Task<NativeWorkspaceAuthoritySnapshot?> CaptureSr5CareerWizardWorkspaceAuthorityAsync(
        CancellationToken cancellationToken = default, OwnerContextStamp? expectedOwner = null)
        => TryRefreshWorkspaceAuthorityAsync(
            State.WorkspaceId,
            expectedPayloadSha256: null,
            cancellationToken,
            allowReadOnlyProductCapture: true,
            expectedOwner: expectedOwner);

#if CHUMMER_API36_PROOF_INSTRUMENTATION
    internal async Task<NativeWorkspaceAuthoritySnapshot?> RefreshApi36ProofWorkspaceAuthorityAsync(
        CharacterWorkspaceId expectedWorkspaceId,
        long expectedContentRevision,
        long expectedSavedRevision,
        string expectedPayloadSha256,
        CancellationToken cancellationToken = default)
    {
        NativeWorkspaceAuthoritySnapshot? authority =
            await TryRefreshWorkspaceAuthorityAsync(
                expectedWorkspaceId,
                expectedPayloadSha256,
                cancellationToken);
        if (!ExactWorkspaceAuthoritySnapshotMatches(
                authority,
                State,
                expectedWorkspaceId,
                expectedContentRevision,
                expectedSavedRevision,
                expectedPayloadSha256))
        {
            ClearWorkspaceAuthority();
            return null;
        }
        return authority;
    }
#endif

    internal static bool ExactWorkspaceAuthoritySnapshotMatches(
        NativeWorkspaceAuthoritySnapshot? authority,
        CharacterOverviewState state,
        CharacterWorkspaceId expectedWorkspaceId,
        long expectedContentRevision,
        long expectedSavedRevision,
        string expectedPayloadSha256)
        => authority is not null
           && authority.Matches(state)
           && string.Equals(
               authority.WorkspaceId,
               expectedWorkspaceId.Value,
               StringComparison.Ordinal)
           && authority.ContentRevision == expectedContentRevision
           && authority.SavedRevision == expectedSavedRevision
           && string.Equals(
               authority.PayloadSha256,
               expectedPayloadSha256,
               StringComparison.Ordinal);

    public ShellSurfaceState Surface
    {
        get
        {
            NativeSurfaceProjection surface = Volatile.Read(ref _surface);
            return TryCaptureNativeDisplayOwner(out OwnerContextStamp? owner)
                && (owner is null || surface.Owner == owner)
                ? surface.State : ShellSurfaceState.Empty;
        }
    }

    public AndroidAccountLinkSnapshot Account => _account.Snapshot;

    public IReadOnlyList<AndroidOnlineCharacter> OnlineCharacters => _onlineCharacters;

    public IReadOnlyList<AndroidLinkedGroup> Groups => _groups;

    public IReadOnlyList<AndroidChronicleProject> Chronicles => _chronicles;

    public AndroidLinkedGroup? SelectedGroup
    {
        get
        {
            string selectedId = Preferences.Default.Get(SelectedGroupPreferenceKey, string.Empty);
            return _groups.FirstOrDefault(group => string.Equals(group.GroupId, selectedId, StringComparison.Ordinal))
                ?? _groups.FirstOrDefault();
        }
    }

    public NativePlaySnapshot Play => _play;

#if DEBUG
    public NativeWorkspaceAuthoritySnapshot? DebugWorkspaceAuthority
    {
        get
        {
            if (!AndroidE2EAuthority.Enabled)
            {
                return null;
            }

            lock (_workspaceAuthoritySync)
            {
                return _workspaceAuthority is { } authority && authority.Matches(State)
                    && _workspaceAuthorityOptInGeneration == AndroidE2EAuthority.Generation
                    ? authority
                    : null;
            }
        }
    }

    internal async Task RefreshDebugWorkspaceAuthorityForPageAppearanceAsync(
        CancellationToken cancellationToken = default)
    {
        CharacterOverviewState state = State;
        if (!ShouldRefreshWorkspaceAuthorityForPageAppearance(
                AndroidE2EAuthority.Enabled,
                state,
                DebugWorkspaceAuthority))
        {
            return;
        }

        _ = await TryRefreshWorkspaceAuthorityAsync(
            expectedWorkspaceId: state.WorkspaceId,
            expectedPayloadSha256: null,
            cancellationToken);
    }

    internal static bool ShouldRefreshWorkspaceAuthorityForPageAppearance(
        bool debugE2EAuthorityEnabled,
        CharacterOverviewState state,
        NativeWorkspaceAuthoritySnapshot? authority)
        => debugE2EAuthorityEnabled
           && state.WorkspaceId is not null
           && (authority is null || !authority.Matches(state));
#endif

    public CharacterRosterFavoriteState RosterFavorites => _rosterFavorites;

    public ApplicationDeleteConfirmationState ApplicationSettings => _applicationSettings;

    public RookConversationThreadState RookConversation
        => State.WorkspaceId is { } workspaceId
            ? _rookConversations.Read(workspaceId.Value)
            : RookConversationThreadState.Empty;

    public string CharacterNotes
        => State.WorkspaceId == _characterNotesWorkspaceId
            && State.DisplayOwnerContext == _characterNotesOwner
            && State.ContentRevision == _characterNotesRevision
                ? _characterNotes
                : State.Profile?.CharacterNotes ?? State.Preferences.CharacterNotes;

    public string GameNotes
        => State.WorkspaceId == _characterNotesWorkspaceId
            && State.DisplayOwnerContext == _characterNotesOwner
            && State.ContentRevision == _characterNotesRevision
                ? _gameNotes
                : State.Profile?.GameNotes ?? string.Empty;

    public string GroupNotes
        => State.WorkspaceId == _characterNotesWorkspaceId
            && State.DisplayOwnerContext == _characterNotesOwner
            && State.ContentRevision == _characterNotesRevision
                ? _groupNotes
                : State.Profile?.GroupNotes ?? string.Empty;

    // Recovery is transient, not a durable action result. A retained Link event
    // may race the terminal account callback; derive visibility from the current
    // snapshot so either event order retires this notice without erasing another
    // action's notice or changing account/runner authority.
    public string? Notice => ContinuationSyncProgress ?? ((_notice == AccountRecoveryPendingNotice && !_account.Snapshot.IsLoading)
        || HasStaleSavedRestoreCheckNotice || HasStaleSyncDisplayNotice
        ? null : _notice) ?? State.Notice ?? Surface.Notice;

    private void ShowDurableSaveFeedback(NativeDurableSaveNotice saved, string text)
    {
        // Like sync feedback, give this occurrence its own identity so retiring a
        // receipt cannot erase a newer notice with the same translated wording.
        var feedback = new string(text.AsSpan());
        _durableSaveNotice = saved with { FeedbackText = feedback };
        _notice = feedback;
    }

    public bool HasDurableSaveNotice
        => _durableSaveNotice is { } saved && saved.Matches(State)
           && IsNativePersistenceOwnerCurrent(saved.OriginalOwner);

    public bool IsBusy => State.IsBusy || Surface.IsBusy;

    // Menu availability is only a navigation hint. Loading commerce snapshots
    // parses Core catalogs and may reconcile durable checkpoints; never do that
    // while drawing a chooser. Each destination still loads and validates its
    // exact authority before configuration, review, confirmation or recovery.
    private bool HasSavedCareerCommerceContext
        => State.WorkspaceId is { } workspaceId
           && !string.IsNullOrWhiteSpace(workspaceId.Value)
           && State.Profile?.Created == true
           && string.Equals(State.Rules?.GameEdition, "SR5", StringComparison.OrdinalIgnoreCase)
           && !State.IsDirty
           && !IsBusy
           && State.ContentRevision > 0
           && State.ContentRevision == State.SavedRevision
           && string.IsNullOrWhiteSpace(State.Error);

    public bool CanEnterCareerCyberwarePurchase
        => _careerCyberwarePurchaseService is not null && HasSavedCareerCommerceContext;

    public bool CanEnterCareerCustomDrugRecipe
        => _careerCustomDrugRecipeService is not null && HasSavedCareerCommerceContext;

    public bool CanEnterCareerVehicleWorkshop
        => _careerVehicleWorkshopService is not null && HasSavedCareerCommerceContext;

    public bool CanEnterCareerCommerce
        => CanEnterCareerGearPurchase
           || CanEnterCareerCyberwarePurchase
           || CanEnterCareerBiowarePurchase
           || CanEnterCareerCustomDrugRecipe
           || CanEnterCareerCustomDrugPurchase
           || CanEnterCareerVehicleWorkshop;

    public Sr5CareerCyberwarePurchaseSnapshot LoadCareerCyberwarePurchase()
        => LoadCommerceCurrent(id => _careerCyberwarePurchaseService?.Load(id),
            snapshot => snapshot.Preparation?.ContentRevision == State.ContentRevision,
            id => Sr5CareerCyberwarePurchaseSnapshot.Blocked(id, CharacterCyberwarePurchaseBlockers.StaleRevision));

    public Sr5CareerCyberwarePurchaseSnapshot UpdateCareerCyberwarePurchaseSelection(
        Sr5CareerCyberwarePurchaseSnapshot expected,
        CharacterCyberwarePurchaseSelection selection)
        => WithCyberwareSnapshot(expected, id => _careerCyberwarePurchaseService!.UpdateSelection(expected, selection));

    public Sr5CareerCyberwarePurchaseSnapshot ReviewCareerCyberwarePurchase(Sr5CareerCyberwarePurchaseSnapshot expected)
        => WithCyberwareSnapshot(expected, id => _careerCyberwarePurchaseService!.Review(id));

    public Task<Sr5CareerCyberwarePurchaseSnapshot> ConfirmCareerCyberwarePurchaseAsync(
        Sr5CareerCyberwarePurchaseSnapshot expected,
        CancellationToken cancellationToken = default)
        => RunOrdinaryCyberwarePurchaseAsync(expected, cancellationToken: cancellationToken);

    public Task<Sr5CareerCyberwarePurchaseSnapshot> UndoCareerCyberwarePurchaseAsync(
        Sr5CareerCyberwarePurchaseSnapshot expected,
        CancellationToken cancellationToken = default)
        => RunOrdinaryCyberwarePurchaseAsync(expected, undo: true, cancellationToken: cancellationToken);

    public Sr5CareerCyberwarePurchaseSnapshot ReopenCareerCyberwarePurchase(Sr5CareerCyberwarePurchaseSnapshot expected)
        => WithCyberwareSnapshot(expected, id =>
        {
            _careerAugmentationPurchaseService?.RequirePurchaseAdmission(id, ordinary: true);
            if (!expected.HasAppliedReceipt)
                throw new InvalidOperationException("Only a verified applied receipt can be closed.");
            return _careerCyberwarePurchaseService!.Reopen(id);
        });

    public Sr5CareerCustomDrugRecipeSnapshot LoadCareerCustomDrugRecipe()
        => LoadCommerceCurrent(id => _careerCustomDrugRecipeService?.Load(id),
            snapshot => snapshot.Preparation is { Context: CharacterCustomDrugContext.Career,
                Purpose: CharacterCustomDrugQuotePurpose.RecipeDefinition } preparation
                && preparation.ContentRevision == State.ContentRevision,
            id => Sr5CareerCustomDrugRecipeSnapshot.Blocked(id, CharacterCustomDrugBlockers.StaleRevision));

    public Sr5CareerCustomDrugRecipeSnapshot UpdateCareerCustomDrugRecipeSelection(
        Sr5CareerCustomDrugRecipeSnapshot expected,
        CharacterCustomDrugSelection selection)
        => WithDrugSnapshot(expected, id => _careerCustomDrugRecipeService!.UpdateSelection(expected, selection));

    public Sr5CareerCustomDrugRecipeSnapshot ReviewCareerCustomDrugRecipe(Sr5CareerCustomDrugRecipeSnapshot expected)
        => WithDrugSnapshot(expected, id => _careerCustomDrugRecipeService!.Review(id));

    public async Task<Sr5CareerCustomDrugRecipeSnapshot> ConfirmCareerCustomDrugRecipeAsync(
        Sr5CareerCustomDrugRecipeSnapshot expected,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CharacterOverviewState original = RequireCommerceIssuance(expected);
        Sr5CareerCustomDrugRecipeSnapshot result =
            WithDrugSnapshot(expected, id => _careerCustomDrugRecipeService!.Confirm(id));
        if (result.HasAppliedReceipt || result.IsRecoveryUnknown)
            await RefreshCommerceReceiptAsync(original, cancellationToken);
        return result;
    }

    public async Task<Sr5CareerCustomDrugRecipeSnapshot> UndoCareerCustomDrugRecipeAsync(
        Sr5CareerCustomDrugRecipeSnapshot expected,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CharacterOverviewState original = RequireCommerceIssuance(expected);
        Sr5CareerCustomDrugRecipeSnapshot result =
            WithDrugSnapshot(expected, id => _careerCustomDrugRecipeService!.Undo(id));
        if (string.Equals(
                result.Notice,
                Sr5CareerCustomDrugRecipeNotices.UndoApplied,
                StringComparison.Ordinal)
            || result.IsRecoveryUnknown)
            await RefreshCommerceReceiptAsync(original, cancellationToken);
        return result;
    }

    public Sr5CareerCustomDrugRecipeSnapshot ReopenCareerCustomDrugRecipe(Sr5CareerCustomDrugRecipeSnapshot expected)
        => WithDrugSnapshot(expected, id =>
        {
            if (!expected.HasAppliedReceipt)
                throw new InvalidOperationException("Only a verified custom-drug receipt can be closed.");
            return _careerCustomDrugRecipeService!.Reopen(id);
        });

    internal Task<Sr5CareerVehicleWorkshopSnapshot> LoadCareerVehicleWorkshopAsync(
        CareerSocialEntry entry, CancellationToken token)
        => WithWorkspaceActivationGateAsync(
            () => Task.Run(() => ReadCareerVehicleWorkshop(entry, token), token), token);

    internal Task<Sr5CareerVehicleWorkshopSnapshot> CheckCareerVehicleSelectionAsync(
        CareerSocialEntry entry, CancellationToken token)
        => WithWorkspaceActivationGateAsync(
            () => Task.Run(() => ReadCareerVehicleWorkshop(entry, token, selectionOnly: true), token), token);

    public Sr5CareerVehicleWorkshopSnapshot LoadCareerVehicleWorkshop()
        => ReadCareerVehicleWorkshop(CaptureCareerSocialEntry(), CancellationToken.None);

    private Sr5CareerVehicleWorkshopSnapshot ReadCareerVehicleWorkshop(
        CareerSocialEntry? entry, CancellationToken token, bool selectionOnly = false)
    {
        token.ThrowIfCancellationRequested();
        if (_careerVehicleWorkshopService is null
            || State.WorkspaceId is not { } workspaceId
            || State.Profile?.Created != true
            || !string.Equals(State.Rules?.GameEdition, "SR5", StringComparison.OrdinalIgnoreCase)
            || State.IsDirty
            || State.ContentRevision != State.SavedRevision
            || !string.IsNullOrWhiteSpace(State.Error))
        {
            return Sr5CareerVehicleWorkshopSnapshot.Blocked(
                State.WorkspaceId ?? default,
                CharacterVehicleWorkshopBlockers.SourceAuthorityUnavailable);
        }
        if (entry is null || workspaceId != entry.Runner.WorkspaceId
            || !IsCareerSocialEntryCurrent(entry) || !IsCareerGearSaleIdentityCurrent(entry)
            || !TryAcquireDamageJournalOwner(entry.Owner, workspaceId, out var lease))
            return Sr5CareerVehicleWorkshopSnapshot.Blocked(
                workspaceId, CharacterVehicleWorkshopBlockers.StaleRevision);
        using (lease)
        {
            try
            {
                if (!IsCareerSocialEntryCurrent(entry) || !IsCareerGearSaleIdentityCurrent(entry))
                    return Sr5CareerVehicleWorkshopSnapshot.Blocked(
                        workspaceId, CharacterVehicleWorkshopBlockers.StaleRevision);
                // Load may reconcile a durable checkpoint. Once entered, keep the
                // original lease and activation gate until reconciliation finishes.
                token.ThrowIfCancellationRequested();
                var snapshot = selectionOnly
                    ? _careerVehicleWorkshopService.ReadSelection(workspaceId)
                    : _careerVehicleWorkshopService.Load(workspaceId);
                token.ThrowIfCancellationRequested();
                if (!IsCareerSocialEntryCurrent(entry) || !IsCareerGearSaleIdentityCurrent(entry))
                    return Sr5CareerVehicleWorkshopSnapshot.Blocked(
                        workspaceId, CharacterVehicleWorkshopBlockers.StaleRevision);
                if (snapshot.Preparation?.ContentRevision == State.ContentRevision)
                    return snapshot;
                if (IsCareerVehicleWorkshopRefreshTarget(snapshot, entry)
                    && _careerVehicleWorkshopService.IsCurrentAppliedPurchase(snapshot))
                    return snapshot with
                    {
                        RequiresPresenterRefresh = true,
                        Notice = Sr5CareerVehicleWorkshopNotices.PresenterRefreshRequired
                    };
                return Sr5CareerVehicleWorkshopSnapshot.Blocked(
                    workspaceId, CharacterVehicleWorkshopBlockers.StaleRevision);
            }
            catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException))
            {
                return Sr5CareerVehicleWorkshopSnapshot.Blocked(
                    workspaceId, CharacterVehicleWorkshopBlockers.StaleRevision) with
                    { Notice = Sr5CareerVehicleWorkshopNotices.PresenterRefreshFailed };
            }
        }
    }

    private static bool IsCareerVehicleWorkshopRefreshTarget(
        Sr5CareerVehicleWorkshopSnapshot snapshot, CareerSocialEntry entry)
        => snapshot.WorkspaceId == entry.Runner.WorkspaceId && snapshot.HasAppliedReceipt
            && snapshot.Checkpoint?.Command?.ExpectedContentRevision == entry.Runner.ContentRevision
            && entry.Runner.ContentRevision < long.MaxValue
            && snapshot.Preparation?.ContentRevision == entry.Runner.ContentRevision + 1;

    internal async Task<Sr5CareerVehicleWorkshopSnapshot> RefreshCareerVehicleWorkshopPresenterAsync(
        Sr5CareerVehicleWorkshopPresenterRefreshAction action, CareerSocialEntry? entry,
        Func<bool> currentPage, CancellationToken cancellationToken = default)
    {
        var displayed = action.Displayed;
        Sr5CareerVehicleWorkshopSnapshot Expired() => Sr5CareerVehicleWorkshopSnapshot.Blocked(
            displayed.WorkspaceId, CharacterVehicleWorkshopBlockers.StaleRevision) with
            { Notice = Sr5CareerVehicleWorkshopNotices.ConfirmationExpired };
        bool Current(bool refreshed) => entry is not null && currentPage()
            && IsCareerGearSaleIdentityCurrent(entry) && State.ConflictState is null
            && CaptureAfterRunRewardBinding(entry.Runner.OwnerId).IsCleanSavedSr5()
            && (refreshed
                ? State.ContentRevision == displayed.Preparation?.ContentRevision
                : IsCareerSocialEntryCurrent(entry));
        bool Verified()
        {
            if (_careerVehicleWorkshopService is null || entry is null
                || !TryAcquireDamageJournalOwner(entry.Owner, displayed.WorkspaceId, out var lease))
                return false;
            using (lease)
                return _careerVehicleWorkshopService.IsCurrentAppliedPurchase(displayed);
        }
        if (!action.TryUse() || !displayed.RequiresPresenterRefresh || !Current(false)
            || !IsCareerVehicleWorkshopRefreshTarget(displayed, entry!)) return Expired();
        await _workspaceActivationGate.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Current(false) || !Verified() || !Current(false)
                || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh) return Expired();
            await refresh.LoadAsync(entry!.Owner, displayed.WorkspaceId, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!Current(true) || !Verified() || !Current(true)) return Expired();
            await SyncShellAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!Current(true) || !Verified() || !Current(true)) return Expired();
            NotifyChanged();
            return displayed with { RequiresPresenterRefresh = false,
                Notice = Sr5CareerVehicleWorkshopNotices.CommitRecovered };
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException))
        {
            return Current(false) || Current(true)
                ? displayed with { Notice = Sr5CareerVehicleWorkshopNotices.PresenterRefreshFailed }
                : Expired();
        }
        finally { _workspaceActivationGate.Release(); }
    }

    public Sr5CareerVehicleWorkshopSnapshot UpdateCareerVehicleWorkshopSelection(
        CharacterVehicleWorkshopSelection selection)
    {
        CharacterWorkspaceId workspaceId = RequireCareerVehicleWorkshopWorkspace();
        return _careerVehicleWorkshopService!.UpdateSelection(workspaceId, selection);
    }

    internal Sr5CareerVehicleWorkshopSnapshot UpdateCareerVehicleWorkshopSelection(
        Sr5CareerVehicleWorkshopSnapshot displayed, CharacterVehicleWorkshopSelection selection,
        CareerSocialEntry? entry, Func<bool> currentPage)
        => ApplyCareerVehicleWorkshopForm(displayed, entry, currentPage,
            service => service.UpdateSelection(displayed, selection));

    public Sr5CareerVehicleWorkshopSnapshot ReviewCareerVehicleWorkshop()
    {
        CharacterWorkspaceId workspaceId = RequireCareerVehicleWorkshopWorkspace();
        return _careerVehicleWorkshopService!.Review(workspaceId);
    }

    internal Sr5CareerVehicleWorkshopSnapshot UpdateCareerVehicleWorkshopName(
        Sr5CareerVehicleWorkshopSnapshot displayed, string? customName,
        CareerSocialEntry? entry, Func<bool> currentPage)
        => ApplyCareerVehicleWorkshopForm(displayed, entry, currentPage,
            service => service.UpdateCustomName(displayed, customName));

    internal Sr5CareerVehicleWorkshopSnapshot ReviewCareerVehicleWorkshop(
        Sr5CareerVehicleWorkshopSnapshot displayed, string? customName,
        CareerSocialEntry? entry, Func<bool> currentPage)
        => ApplyCareerVehicleWorkshopForm(displayed, entry, currentPage,
            service => service.Review(displayed, customName));

    internal Sr5CareerVehicleWorkshopSnapshot EditCareerVehicleWorkshopReview(
        Sr5CareerVehicleWorkshopSnapshot displayed, CareerSocialEntry? entry, Func<bool> currentPage)
        => ApplyCareerVehicleWorkshopForm(displayed, entry, currentPage,
            service => service.EditReview(displayed));

    private Sr5CareerVehicleWorkshopSnapshot ApplyCareerVehicleWorkshopForm(
        Sr5CareerVehicleWorkshopSnapshot displayed, CareerSocialEntry? entry, Func<bool> currentPage,
        Func<Sr5CareerVehicleWorkshopService, Sr5CareerVehicleWorkshopSnapshot> apply)
    {
        Sr5CareerVehicleWorkshopSnapshot Expired() => Sr5CareerVehicleWorkshopSnapshot.Blocked(
            displayed.WorkspaceId, CharacterVehicleWorkshopBlockers.StaleRevision) with
            { Notice = Sr5CareerVehicleWorkshopNotices.ConfirmationExpired };
        bool Current() => entry is not null && currentPage()
            && IsCareerSocialEntryCurrent(entry) && IsCareerGearSaleIdentityCurrent(entry)
            && displayed.WorkspaceId == entry.Runner.WorkspaceId;
        if (!Current() || !TryAcquireDamageJournalOwner(entry!.Owner, displayed.WorkspaceId, out var lease))
            return Expired();
        using (lease)
        {
            if (!Current() || _careerVehicleWorkshopService is null)
                return Expired();
            return apply(_careerVehicleWorkshopService);
        }
    }

    internal Task<Sr5CareerVehicleWorkshopSnapshot> ConfirmCareerVehicleWorkshopAsync(
        Sr5CareerVehicleWorkshopSnapshot displayed, CareerSocialEntry entry,
        Func<bool> currentPage, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(displayed);
        if (!displayed.CanConfirm || displayed.Checkpoint?.Command is not { } command)
            return Task.FromResult(displayed with { Notice = Sr5CareerVehicleWorkshopNotices.ConfirmationExpired });
        return MutateCareerVehicleWorkshopAsync(displayed, entry, currentPage,
            service => service.Confirm(displayed.WorkspaceId, command), cancellationToken);
    }

    internal Task<Sr5CareerVehicleWorkshopSnapshot> UndoCareerVehicleWorkshopAsync(
        Sr5CareerVehicleWorkshopSnapshot displayed, CareerSocialEntry? entry,
        Func<bool> currentPage, CancellationToken cancellationToken = default)
        => MutateCareerVehicleWorkshopAsync(displayed, entry, currentPage,
            service => service.Undo(displayed), cancellationToken);

    internal Sr5CareerVehicleWorkshopSnapshot ReopenCareerVehicleWorkshop(
        Sr5CareerVehicleWorkshopSnapshot displayed, CareerSocialEntry? entry, Func<bool> currentPage)
        => ApplyCareerVehicleWorkshopForm(displayed, entry, currentPage, service => service.Reopen(displayed));

    private async Task<Sr5CareerVehicleWorkshopSnapshot> MutateCareerVehicleWorkshopAsync(
        Sr5CareerVehicleWorkshopSnapshot displayed, CareerSocialEntry? entry, Func<bool> currentPage,
        Func<Sr5CareerVehicleWorkshopService, Sr5CareerVehicleWorkshopSnapshot> mutate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(displayed);
        ArgumentNullException.ThrowIfNull(currentPage);
        if (entry is null || !currentPage() || !IsCareerSocialEntryCurrent(entry)
            || !IsCareerGearSaleIdentityCurrent(entry) || displayed.WorkspaceId != entry.Runner.WorkspaceId)
            return displayed with { Notice = Sr5CareerVehicleWorkshopNotices.ConfirmationExpired };

        await _workspaceActivationGate.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Revalidate the render and owner after waiting. The owner lease covers
            // the synchronous Core read and write, never the asynchronous refresh.
            var result = ApplyCareerVehicleWorkshopForm(displayed, entry, currentPage, mutate);
            if (result.NeedsWorkspaceRefresh
                && currentPage() && IsCareerSocialEntryCurrent(entry) && IsCareerGearSaleIdentityCurrent(entry)
                && _presenter is IOwnerBoundWorkspaceRefreshPresenter refresh)
            {
                await refresh.LoadAsync(entry.Owner, displayed.WorkspaceId, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                bool CurrentResult() => currentPage() && IsCareerGearSaleIdentityCurrent(entry)
                    && State.ConflictState is null
                    && CaptureAfterRunRewardBinding(entry.Runner.OwnerId).IsCleanSavedSr5()
                    && State.ContentRevision == result.Preparation?.ContentRevision;
                Sr5CareerVehicleWorkshopSnapshot Expired() => Sr5CareerVehicleWorkshopSnapshot.Blocked(
                    displayed.WorkspaceId, CharacterVehicleWorkshopBlockers.StaleRevision) with
                    { Notice = Sr5CareerVehicleWorkshopNotices.ConfirmationExpired };
                bool ReceiptCurrent()
                {
                    if (!result.HasAppliedReceipt) return true;
                    if (_careerVehicleWorkshopService is null
                        || !TryAcquireDamageJournalOwner(entry.Owner, displayed.WorkspaceId, out var lease)) return false;
                    using (lease)
                        return result.Notice == Sr5CareerVehicleWorkshopNotices.CommitApplied
                            ? _careerVehicleWorkshopService.IsUnchangedConfirmedPurchase(result)
                            : _careerVehicleWorkshopService.IsCurrentAppliedPurchase(result);
                }
                if (!CurrentResult() || !ReceiptCurrent() || !CurrentResult()) return Expired();
                await SyncShellAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (!CurrentResult() || !ReceiptCurrent() || !CurrentResult()) return Expired();
                NotifyChanged();
            }
            return result;
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException))
        {
            // A write may already be durable. Let the next render verify its
            // receipt and offer one explicit refresh; never repeat the mutation.
            return Sr5CareerVehicleWorkshopSnapshot.Blocked(
                displayed.WorkspaceId, CharacterVehicleWorkshopBlockers.StaleRevision) with
                { Notice = Sr5CareerVehicleWorkshopNotices.PresenterRefreshFailed };
        }
        finally { _workspaceActivationGate.Release(); }
    }

    private CharacterWorkspaceId RequireCareerVehicleWorkshopWorkspace()
    {
        Sr5CareerVehicleWorkshopSnapshot live = LoadCareerVehicleWorkshop();
        if (!live.IsReady || State.WorkspaceId is not { } workspaceId)
            throw new InvalidOperationException(live.Blockers.FirstOrDefault()
                ?? CharacterVehicleWorkshopBlockers.SourceAuthorityUnavailable);
        return workspaceId;
    }

    public CharacterCreationContactsInteractionLoadResult LoadCreationContacts()
    {
        if (State.Profile?.Created != false || State.WorkspaceId is null)
        {
            return new CharacterCreationContactsInteractionLoadResult(
                CharacterCreationContactOutcomes.Blocked,
                null,
                [CharacterCreationContactsBlockers.WorkspaceUnavailable]);
        }

        CharacterCreationContactsInteractionLoadResult result =
            _creationContactsPresenter.Load(State);
        if (string.Equals(
                result.Outcome,
                CharacterCreationContactOutcomes.Available,
                StringComparison.Ordinal)
            && (result.State is null
                || !CreationContactsPhoneAuthority.IsBound(result.State, State)))
        {
            return new CharacterCreationContactsInteractionLoadResult(
                CharacterCreationContactOutcomes.Conflict,
                null,
                [CharacterCreationContactsBlockers.StaleWorkspaceRevision]);
        }
        return result;
    }

    internal Task<CharacterCreationContactsInteractionLoadResult> LoadCreationContactsForDisplayAsync(
        CharacterOverviewState original, CancellationToken cancellationToken)
        => WithWorkspaceActivationGateAsync(() => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsCreationCatalogDisplayCurrent(original)) return ContactsDisplayUnavailable();
            var load = _creationContactsPresenter.Load(original);
            cancellationToken.ThrowIfCancellationRequested();
            return IsCreationCatalogDisplayCurrent(original)
                && (load.State is null || CreationContactsPhoneAuthority.IsBound(load.State, original))
                ? load : ContactsDisplayUnavailable();
        }, cancellationToken), cancellationToken);

    private static CharacterCreationContactsInteractionLoadResult ContactsDisplayUnavailable()
        => new(CharacterCreationContactOutcomes.Conflict, null,
            [CharacterCreationContactsBlockers.StaleWorkspaceRevision]);

    internal Task<CharacterCreationContactsInteractionPrepareResult> PrepareCreationContactForDisplayAsync(
        CharacterCreationContactEditInput input, CharacterOverviewState original, CancellationToken cancellationToken)
        => WithWorkspaceActivationGateAsync(() => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsCreationCatalogDisplayCurrent(original) || input.DisplayOwnerContext != original.DisplayOwnerContext)
                return ContactsPrepareUnavailable();
            var result = PrepareCreationContact(input);
            cancellationToken.ThrowIfCancellationRequested();
            return IsCreationCatalogDisplayCurrent(original) ? result : ContactsPrepareUnavailable();
        }, cancellationToken), cancellationToken);

    private static CharacterCreationContactsInteractionPrepareResult ContactsPrepareUnavailable()
        => new(CharacterCreationContactOutcomes.Conflict, null, null,
            [CharacterCreationContactsBlockers.StaleWorkspaceRevision]);

    public CharacterCreationContactsInteractionPrepareResult PrepareCreationContact(
        CharacterCreationContactEditInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CharacterCreationContactsInteractionLoadResult load = LoadCreationContacts();
        if (load.State is not { } state
            || !CreationContactsPhoneAuthority.IsBound(state, State))
        {
            return new CharacterCreationContactsInteractionPrepareResult(
                CharacterCreationContactOutcomes.Conflict,
                load.State,
                null,
                load.Blockers.Count > 0
                    ? load.Blockers
                    : [CharacterCreationContactsBlockers.StaleWorkspaceRevision]);
        }
        if (!CreationContactsPhoneAuthority.IsReady(state, State))
        {
            return new CharacterCreationContactsInteractionPrepareResult(
                CharacterCreationContactOutcomes.Blocked,
                state,
                null,
                load.Blockers
                    .Concat(state.Blockers)
                    .DefaultIfEmpty(CharacterCreationContactsBlockers.AuthorityUnavailable)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(static blocker => blocker, StringComparer.Ordinal)
                    .ToArray());
        }
        if (input.ChangeKind == CharacterCreationContactChangeKind.Add
            ? CreationContactsPhoneAuthority.NewContact(state, input.ContactId) is null
            : CreationContactsPhoneAuthority.ResolveUniqueContact(state, input.ContactId) is null)
        {
            return new CharacterCreationContactsInteractionPrepareResult(
                CharacterCreationContactOutcomes.Invalid,
                state,
                null,
                [CharacterCreationContactsBlockers.ContactNotFound]);
        }

        CharacterCreationContactsInteractionPrepareResult result =
            _creationContactsPresenter.Prepare(State, input);
        if (string.Equals(
                result.Outcome,
                CharacterCreationContactOutcomes.Available,
                StringComparison.Ordinal)
            && (result.State is null
                || result.PreparedPreview is null
                || !CreationContactsPhoneAuthority.PreparedMatches(
                    result.PreparedPreview,
                    result.State,
                    State)))
        {
            return new CharacterCreationContactsInteractionPrepareResult(
                CharacterCreationContactOutcomes.Conflict,
                result.State,
                null,
                result.Blockers
                    .Append(CharacterCreationContactsBlockers.PreviewDigestMismatch)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(static blocker => blocker, StringComparer.Ordinal)
                    .ToArray());
        }
        return result;
    }

    public Task<CreationContactPhoneConfirmResult> ConfirmCreationContactAsync(
        CharacterCreationContactPreparedPreview prepared,
        CancellationToken cancellationToken = default)
    {
        CharacterOverviewState originalOverview = State;
        return WithWorkspaceActivationGateAsync(
            () => ConfirmCreationContactCoreAsync(prepared, originalOverview, cancellationToken),
            cancellationToken);
    }

    private async Task<CreationContactPhoneConfirmResult> ConfirmCreationContactCoreAsync(
        CharacterCreationContactPreparedPreview prepared,
        CharacterOverviewState originalOverview,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        CharacterCreationContactsInteractionLoadResult before = await Task.Run(
            () => _creationContactsPresenter.Load(originalOverview), cancellationToken);
        if (before.State is not { } state
            || !CreationContactsOwnerIsCurrent(originalOverview)
            || originalOverview.DisplayOwnerContext != prepared.DisplayOwnerContext
            || !CreationContactsPhoneAuthority.PreparedMatches(prepared, state, State))
        {
            return new CreationContactPhoneConfirmResult(
                CharacterCreationContactOutcomes.Conflict,
                prepared,
                null,
                null,
                false,
                before.Blockers.Count > 0
                    ? before.Blockers
                    : [CharacterCreationContactsBlockers.StaleWorkspaceRevision]);
        }

        var confirmation = new CharacterCreationContactConfirmation(
            prepared,
            prepared.PreviewDigest,
            prepared.IdempotencyKey,
            ExplicitlyConfirmed: true);
        CharacterCreationContactsInteractionConfirmResult? result = null;
        Exception? ambiguousFailure = null;
        try
        {
            result = await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return _creationContactsPresenter.Confirm(originalOverview, confirmation);
            });
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Core may have durably checkpointed before a transport/presentation failure became
            // observable. Recover the retained key under the ORIGINAL owner, never a fresh account.
            ambiguousFailure = exception;
        }

        CharacterCreationContactReceipt? receipt = result?.Receipt;
        bool recoveredByReceiptLookup = false;
        bool directlyValid = result is
        {
            Outcome: CharacterCreationContactOutcomes.Applied
                or CharacterCreationContactOutcomes.Replayed,
            Receipt: not null
        } && CreationContactsPhoneAuthority.ReceiptMatches(prepared, receipt!);
        if (!directlyValid)
        {
            CharacterCreationContactsInteractionReceiptLookupResult lookup;
            try
            {
                lookup = _creationContactsPresenter.LookupReceipt(originalOverview, prepared.IdempotencyKey);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                lookup = new(CharacterCreationContactOutcomes.Unavailable, null, null,
                    [CharacterCreationContactsBlockers.AuthorityUnavailable]);
            }
            if (string.Equals(
                    lookup.Outcome,
                    CharacterCreationContactOutcomes.Available,
                    StringComparison.Ordinal)
                && lookup.Receipt is { } recovered
                && CreationContactsPhoneAuthority.ReceiptMatches(prepared, recovered))
            {
                receipt = recovered;
                recoveredByReceiptLookup = true;
            }
            else
            {
                return new CreationContactPhoneConfirmResult(
                    result?.Outcome ?? CharacterCreationContactOutcomes.Unavailable,
                    prepared,
                    result?.Receipt,
                    null,
                    false,
                    (result?.Blockers ?? [])
                        .Concat(lookup.Blockers)
                        .Append(ambiguousFailure is null
                            ? CharacterCreationContactsBlockers.PersistenceAuthorityRequired
                            : CharacterCreationContactsBlockers.AuthorityUnavailable)
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(static blocker => blocker, StringComparer.Ordinal)
                        .ToArray());
            }
        }

        try
        {
            if (!CreationContactsOwnerIsCurrent(originalOverview))
                return CommittedContactsRequireReload();
            if (originalOverview.DisplayOwnerContext is { } owner)
            {
                if (_presenter is not IOwnerBoundWorkspaceRefreshPresenter boundRefresh)
                    return CommittedContactsRequireReload();
                await boundRefresh.LoadAsync(owner, receipt!.WorkspaceId, cancellationToken);
            }
            else
            {
                await _presenter.LoadAsync(receipt!.WorkspaceId, cancellationToken);
            }
            if (!CreationContactsOwnerIsCurrent(originalOverview))
                return CommittedContactsRequireReload();
            await SyncShellAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A committed receipt remains true even if refresh or cancellation fails afterwards.
            return CommittedContactsRequireReload();
        }
        CharacterOverviewState refreshDisplay = State;
        CharacterCreationContactsInteractionLoadResult refreshed = await Task.Run(
            () => _creationContactsPresenter.Load(refreshDisplay));
        if (refreshed.State is not { } refreshedState
            || !CreationContactsPhoneAuthority.ReceiptMatches(prepared, receipt)
            || !CreationContactsPhoneAuthority.RefreshedStateMatches(
                prepared,
                receipt,
                refreshedState,
                State))
        {
            _notice = null;
            NotifyChanged();
            return new CreationContactPhoneConfirmResult(
                CharacterCreationContactOutcomes.Conflict,
                prepared,
                receipt,
                null,
                recoveredByReceiptLookup,
                refreshed.Blockers
                    .Append(CharacterCreationContactsBlockers.StaleWorkspaceRevision)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(static blocker => blocker, StringComparer.Ordinal)
                    .ToArray());
        }

        _ = await TryRefreshWorkspaceAuthorityAsync(
            expectedWorkspaceId: receipt.WorkspaceId,
            expectedPayloadSha256: receipt.ContentDigestAfter["sha256:".Length..],
            cancellationToken,
            expectedOwner: originalOverview.DisplayOwnerContext);
        if (!CreationContactsOwnerIsCurrent(originalOverview))
            return CommittedContactsRequireReload();
        _notice = recoveredByReceiptLookup
            ? "Creation Contact saved; the exact receipt recovered an ambiguous confirmation."
            : "Creation Contact saved and atomically checkpointed.";
        NotifyChanged();
        return new CreationContactPhoneConfirmResult(
            recoveredByReceiptLookup
                ? CharacterCreationContactOutcomes.Replayed
                : result!.Outcome,
            prepared,
            receipt,
            refreshedState,
            recoveredByReceiptLookup,
            []);

        CreationContactPhoneConfirmResult CommittedContactsRequireReload()
            => new(CharacterCreationContactOutcomes.Conflict, prepared, receipt, null,
                recoveredByReceiptLookup, [CharacterCreationContactsBlockers.StaleWorkspaceRevision]);
    }

    private bool CreationContactsOwnerIsCurrent(CharacterOverviewState original)
        => State.WorkspaceId == original.WorkspaceId
           && State.DisplayOwnerContext == original.DisplayOwnerContext
           && (original.DisplayOwnerContext is { IsValid: true } owner
               ? _client is IOwnerBoundWorkspaceMutationClient bound && bound.CaptureOwnerContext() == owner
               : original.DisplayOwnerContext is null && _client is not IOwnerBoundWorkspaceMutationClient);

    public CharacterCreationLifestylesInteractionLoadResult LoadCreationLifestyles()
    {
        if (State.Profile?.Created != false || State.WorkspaceId is null)
        {
            return new CharacterCreationLifestylesInteractionLoadResult(
                CharacterCreationLifestyleOutcomes.Blocked,
                null,
                [CharacterCreationLifestylesBlockers.WorkspaceUnavailable]);
        }

        CharacterCreationLifestylesInteractionLoadResult result =
            _creationLifestylesPresenter.Load(State);
        if (string.Equals(
                result.Outcome,
                CharacterCreationLifestyleOutcomes.Available,
                StringComparison.Ordinal)
            && (result.State is null
                || !CreationLifestylesPhoneAuthority.IsBound(result.State, State)))
        {
            return new CharacterCreationLifestylesInteractionLoadResult(
                CharacterCreationLifestyleOutcomes.Conflict,
                null,
                [CharacterCreationLifestylesBlockers.StaleWorkspaceRevision]);
        }
        return result;
    }

    public CharacterCreationLifestylesInteractionPrepareResult PrepareCreationLifestyle(
        CharacterCreationLifestyleMutationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CharacterCreationLifestylesInteractionLoadResult load = LoadCreationLifestyles();
        if (load.State is not { } state
            || !CreationLifestylesPhoneAuthority.IsReady(state, State))
        {
            return new CharacterCreationLifestylesInteractionPrepareResult(
                CharacterCreationLifestyleOutcomes.Conflict,
                load.State,
                null,
                load.Blockers.Count > 0
                    ? load.Blockers
                    : [CharacterCreationLifestylesBlockers.StaleWorkspaceRevision]);
        }

        CharacterCreationLifestylesInteractionPrepareResult result =
            _creationLifestylesPresenter.Prepare(State, input);
        if (string.Equals(
                result.Outcome,
                CharacterCreationLifestyleOutcomes.Available,
                StringComparison.Ordinal)
            && (result.State is null
                || result.PreparedPreview is null
                || !CreationLifestylesPhoneAuthority.PreparedMatches(
                    result.PreparedPreview,
                    result.State,
                    State)))
        {
            return new CharacterCreationLifestylesInteractionPrepareResult(
                CharacterCreationLifestyleOutcomes.Conflict,
                result.State,
                null,
                result.Blockers
                    .Append(CharacterCreationLifestylesBlockers.PreviewDigestMismatch)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(static blocker => blocker, StringComparer.Ordinal)
                    .ToArray());
        }
        return result;
    }

    public Task<CreationLifestylePhoneConfirmResult> ConfirmCreationLifestyleAsync(
        CharacterCreationLifestylePreparedPreview prepared,
        CancellationToken cancellationToken = default)
    {
        CharacterOverviewState originalOverview = State;
        return WithWorkspaceActivationGateAsync(
            () => ConfirmCreationLifestyleCoreAsync(prepared, originalOverview, cancellationToken),
            cancellationToken);
    }

    private async Task<CreationLifestylePhoneConfirmResult> ConfirmCreationLifestyleCoreAsync(
        CharacterCreationLifestylePreparedPreview prepared,
        CharacterOverviewState originalOverview,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        CharacterCreationLifestylesInteractionLoadResult before = await Task.Run(
            () => _creationLifestylesPresenter.Load(originalOverview), cancellationToken);
        if (before.State is not { } state
            || !CreationContactsOwnerIsCurrent(originalOverview)
            || originalOverview.DisplayOwnerContext != prepared.DisplayOwnerContext
            || !CreationLifestylesPhoneAuthority.PreparedMatches(prepared, state, State))
        {
            return new CreationLifestylePhoneConfirmResult(
                CharacterCreationLifestyleOutcomes.Conflict,
                prepared,
                null,
                null,
                false,
                before.Blockers.Count > 0
                    ? before.Blockers
                    : [CharacterCreationLifestylesBlockers.StaleWorkspaceRevision]);
        }

        var confirmation = new CharacterCreationLifestyleConfirmation(
            prepared,
            prepared.PreviewDigest,
            prepared.IdempotencyKey,
            ExplicitlyConfirmed: true);
        CharacterCreationLifestylesInteractionConfirmResult? result = null;
        Exception? ambiguousFailure = null;
        try
        {
            result = await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return _creationLifestylesPresenter.Confirm(originalOverview, confirmation);
            });
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Core may have durably checkpointed before a transport/presentation failure became
            // observable. Recover the retained key under the ORIGINAL owner, never a fresh account.
            ambiguousFailure = exception;
        }

        CharacterCreationLifestyleReceipt? receipt = result?.Receipt;
        bool recoveredByReceiptLookup = false;
        bool directlyValid = result is
        {
            Outcome: CharacterCreationLifestyleOutcomes.Applied
                or CharacterCreationLifestyleOutcomes.Replayed,
            Receipt: not null
        } && CreationLifestylesPhoneAuthority.ReceiptMatches(prepared, receipt!);
        if (!directlyValid)
        {
            CharacterCreationLifestylesInteractionReceiptLookupResult lookup;
            try
            {
                lookup = await Task.Run(() => _creationLifestylesPresenter.LookupReceipt(
                    originalOverview, prepared.IdempotencyKey));
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                lookup = new(CharacterCreationLifestyleOutcomes.Unavailable, null, null,
                    [CharacterCreationLifestylesBlockers.AuthorityUnavailable]);
            }
            if (string.Equals(
                    lookup.Outcome,
                    CharacterCreationLifestyleOutcomes.Available,
                    StringComparison.Ordinal)
                && lookup.Receipt is { } recovered
                && CreationLifestylesPhoneAuthority.ReceiptMatches(prepared, recovered))
            {
                receipt = recovered;
                recoveredByReceiptLookup = true;
            }
            else
            {
                if (lookup.Receipt is { } committed
                    && CreationLifestylesPhoneAuthority.ReceiptMatches(prepared, committed))
                {
                    receipt = committed;
                    recoveredByReceiptLookup = true;
                    return CommittedLifestylesRequireReload();
                }
                return new CreationLifestylePhoneConfirmResult(
                    result?.Outcome ?? CharacterCreationLifestyleOutcomes.Unavailable,
                    prepared,
                    result?.Receipt,
                    null,
                    false,
                    (result?.Blockers ?? [])
                        .Concat(lookup.Blockers)
                        .Append(ambiguousFailure is null
                            ? CharacterCreationLifestylesBlockers.PersistenceAuthorityRequired
                            : CharacterCreationLifestylesBlockers.AuthorityUnavailable)
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(static blocker => blocker, StringComparer.Ordinal)
                        .ToArray());
            }
        }

        try
        {
            // Reuse the owner-bound purchase refresh: exactly one shell sync,
            // without the default presenter's duplicate roster reopen.
            if (!await RefreshCreationPurchaseAsync(originalOverview, receipt!.WorkspaceId,
                    receipt.ContentRevision, receipt.SavedRevision, cancellationToken))
                return CommittedLifestylesRequireReload();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A committed receipt remains true even if refresh or cancellation fails afterwards.
            return CommittedLifestylesRequireReload();
        }
        CharacterOverviewState refreshDisplay = State;
        CharacterCreationLifestylesInteractionLoadResult refreshed;
        try
        {
            refreshed = await Task.Run(() => _creationLifestylesPresenter.Load(refreshDisplay));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return CommittedLifestylesRequireReload();
        }
        if (refreshed.State is not { } refreshedState
            || !CreationLifestylesPhoneAuthority.ReceiptMatches(prepared, receipt)
            || !CreationLifestylesPhoneAuthority.RefreshedStateMatches(
                prepared,
                receipt,
                refreshedState,
                State))
        {
            _notice = null;
            NotifyChanged();
            return new CreationLifestylePhoneConfirmResult(
                CharacterCreationLifestyleOutcomes.Conflict,
                prepared,
                receipt,
                null,
                recoveredByReceiptLookup,
                refreshed.Blockers
                    .Append(CharacterCreationLifestylesBlockers.StaleWorkspaceRevision)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(static blocker => blocker, StringComparer.Ordinal)
                    .ToArray());
        }

        try
        {
            _ = await TryRefreshWorkspaceAuthorityAsync(
                expectedWorkspaceId: receipt.WorkspaceId,
                expectedPayloadSha256: receipt.ContentDigestAfter["sha256:".Length..],
                cancellationToken,
                expectedOwner: originalOverview.DisplayOwnerContext);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return CommittedLifestylesRequireReload();
        }
        if (!CreationContactsOwnerIsCurrent(originalOverview))
            return CommittedLifestylesRequireReload();
        _notice = recoveredByReceiptLookup
            ? "Creation Lifestyle saved; the exact receipt recovered an ambiguous confirmation."
            : "Creation Lifestyle saved and atomically checkpointed.";
        NotifyChanged();
        return new CreationLifestylePhoneConfirmResult(
            recoveredByReceiptLookup
                ? CharacterCreationLifestyleOutcomes.Replayed
                : result!.Outcome,
            prepared,
            receipt,
            refreshedState,
            recoveredByReceiptLookup,
            []);

        CreationLifestylePhoneConfirmResult CommittedLifestylesRequireReload()
            => new(CharacterCreationLifestyleOutcomes.Conflict, prepared, receipt, null,
                recoveredByReceiptLookup, [CharacterCreationLifestylesBlockers.StaleWorkspaceRevision]);
    }

    public CharacterCreationFoundationResult<CharacterCreationPrerequisiteState>
        LoadCreationPrerequisite()
        // Rendering reads only an already accepted, original-owner projection.
        => _prerequisiteCachedState is { } state && IsCreationPrerequisiteStateCurrent(state)
            ? new(CharacterCreationFoundationOutcomes.Success, state, [])
            : PrerequisiteUnavailable<CharacterCreationPrerequisiteState>();

    public CharacterCreationFinalizationResult<CharacterCreationFinalizationState>
        LoadCreationFinalization()
        => LoadCreationFinalization(State);

    // Only the dashboard's Task.Run-backed projection queue calls this method.
    // Its finalizer and child-page revalidation use the same Android owner lease;
    // serialize their admission without blocking the UI or retrying Core work.
    // A canceled synchronous finalizer still owns the gate until it really exits.
    internal CharacterCreationFinalizationResult<CharacterCreationFinalizationState>
        LoadCreationFinalizationInBackground(
            CharacterOverviewState original, CancellationToken cancellationToken)
    {
        _workspaceActivationGate.Wait(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            // The original owner/display is checked after admission and again
            // after the actual read. Never replace it with a newly captured owner.
            var result = LoadCreationFinalization(original);
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
        finally
        {
            _workspaceActivationGate.Release();
        }
    }

    internal bool IsCreationFinalizationDisplayCurrent(CharacterOverviewState original)
        => !_disposed && State.Error is null
           && State.WorkspaceId == original.WorkspaceId
           && State.ContentRevision == original.ContentRevision
           && State.SavedRevision == original.SavedRevision
           && State.Profile?.Created == original.Profile?.Created
           && ReferenceEquals(State.Profile, original.Profile)
           && State.ActiveTabId == original.ActiveTabId
           && State.ActiveActionId == original.ActiveActionId
           && State.ActiveSectionId == original.ActiveSectionId
           && State.DisplayOwnerContext == original.DisplayOwnerContext
           && State.Session.OwnerContext == original.Session.OwnerContext
           && original.Session.OwnerContext == original.DisplayOwnerContext
           && IsNativePersistenceOwnerCurrent(original.DisplayOwnerContext);

    private bool CanUseLegacyFinalization(CharacterOverviewState original)
        => original.DisplayOwnerContext is null && _client is not IOwnerBoundWorkspaceMutationClient
           && _ownerBoundFinalizationService is null && _creationFinalizationService is not null;

    private CharacterCreationFinalizationResult<CharacterCreationFinalizationState>
        LoadFinalizationForDisplay(CharacterOverviewState original, CharacterWorkspaceId workspaceId)
        => original.DisplayOwnerContext is { IsValid: true } owner
            ? _ownerBoundFinalizationService?.Load(owner, new(workspaceId))
                ?? FinalizationUnavailable<CharacterCreationFinalizationState>()
            : CanUseLegacyFinalization(original)
                ? _creationFinalizationService!.Load(new(workspaceId))
                : FinalizationUnavailable<CharacterCreationFinalizationState>();

    private static CharacterCreationFinalizationResult<T> FinalizationUnavailable<T>() where T : class
        => new(CharacterCreationFinalizationOutcomes.Unavailable, null,
            [CharacterCreationFinalizationBlockers.WorkspaceUnavailable]);

    internal CharacterCreationFinalizationResult<CharacterCreationFinalizationState>
        LoadCreationFinalization(CharacterOverviewState original)
    {
        if (!IsCreationFinalizationDisplayCurrent(original)
            || original.Profile?.Created != false
            || original.WorkspaceId is not { } workspaceId)
        {
            return new CharacterCreationFinalizationResult<CharacterCreationFinalizationState>(
                CharacterCreationFinalizationOutcomes.Unavailable,
                null,
                [CharacterCreationFinalizationBlockers.WorkspaceUnavailable]);
        }

        CharacterCreationFinalizationResult<CharacterCreationFinalizationState> result =
            LoadFinalizationForDisplay(original, workspaceId);
        if (!IsCreationFinalizationDisplayCurrent(original)
            || result.Value is { } authority
               && (authority.Binding.WorkspaceId != workspaceId
                   || authority.Binding.ContentRevision != original.ContentRevision
                   || authority.Binding.SavedRevision != original.SavedRevision))
        {
            return new CharacterCreationFinalizationResult<CharacterCreationFinalizationState>(
                CharacterCreationFinalizationOutcomes.Conflict,
                null,
                [CharacterCreationFinalizationBlockers.StaleWorkspaceRevision]);
        }
        if (result.Value is { } issued)
            _finalizationLoads.GetValue(issued.Binding, _ => original);
        return result;
    }

    internal Task<CharacterCreationFinalizationReceipt?> LoadPersistedPriorityTableCreationReceiptAsync(
        CharacterOverviewState original, CancellationToken cancellationToken)
        => WithWorkspaceActivationGateAsync(() => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var receipt = LoadPersistedPriorityTableCreationReceipt(original);
            cancellationToken.ThrowIfCancellationRequested();
            return receipt;
        }, cancellationToken), cancellationToken);

    internal bool IsPersistedCreationReceiptDisplayCurrent(CharacterOverviewState original)
        => original.Profile?.Created == true && IsCreationFinalizationDisplayCurrent(original);

    private CharacterCreationFinalizationReceipt? LoadPersistedPriorityTableCreationReceipt(
        CharacterOverviewState original)
    {
        if (!IsCreationFinalizationDisplayCurrent(original)
            || original.Profile?.Created != true
            || original.WorkspaceId is not { } workspaceId)
        {
            return null;
        }

        CharacterCreationFinalizationResult<CharacterCreationFinalizationState> result =
            LoadFinalizationForDisplay(original, workspaceId);
        return !IsCreationFinalizationDisplayCurrent(original) ? null
            : CreationPriorityLegalPathProjection.ResolvePersistedPriorityTableReceipt(
            result,
            workspaceId,
            original.ContentRevision,
            original.SavedRevision);
    }

    internal bool IsCreationFinalizationStateCurrent(CharacterCreationFinalizationState state)
        => state is { CanReview: true, StartingCashSource: not null }
           && _finalizationLoads.TryGetValue(state.Binding, out var original)
           && IsCreationFinalizationDisplayCurrent(original);

    public Task<CharacterCreationFinalizationResult<CharacterCreationFinalizationReview>>
        ReviewCreationFinalizationAsync(CharacterCreationFinalizationBinding binding,
            CancellationToken cancellationToken = default)
        => Task.Run(() => ReviewCreationFinalization(binding), cancellationToken);

    public Task<CharacterCreationFinalizationResult<CharacterCreationFinalizationReview>>
        ReviewCreationFinalizationAsync(CharacterCreationFinalizationBinding binding,
            CharacterCreationStartingCashChoice startingCash, CancellationToken cancellationToken = default)
        => Task.Run(() => ReviewCreationFinalization(binding, startingCash), cancellationToken);

    public CharacterCreationFinalizationResult<CharacterCreationFinalizationReview>
        ReviewCreationFinalization(CharacterCreationFinalizationBinding binding,
            CharacterCreationStartingCashChoice? startingCash = null)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (!_finalizationLoads.TryGetValue(binding, out CharacterOverviewState? original))
            return FinalizationUnavailable<CharacterCreationFinalizationReview>();
        CharacterCreationFinalizationResult<CharacterCreationFinalizationState> load =
            LoadCreationFinalization(original);
        if (load.Value is not { CanReview: true } state
            || state.Binding != binding)
        {
            return new CharacterCreationFinalizationResult<CharacterCreationFinalizationReview>(
                CharacterCreationFinalizationOutcomes.Conflict,
                null,
                load.Blockers.Count > 0
                    ? load.Blockers
                    : [CharacterCreationFinalizationBlockers.StaleWorkspaceRevision]);
        }
        var request = new CharacterCreationFinalizationReviewRequest(binding) { StartingCash = startingCash };
        var reviewed = original.DisplayOwnerContext is { IsValid: true } owner
            ? _ownerBoundFinalizationService?.Review(owner, request)
            : CanUseLegacyFinalization(original) ? _creationFinalizationService!.Review(request) : null;
        if (!IsCreationFinalizationDisplayCurrent(original) || reviewed is null)
            return FinalizationUnavailable<CharacterCreationFinalizationReview>();
        if (reviewed.Value is { } issued)
            _finalizationReviews.GetValue(issued, _ => original);
        return reviewed;
    }

    public Task<CharacterCreationFinalizationResult<CharacterCreationFinalizationReceipt>>
        ConfirmCreationFinalizationAsync(
            CharacterCreationFinalizationReview review,
            string idempotencyKey,
            CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(review);
        // A review is an in-process intent issued for its original display.
        // Never recapture an account at button-click time or after the queue.
        if (!_finalizationReviews.TryGetValue(review, out CharacterOverviewState? original))
            return Task.FromResult(FinalizationUnavailable<CharacterCreationFinalizationReceipt>());
        return WithWorkspaceActivationGateAsync(
            () => ConfirmCreationFinalizationCoreAsync(original, review, idempotencyKey, cancellationToken),
            cancellationToken);
    }

    private async Task<CharacterCreationFinalizationResult<CharacterCreationFinalizationReceipt>>
        ConfirmCreationFinalizationCoreAsync(
            CharacterOverviewState original,
            CharacterCreationFinalizationReview review,
            string idempotencyKey,
            CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(review);
        if (!IsCreationFinalizationDisplayCurrent(original)
            || review is not { CanConfirm: true, Plan: not null }
            || State.Profile?.Created != false
            || State.WorkspaceId != review.Binding.WorkspaceId
            || State.ContentRevision != review.Binding.ContentRevision
            || State.SavedRevision != review.Binding.SavedRevision)
        {
            return new CharacterCreationFinalizationResult<CharacterCreationFinalizationReceipt>(
                CharacterCreationFinalizationOutcomes.Conflict,
                null,
                [CharacterCreationFinalizationBlockers.StaleWorkspaceRevision]);
        }

        CharacterCreationFinalizationResult<CharacterCreationFinalizationReceipt>? result = null;
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var command = new CharacterCreationFinalizationConfirmRequest(
                review.Binding,
                review.PreviewDigest,
                review.Plan.PlanDigest,
                idempotencyKey,
                ExplicitlyConfirmed: true) { StartingCash = review.Plan.StartingCash };
            // Core acquires, uses and releases its thread-affine owner lease
            // inside this one synchronous worker delegate, never on the UI thread.
            result = await Task.Run(() =>
                original.DisplayOwnerContext is { IsValid: true } owner
                    ? _ownerBoundFinalizationService?.Confirm(owner, command)
                    : CanUseLegacyFinalization(original) ? _creationFinalizationService!.Confirm(command) : null,
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A durable atomic commit may have completed before its result reached this
            // boundary. Recover only the exact retained idempotency key; never retry with
            // a new command identity.
        }

        CharacterCreationFinalizationReceipt? receipt = result?.Value;
        if (receipt is null
            || result!.Outcome is not (CharacterCreationFinalizationOutcomes.Applied
                or CharacterCreationFinalizationOutcomes.Replayed))
        {
            CharacterCreationFinalizationResult<CharacterCreationFinalizationReceipt> lookup;
            try
            {
                var query = new CharacterCreationFinalizationReceiptLookupRequest(review.Binding.WorkspaceId, idempotencyKey);
                // A canceled caller cannot prevent observing a possibly committed
                // receipt. This is a scoped read only, never a write retry.
                lookup = await Task.Run(() =>
                    original.DisplayOwnerContext is { IsValid: true } owner
                        ? _ownerBoundFinalizationService?.LookupReceipt(owner, query)
                            ?? FinalizationUnavailable<CharacterCreationFinalizationReceipt>()
                        : CanUseLegacyFinalization(original) ? _creationFinalizationService!.LookupReceipt(query)
                            : FinalizationUnavailable<CharacterCreationFinalizationReceipt>());
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            { return result ?? FinalizationUnavailable<CharacterCreationFinalizationReceipt>(); }
            if (lookup.Outcome != CharacterCreationFinalizationOutcomes.Replayed
                || lookup.Value is null)
                return result ?? lookup;
            result = lookup;
            receipt = lookup.Value;
        }

        _finalizationReceipts.GetValue(receipt, _ => original);
        try
        {
            if (!IsNativePersistenceOwnerCurrent(original.DisplayOwnerContext))
                return CommittedNeedsReopen();
            if (original.DisplayOwnerContext is { } owner)
            {
                if (_presenter is not IOwnerBoundWorkspaceRefreshPresenter bound)
                    return CommittedNeedsReopen();
                await bound.LoadAsync(owner, receipt.WorkspaceId, cancellationToken);
            }
            else await _presenter.LoadAsync(receipt.WorkspaceId, cancellationToken);
            if (!IsCreationFinalizationReceiptCurrent(receipt)) return CommittedNeedsReopen();
            await SyncShellAsync(cancellationToken);
            if (!IsCreationFinalizationReceiptCurrent(receipt)) return CommittedNeedsReopen();
            _notice = CreationAllocationStrings.Get("Finalization.Reopened",
                "Your saved runner has reopened in Career mode.");
            NotifyChanged();
            if (!IsCreationFinalizationReceiptCurrent(receipt)) return CommittedNeedsReopen();
            return new(result!.Outcome, receipt, []);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Cancellation, changed accounts, reload and subscriber failures after
            // a known commit cannot erase the receipt or replay the mutation.
            return CommittedNeedsReopen();
        }
        CharacterCreationFinalizationResult<CharacterCreationFinalizationReceipt> CommittedNeedsReopen()
            => new(result!.Outcome, receipt, [CharacterCreationFinalizationBlockers.PostCommitReopenRequired]);
    }

    internal bool IsCreationFinalizationReviewCurrent(CharacterCreationFinalizationReview review)
        => _finalizationReviews.TryGetValue(review, out var original)
           && IsCreationFinalizationDisplayCurrent(original);

    internal bool IsCreationFinalizationReceiptCurrent(CharacterCreationFinalizationReceipt receipt)
        => CanDisplayCreationFinalizationReceipt(receipt)
           && State.Error is null && State.Profile?.Created == true
           && State.WorkspaceId == receipt.WorkspaceId
           && State.ContentRevision == receipt.ContentRevision
           && State.SavedRevision == receipt.SavedRevision;

    internal bool CanDisplayCreationFinalizationReceipt(CharacterCreationFinalizationReceipt receipt)
        => _finalizationReceipts.TryGetValue(receipt, out var original)
           && IsNativePersistenceOwnerCurrent(original.DisplayOwnerContext)
           && State.DisplayOwnerContext == original.DisplayOwnerContext
           && State.Session.OwnerContext == original.DisplayOwnerContext;

    internal Task<CharacterCreationFoundationResult<CharacterCreationPrerequisitePreview>>
        PreviewCreationPrerequisiteAsync(
            CharacterCreationPrerequisiteBinding binding,
            IReadOnlyDictionary<string, string> assignments,
            CreationPrerequisitePhoneSelections selections,
            CancellationToken cancellationToken = default,
            Func<bool>? isCurrentEditor = null)
        => PreviewIssuedCreationPrerequisiteAsync(binding, assignments, selections, cancellationToken, isCurrentEditor);

    internal Task<CreationPrerequisitePhoneConfirmResult>
        ConfirmCreationPrerequisiteAsync(
            CharacterCreationPrerequisitePreview preview,
            IReadOnlyDictionary<string, string> assignments,
            CreationPrerequisitePhoneSelections selections,
            CancellationToken cancellationToken = default,
            Func<bool>? isCurrentPreview = null)
        => ConfirmIssuedCreationPrerequisiteAsync(
            preview, assignments, selections, cancellationToken, isCurrentPreview);



    internal bool IsCreationCatalogDisplayCurrent(CharacterOverviewState original)
        => original.Profile?.Created == false
           && original.DisplayOwnerContext is { IsValid: true }
           && original.Session.OwnerContext == original.DisplayOwnerContext
           && IsNativeEditDisplayCurrent(original);

    internal bool IsCreationQualitiesOwnerCurrent(OwnerContextStamp? original)
        => original is { IsValid: true } && IsNativePersistenceOwnerCurrent(original)
           && State.DisplayOwnerContext == original && State.Session.OwnerContext == original;

    internal Task<CharacterCreationFoundationResult<CharacterCreationQualitiesState>>
        LoadCreationQualitiesForDisplayAsync(
            CharacterOverviewState original, CancellationToken cancellationToken)
        => WithWorkspaceActivationGateAsync(
            () => Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsCreationCatalogDisplayCurrent(original))
                    return QualitiesDisplayUnavailable();
                return ReadCreationAuthority(original,
                    () => LoadCreationQualities(original), cancellationToken);
            }, cancellationToken), cancellationToken);

    private static CharacterCreationFoundationResult<CharacterCreationQualitiesState> QualitiesDisplayUnavailable()
        => new(CharacterCreationFoundationOutcomes.Conflict, null,
            [CharacterCreationQualitiesBlockers.RevisionConflict]);

    internal async Task<Page?> PrepareCreationAfterQualitiesPageAsync(
        CharacterOverviewState display, CancellationToken cancellationToken)
    {
        if (!IsCreationCatalogDisplayCurrent(display)) return null;
        var magic = await LoadCreationMagicResonanceForDisplayAsync(display, cancellationToken);
        var talent = await Task.Run(() =>
            magic.Outcome == CharacterCreationFoundationOutcomes.Success
                && CreationMagicResonancePhoneAuthority.TryProjectForOverview(magic.Value, display, out var editor)
                    ? editor!.Talent.Kind : null, cancellationToken);
        if (!IsCreationCatalogDisplayCurrent(display)) return null;
        if (talent is null)
        {
            // An earlier Attributes save can invalidate the binding of otherwise
            // unchanged Magic choices. Use Core's explicit re-review, never infer
            // Mundane from an unavailable editor or discard the historical draft.
            var review = await LoadCreationMagicReReviewForDisplayAsync(display, cancellationToken);
            return IsCreationCatalogDisplayCurrent(display)
                && review is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } state }
                && IsCreationMagicReReviewCurrent(state)
                ? new CreationMagicReReviewPage(this, state) : null;
        }
        // Only the exact Core talent makes Magic inapplicable. Missing authority
        // is not evidence of a mundane runner and must not skip a required step.
        if (talent != CharacterCreationMagicResonanceKinds.Mundane)
            return new CreationMagicResonancePage(this, display, magic);
        return await PrepareCreationResourcesPageAsync(display, cancellationToken);
    }

    internal async Task<Page?> PrepareCreationAfterMagicPageAsync(CharacterOverviewState display,
        CharacterCreationMagicResonanceCheckpoint checkpoint, CancellationToken cancellationToken)
    {
        var loaded = await LoadCreationMagicResonanceForDisplayAsync(display, cancellationToken);
        bool saved = await Task.Run(() => loaded.Outcome == CharacterCreationFoundationOutcomes.Success
            && CreationMagicResonancePhoneAuthority.SavedCheckpointMatches(checkpoint, loaded.Value, display), cancellationToken);
        if (!saved || !IsCreationCatalogDisplayCurrent(display)) return null;
        return await PrepareCreationResourcesPageAsync(display, cancellationToken);
    }

    private async Task<Page?> PrepareCreationResourcesPageAsync(
        CharacterOverviewState display, CancellationToken cancellationToken)
    {
        if (_creationResourcesPresenter is null) return null;
        var resources = await WithWorkspaceActivationGateAsync(() => Task.Run(() =>
            ReadCreationAuthority(display, () =>
            {
                var load = _creationResourcesPresenter.Load(display);
                return load.Outcome == CharacterCreationResourcesOutcomes.Available
                    && load.State is { } state && CreationResourcesPhoneAuthority.IsReady(state, display)
                        ? state : null;
            }, cancellationToken), cancellationToken), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return resources is not null && IsCreationCatalogDisplayCurrent(display)
            ? new CreationResourcesPage(this, _creationResourcesPresenter, _presenter, _creationGearPresenter, resources)
            : null;
    }

    internal Task<(CharacterCreationGearInteractionLoadResult Load, bool Ready)>
        LoadCreationGearForDisplayAsync(ICharacterCreationGearInteractionPresenter gear,
            CharacterOverviewState original, CancellationToken cancellationToken)
        => WithWorkspaceActivationGateAsync(
            () => Task.Run(() =>
            {
                if (!IsCreationCatalogDisplayCurrent(original)) return GearDisplayUnavailable();
                try
                {
                    return ReadCreationAuthority(original, () =>
                    {
                        var load = gear.Load(original);
                        // Catalog validation stays off UI; Core alone owns its lease.
                        bool ready = load.State is { } state && CreationGearPhoneAuthority.IsReady(state, original);
                        return (load, ready);
                    }, cancellationToken);
                }
                catch (InvalidOperationException) when (!IsCreationCatalogDisplayCurrent(original))
                { return GearDisplayUnavailable(); }
            }, cancellationToken), cancellationToken);

    private static (CharacterCreationGearInteractionLoadResult Load, bool Ready) GearDisplayUnavailable()
        => (new(CharacterCreationGearOutcomes.Blocked, null,
            [CharacterCreationGearInteractionBlockers.BindingMismatch]), false);

    public CharacterCreationFoundationResult<CharacterCreationQualitiesState>
        LoadCreationQualities(CharacterOverviewState? display = null)
    {
        CharacterOverviewState original = display ?? State;
        if (!IsCreationCatalogDisplayCurrent(original)
            || original.WorkspaceId is not { } workspaceId
            || original.DisplayOwnerContext is not { } owner)
        {
            return new(
                CharacterCreationFoundationOutcomes.Blocked,
                null,
                [CharacterCreationQualitiesBlockers.RevisionConflict]);
        }
        if (_ownerBoundQualitiesService is null)
        {
            return new(
                CharacterCreationFoundationOutcomes.Blocked,
                null,
                [CharacterCreationQualitiesBlockers.AuthorityUnavailable]);
        }
        CharacterCreationFoundationResult<CharacterCreationQualitiesState> result =
            _ownerBoundQualitiesService.Load(owner, new(workspaceId));
        return !IsCreationCatalogDisplayCurrent(original) || result.Value is { } state
               && !CreationQualitiesPhoneAuthority.MatchesOverview(state, original)
            ? new(
                CharacterCreationFoundationOutcomes.Conflict,
                null,
                [CharacterCreationQualitiesBlockers.RevisionConflict])
            : result;
    }

    internal CharacterCreationFoundationResult<CharacterCreationQualitiesPreview>
        PreviewCreationQualities(
            CharacterCreationQualitiesBinding binding,
            IReadOnlyList<string> selectedOptionIds,
            CharacterOverviewState? display = null)
    {
        CharacterOverviewState original = display ?? State;
        CharacterCreationFoundationResult<CharacterCreationQualitiesState> live =
            LoadCreationQualities(original);
        if (_ownerBoundQualitiesService is null
            || !IsCreationCatalogDisplayCurrent(original)
            || original.DisplayOwnerContext is not { } owner
            || live.Value is not { } state
            || !CreationQualitiesPhoneAuthority.IsReady(state, original)
            || !CreationQualitiesPhoneAuthority.BindingEquals(binding, state.Binding))
        {
            return new(
                CharacterCreationFoundationOutcomes.Conflict,
                null,
                [CharacterCreationQualitiesBlockers.RevisionConflict]);
        }
        var result = _ownerBoundQualitiesService.Preview(owner, new(
            binding,
            selectedOptionIds.OrderBy(static item => item, StringComparer.Ordinal).ToArray()));
        return IsCreationCatalogDisplayCurrent(original) ? result
            : new(CharacterCreationFoundationOutcomes.Conflict, null, [CharacterCreationQualitiesBlockers.RevisionConflict]);
    }

    internal Task<CreationQualitiesPhoneConfirmResult>
        ConfirmCreationQualitiesAsync(
            CharacterCreationQualitiesCheckpoint checkpoint,
            CancellationToken cancellationToken = default,
            CharacterOverviewState? display = null)
    {
        // Capture before waiting for the activation gate; a queued command may
        // never borrow the owner displayed after an A -> B -> A transition.
        CharacterOverviewState original = display ?? State;
        return WithWorkspaceActivationGateAsync(
            () => ConfirmCreationQualitiesCoreAsync(checkpoint, original, cancellationToken),
            cancellationToken);
    }

    private async Task<CreationQualitiesPhoneConfirmResult>
        ConfirmCreationQualitiesCoreAsync(
            CharacterCreationQualitiesCheckpoint checkpoint,
            CharacterOverviewState beforeActivation,
            CancellationToken cancellationToken,
            string? historicalReceiptDigest = null)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        if (_ownerBoundQualitiesService is not { } service
            || !IsCreationCatalogDisplayCurrent(beforeActivation)
            || beforeActivation.DisplayOwnerContext is not { } owner
            || checkpoint.Phase != CharacterCreationQualitiesCheckpointPhase.Applying
            || !checkpoint.IsStructurallyValid()
            || !checkpoint.OwnsRecoveryRevision(beforeActivation))
        {
            return new(
                CreationQualitiesPhoneOutcomes.RejectedBeforeMutation,
                null,
                null,
                [CharacterCreationQualitiesBlockers.RevisionConflict],
                MutationOutcomeKnown: true);
        }

        CharacterCreationFoundationResult<CharacterCreationQualitiesDraftReceipt> confirmed;
        int entered = 0;
        try
        {
            confirmed = await Task.Run(() =>
            {
                Interlocked.Exchange(ref entered, 1);
                if (historicalReceiptDigest is not null)
                    return service is IOwnerBoundCharacterCreationQualitiesReReviewService reReview
                        ? reReview.ConfirmReReview(owner, new(checkpoint.Preview.Binding,
                            historicalReceiptDigest, checkpoint.SelectedOptionIds, checkpoint.Preview.PreviewDigest,
                            checkpoint.IdempotencyKey, checkpoint.TransactionId, true))
                        : new(CharacterCreationFoundationOutcomes.Blocked, null,
                            [CharacterCreationQualitiesBlockers.DraftInvalid]);
                return service.Confirm(owner, new(
                checkpoint.Preview.Binding,
                checkpoint.SelectedOptionIds,
                checkpoint.Preview.PreviewDigest,
                checkpoint.IdempotencyKey,
                checkpoint.TransactionId,
                ExplicitlyConfirmed: true));
            }, cancellationToken);
        }
        catch (OperationCanceledException) when (Volatile.Read(ref entered) == 0)
        {
            throw;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return UnknownQualitiesOutcome();
        }

        // A metadata writer may take the owner gate between Confirm and its
        // readback. Schedule only the reads, always under the captured owner.
        // The committed revision can legitimately be newer than the display.
        async Task<CharacterCreationFoundationResult<CharacterCreationQualitiesState>> ReadBackAsync(
            Func<CharacterCreationFoundationResult<CharacterCreationQualitiesState>> load)
        {
            try
            {
                if (!IsCreationQualitiesOwnerCurrent(owner)) return QualitiesDisplayUnavailable();
                var result = _damageJournalOwnerAccessor is AndroidAccountOwnerContextAccessor androidOwner
                    ? await androidOwner.RunReadAsync(owner, load, cancellationToken)
                    : await Task.Run(load, cancellationToken);
                return IsCreationQualitiesOwnerCurrent(owner) ? result : QualitiesDisplayUnavailable();
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                return QualitiesDisplayUnavailable();
            }
        }

        if (!string.Equals(
                confirmed.Outcome,
                CharacterCreationFoundationOutcomes.Success,
                StringComparison.Ordinal)
            || confirmed.Value is not { } receipt)
        {
            CharacterCreationFoundationResult<CharacterCreationQualitiesState> observed =
                await ReadBackAsync(() => service.Load(owner, new(checkpoint.Preview.Binding.WorkspaceId)));
            if (observed.Value is { } unchanged
                && CreationQualitiesPhoneAuthority.BindingEquals(
                    unchanged.Binding,
                    checkpoint.Preview.Binding)
                && beforeActivation.ContentRevision == checkpoint.Preview.Binding.ContentRevision
                && beforeActivation.SavedRevision == checkpoint.Preview.Binding.SavedRevision)
            {
                return new(
                    CreationQualitiesPhoneOutcomes.RejectedBeforeMutation,
                    null,
                    unchanged,
                    confirmed.Blockers,
                    MutationOutcomeKnown: true);
            }
            return UnknownQualitiesOutcome(confirmed.Blockers);
        }

        CharacterCreationFoundationResult<CharacterCreationQualitiesState> committed =
            await ReadBackAsync(() => service.Load(owner, new(receipt.WorkspaceId)));
        if (committed.Value is not { } committedState
            || !CreationQualitiesPhoneAuthority.ReceiptMatchesPersistedState(
                checkpoint,
                receipt,
                committedState))
        {
            return UnknownQualitiesOutcome(
                committed.Blockers.Append(CharacterCreationQualitiesBlockers.DraftInvalid));
        }

        try
        {
            if (!IsNativePersistenceOwnerCurrent(owner)
                || _presenter is not IOwnerBoundWorkspaceRefreshPresenter bound)
                throw new InvalidOperationException("The original Qualities owner is no longer current.");
            await bound.LoadAsync(owner, receipt.WorkspaceId, cancellationToken);
            if (!IsNativePersistenceOwnerCurrent(owner))
                throw new InvalidOperationException("The Qualities owner changed during refresh.");
            await SyncShellAsync(cancellationToken);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (IsCreationQualitiesOwnerCurrent(owner))
            {
                _notice = "Qualities draft saved. Reopen the character to refresh the phone view.";
                NotifyChanged();
            }
            return new(
                CreationQualitiesPhoneOutcomes.Applied,
                receipt,
                committedState,
                [CreationQualitiesPhoneBlockers.PostCommitRefreshRequired],
                MutationOutcomeKnown: true);
        }

        var currentDisplay = State;
        CharacterCreationFoundationResult<CharacterCreationQualitiesState> refreshed =
            await ReadBackAsync(() => LoadCreationQualities(currentDisplay));
        if (!IsNativePersistenceOwnerCurrent(owner)
            || State.DisplayOwnerContext != owner || State.Session.OwnerContext != owner
            || refreshed.Value is not { } refreshedState
            || !CreationQualitiesPhoneAuthority.ReceiptMatches(
                checkpoint,
                receipt,
                refreshedState,
                State))
        {
            if (IsCreationQualitiesOwnerCurrent(owner))
            {
                _notice = "Qualities draft saved. Reopen the character to refresh the phone view.";
                NotifyChanged();
            }
            return new(
                CreationQualitiesPhoneOutcomes.Applied,
                receipt,
                committedState,
                refreshed.Blockers
                    .Append(CreationQualitiesPhoneBlockers.PostCommitRefreshRequired)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(static item => item, StringComparer.Ordinal)
                    .ToArray(),
                MutationOutcomeKnown: true);
        }

        _notice = CreationFlowStrings.Get("Qualities.Receipt.Safe",
            "Your choices are saved. Their effects are applied when you finish creating your runner.");
        NotifyChanged();
        return new(
            CreationQualitiesPhoneOutcomes.Applied,
            receipt,
            refreshedState,
            [],
            MutationOutcomeKnown: true);
    }

    private static CreationQualitiesPhoneConfirmResult UnknownQualitiesOutcome(
        IEnumerable<string>? blockers = null)
        => new(
            CreationQualitiesPhoneOutcomes.OutcomeUnknown,
            null,
            null,
            (blockers ?? [])
                .Append(CreationQualitiesPhoneBlockers.OutcomeUnknown)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(static item => item, StringComparer.Ordinal)
                .ToArray(),
            MutationOutcomeKnown: false);

    internal bool IsCreationMagicOwnerCurrent(OwnerContextStamp? original)
        => original is { IsValid: true } && IsNativePersistenceOwnerCurrent(original)
           && State.DisplayOwnerContext == original && State.Session.OwnerContext == original;

    private sealed class DisplayBoundMagicResonanceService(
        IOwnerBoundCharacterCreationMagicResonanceService service,
        OwnerContextStamp original) : ICharacterCreationMagicResonanceService
    {
        public CharacterCreationFoundationResult<CharacterCreationMagicResonanceState> Load(
            CharacterCreationMagicResonanceLoadRequest request) => service.Load(original, request);
        public CharacterCreationFoundationResult<CharacterCreationMagicResonancePreview> Preview(
            CharacterCreationMagicResonancePreviewRequest request) => service.Preview(original, request);
        public CharacterCreationFoundationResult<CharacterCreationMagicResonanceReceipt> Confirm(
            CharacterCreationMagicResonanceConfirmRequest request) => service.Confirm(original, request);
    }

    public CharacterCreationFoundationResult<CharacterCreationMagicResonanceState>
        LoadCreationMagicResonance(CharacterOverviewState? display = null)
    {
        CharacterOverviewState original = display ?? State;
        if (!IsCreationCatalogDisplayCurrent(original)
            || original.WorkspaceId is not { } workspaceId
            || original.DisplayOwnerContext is not { } owner)
        {
            return new(
                CharacterCreationFoundationOutcomes.Blocked,
                null,
                [CharacterCreationMagicResonanceBlockers.WorkspaceUnavailable]);
        }
        if (_ownerBoundMagicResonanceService is null)
        {
            return new(
                CharacterCreationFoundationOutcomes.Blocked,
                null,
                [CharacterCreationMagicResonanceBlockers.AuthorityUnavailable]);
        }
        CharacterCreationFoundationResult<CharacterCreationMagicResonanceState> result =
            _ownerBoundMagicResonanceService.Load(owner, new(workspaceId));
        return !IsCreationCatalogDisplayCurrent(original) || result.Value is { } state
               && !CreationMagicResonancePhoneAuthority.MatchesOverview(state, original)
            ? new(
                CharacterCreationFoundationOutcomes.Conflict,
                null,
                [CharacterCreationMagicResonanceBlockers.StaleWorkspaceRevision])
            : result;
    }

    internal Task<CharacterCreationFoundationResult<CharacterCreationMagicResonanceState>>
        LoadCreationMagicResonanceForDisplayAsync(CharacterOverviewState original, CancellationToken token)
        => WithCreationMagicReadAsync(original, () => LoadCreationMagicResonance(original), token);

    internal Task<CharacterCreationMagicResonanceReview> ReviewCreationMagicResonanceForDisplayAsync(
        CharacterOverviewState original, CharacterCreationMagicResonanceEditorState editor,
        CharacterCreationMagicResonanceDesktopDraft draft, CancellationToken token = default)
        => WithCreationMagicReadAsync(original, () => ReviewCreationMagicResonance(editor, draft, original), token);

    private Task<T> WithCreationMagicReadAsync<T>(CharacterOverviewState original, Func<T> read,
        CancellationToken token)
        => WithWorkspaceActivationGateAsync(() => Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            if (!IsCreationCatalogDisplayCurrent(original))
                throw new InvalidOperationException(CharacterCreationMagicResonanceBlockers.StaleWorkspaceRevision);
            // The explicit-owner Core companion owns its synchronous lease.
            T result = read();
            token.ThrowIfCancellationRequested();
            if (!IsCreationCatalogDisplayCurrent(original))
                throw new InvalidOperationException(CharacterCreationMagicResonanceBlockers.StaleWorkspaceRevision);
            return result;
        }, token), token);

    internal CharacterCreationMagicResonanceReview ReviewCreationMagicResonance(
        CharacterCreationMagicResonanceEditorState expectedEditor,
        CharacterCreationMagicResonanceDesktopDraft draft,
        CharacterOverviewState? display = null)
    {
        ArgumentNullException.ThrowIfNull(expectedEditor);
        ArgumentNullException.ThrowIfNull(draft);
        CharacterOverviewState original = display ?? State;
        CharacterCreationFoundationResult<CharacterCreationMagicResonanceState> live =
            LoadCreationMagicResonance(original);
        if (_ownerBoundMagicResonanceService is null
            || !IsCreationCatalogDisplayCurrent(original)
            || original.DisplayOwnerContext is not { } owner
            || live.Value is not { } state
            || !CreationMagicResonancePhoneAuthority.TryProjectForOverview(
                state, original,
                out CharacterCreationMagicResonanceEditorState? editor)
            || editor is null
            || !CreationMagicResonancePhoneAuthority.EditorEquals(
                expectedEditor,
                editor))
        {
            throw new InvalidOperationException(
                CharacterCreationMagicResonanceBlockers.StaleWorkspaceRevision);
        }
        return CharacterCreationMagicResonanceWorkflow.Review(
            new DisplayBoundMagicResonanceService(_ownerBoundMagicResonanceService, owner),
            editor,
            draft);
    }

    internal async Task<CreationMagicResonancePhoneConfirmResult>
        ConfirmCreationMagicResonanceAsync(
            CharacterCreationMagicResonanceCheckpoint checkpoint,
            CancellationToken cancellationToken = default,
            CharacterOverviewState? display = null)
    {
        CharacterOverviewState original = display ?? State;
        return await WithWorkspaceActivationGateAsync(
            () => ConfirmCreationMagicResonanceCoreAsync(
                checkpoint,
                original,
                cancellationToken),
            cancellationToken);
    }

    private async Task<CreationMagicResonancePhoneConfirmResult>
        ConfirmCreationMagicResonanceCoreAsync(
            CharacterCreationMagicResonanceCheckpoint checkpoint,
            CharacterOverviewState beforeActivation,
            CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        if (_ownerBoundMagicResonanceService is null
            || !IsCreationCatalogDisplayCurrent(beforeActivation)
            || beforeActivation.DisplayOwnerContext is not { } owner
            || checkpoint.Phase !=
            CharacterCreationMagicResonanceCheckpointPhase.Confirming
            || !checkpoint.IsStructurallyValid()
            || !checkpoint.OwnsRecoveryRevision(beforeActivation))
        {
            return new(
                CreationMagicResonancePhoneOutcomes.RejectedBeforeMutation,
                null,
                [CharacterCreationMagicResonanceBlockers.StaleWorkspaceRevision],
                MutationOutcomeKnown: true);
        }

        CharacterCreationMagicResonanceConfirmation confirmation;
        int entered = 0;
        try
        {
            confirmation = await Task.Run(() =>
            {
                Interlocked.Exchange(ref entered, 1);
                return CharacterCreationMagicResonanceWorkflow.Confirm(
                    new DisplayBoundMagicResonanceService(_ownerBoundMagicResonanceService, owner),
                    checkpoint.Review,
                    checkpoint.IdempotencyKey,
                    explicitlyConfirmed: true);
            }, cancellationToken);
        }
        catch (OperationCanceledException) when (Volatile.Read(ref entered) == 0)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Keep the identical command for original-owner recovery; never
            // infer a failed mutation from a read of another partition.
            return UnknownMagicResonanceOutcome([exception.Message]);
        }

        if (!CreationMagicResonancePhoneAuthority.ConfirmationMatches(
                checkpoint.Review,
                checkpoint.IdempotencyKey,
                confirmation))
        {
            return UnknownMagicResonanceOutcome(
                [CharacterCreationMagicResonanceBlockers.DraftInvalid]);
        }

        if (!IsCreationMagicOwnerCurrent(owner))
            return new(CreationMagicResonancePhoneOutcomes.Applied, confirmation,
                [CreationMagicResonancePhoneBlockers.PostCommitRefreshRequired], MutationOutcomeKnown: true);

        try
        {
            await _presenter.LoadAsync(
                confirmation.Receipt.WorkspaceId,
                cancellationToken);
            await SyncShellAsync(cancellationToken);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (IsCreationMagicOwnerCurrent(owner))
            {
                _notice = "Magic/Resonance draft saved. Reopen the character to refresh the phone view.";
                NotifyChanged();
            }
            return new(
                CreationMagicResonancePhoneOutcomes.Applied,
                confirmation,
                [CreationMagicResonancePhoneBlockers.PostCommitRefreshRequired],
                MutationOutcomeKnown: true);
        }

        if (!IsCreationMagicOwnerCurrent(owner)
            || !CreationMagicResonancePhoneAuthority.OverviewMatchesReceipt(
                State,
                confirmation.Receipt))
        {
            if (IsCreationMagicOwnerCurrent(owner))
            {
                _notice = "Magic/Resonance draft saved. Reopen the character to refresh the phone view.";
                NotifyChanged();
            }
            return new(
                CreationMagicResonancePhoneOutcomes.Applied,
                confirmation,
                [CreationMagicResonancePhoneBlockers.PostCommitRefreshRequired],
                MutationOutcomeKnown: true);
        }

        _notice = CreationFlowStrings.Get("Magic.Receipt.Safe",
            "Your choices are saved. They take effect when you finish character creation.");
        NotifyChanged();
        return new(
            CreationMagicResonancePhoneOutcomes.Applied,
            confirmation,
            [],
            MutationOutcomeKnown: true);
    }

    private static CreationMagicResonancePhoneConfirmResult
        UnknownMagicResonanceOutcome(IEnumerable<string>? blockers = null)
        => new(
            CreationMagicResonancePhoneOutcomes.OutcomeUnknown,
            null,
            (blockers ?? [])
                .Where(static blocker => !string.IsNullOrWhiteSpace(blocker))
                .Append(CreationMagicResonancePhoneBlockers.OutcomeUnknown)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(static blocker => blocker, StringComparer.Ordinal)
                .ToArray(),
            MutationOutcomeKnown: false);

    public CharacterCreationFoundationInteractionLoadResult LoadCreationFoundation()
        => _foundationInteractionPresenter.Load(State);

    internal bool CanOpenSr5LifeModuleOrigin()
        => _originLifeModuleRuntime is not null
           && IsLifeModuleDashboardCurrent(State)
           && State.Profile?.Created == false
           && State.WorkspaceId is { } workspaceId
           && State.CreationWizard is { } wizard
           && string.Equals(wizard.BuildMethod, CharacterCreationBuildMethods.LifeModules, StringComparison.Ordinal)
           && State.CreationFoundation is { } foundation
           && string.Equals(foundation.RulesetId, "sr5", StringComparison.Ordinal)
           && string.Equals(foundation.BuildMethod, CharacterCreationBuildMethods.LifeModules, StringComparison.Ordinal)
           && foundation.Binding.WorkspaceId == workspaceId
           && foundation.Binding.ContentRevision == State.ContentRevision
           && foundation.Binding.SavedRevision == State.SavedRevision
           && !foundation.CharacterCreated;

    internal async Task<OriginDossierLifeModulePhoneResult> OpenSr5LifeModuleOriginAsync(
        CancellationToken cancellationToken = default)
    {
        var original = State;
        _lifeSuggestionCheckpoint = null;
        if (!CanOpenSr5LifeModuleOrigin() || original.WorkspaceId is not { } workspaceId
            || original.DisplayOwnerContext is not { IsValid: true } owner)
        {
            return new OriginDossierLifeModulePhoneResult(
                LifeModuleOriginDossierOutcomes.Blocked,
                null,
                ["sr5-life-module-origin-authority-unavailable"]);
        }

        OriginDossierLifeModulePhoneResult result = await _originLifeModuleRuntime!
            .OpenAsync(owner, workspaceId.Value, cancellationToken);
        return await BindCurrentLifeModuleBudgetAsync(original, result);
    }

    internal async Task<OriginDossierLifeModulePhoneResult> PrepareSr5LifeModuleOriginAsync(
        string choiceId,
        CancellationToken cancellationToken = default,
        IReadOnlyDictionary<string, string>? followUpValues = null)
    {
        var original = State;
        _lifeSuggestionCheckpoint = null;
        if (!CanOpenSr5LifeModuleOrigin() || original.WorkspaceId is not { } workspaceId
            || original.DisplayOwnerContext is not { IsValid: true } owner)
        {
            return new OriginDossierLifeModulePhoneResult(
                LifeModuleOriginDossierOutcomes.Blocked,
                null,
                ["sr5-life-module-origin-authority-unavailable"]);
        }

        OriginDossierLifeModulePhoneResult result = await _originLifeModuleRuntime!
            .PrepareAsync(owner, workspaceId.Value, choiceId, cancellationToken, followUpValues);
        return await BindCurrentLifeModuleBudgetAsync(original, result);
    }

    private async Task<OriginDossierLifeModulePhoneResult> BindCurrentLifeModuleBudgetAsync(
        CharacterOverviewState original, OriginDossierLifeModulePhoneResult result)
    {
        if (!IsNativeEditDisplayCurrent(original))
            return new(LifeModuleOriginDossierOutcomes.Blocked, null, [LifeModuleOriginDossierBlockers.WorkspaceStale]);
        if (!result.IsSuccess || result.State is not { } decision)
            return result;

        if (_lifeModuleFinalizationService is not { } service || original.DisplayOwnerContext is not { } owner
            || original.WorkspaceId is not { } id)
            return new(LifeModuleOriginDossierOutcomes.Blocked, null, [LifeModuleOriginDossierBlockers.AuthorityInvalid]);
        var loaded = await ReadOriginBookAsync(owner, () => service.Load(owner, id), default);
        if (!string.Equals(
                loaded.Outcome,
                CharacterCreationFoundationOutcomes.Success,
                StringComparison.Ordinal)
            || !IsNativeEditDisplayCurrent(original)
            || loaded.Value is not { } foundation
            || foundation.SnapshotDigest != original.CreationFoundation?.SnapshotDigest
            || foundation.Binding.WorkspaceId.Value != decision.WorkspaceId
            || foundation.Binding.ContentRevision != decision.WorkspaceRevision
            || !OriginDossierLifeModulePhoneRuntime.MatchesFoundationDigest(
                foundation.Binding.RawCharacterXmlDigest,
                result.BoundContentDigest)
            || !OriginDossierLifeModulePhoneRuntime.MatchesFoundationDigest(
                foundation.Binding.SourceDigest,
                result.BoundSourceDigest)
            || string.IsNullOrWhiteSpace(result.BoundMechanicsSnapshotDigest)
            || string.IsNullOrWhiteSpace(foundation.SnapshotDigest)
            || !string.Equals(
                foundation.LifeModuleBudget.BudgetId,
                CharacterCreationBudgetIds.LifeModules,
                StringComparison.Ordinal)
            || !foundation.LifeModuleBudget.IsExact
            || foundation.LifeModuleBudget.Blockers.Count != 0)
        {
            return new OriginDossierLifeModulePhoneResult(
                LifeModuleOriginDossierOutcomes.Blocked,
                null,
                loaded.Blockers
                    .Append("sr5-life-module-budget-authority-unavailable")
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(static blocker => blocker, StringComparer.Ordinal)
                    .ToArray());
        }

        _lifeSuggestionCheckpoint = result.StoryCheckpoint;
        _lifeSuggestionFoundationDigest = foundation.SnapshotDigest;
        return result with
        {
            LifeModuleBudget = foundation.LifeModuleBudget,
            FoundationSnapshotDigest = foundation.SnapshotDigest
        };
    }

    internal async Task<OriginDossierLifeModulePhoneResult> ConfirmSr5LifeModuleOriginAsync(
        string choiceId,
        string previewDigest,
        CancellationToken cancellationToken = default)
    {
        var original = State;
        _lifeSuggestionCheckpoint = null;
        if (!CanOpenSr5LifeModuleOrigin() || original.WorkspaceId is not { } workspaceId
            || original.DisplayOwnerContext is not { IsValid: true } owner)
        {
            return new OriginDossierLifeModulePhoneResult(
                "blocked",
                null,
                ["sr5-life-module-origin-authority-unavailable"]);
        }
        OriginDossierLifeModulePhoneResult result = await _originLifeModuleRuntime!
            .ConfirmAsync(owner, workspaceId.Value, choiceId, previewDigest, cancellationToken,
                (before, advance) => Task.Run(() =>
                {
                    if (_originBookReadings is not { } store) return;
                    if (!TryAcquireDamageJournalOwner(owner, workspaceId, out var lease))
                        throw new OperationCanceledException("The story owner changed.");
                    using (lease)
                    {
                        var saved = store.Load(owner.Owner.Value, workspaceId.Value);
                        store.BindRefinement(saved, before, advance, () => IsNativePersistenceOwnerCurrent(owner));
                    }
                }));
        if (result.IsSuccess)
        {
            // Core and the book checkpoint have committed. Refresh every
            // accepted turn, not just the last one, and don't hide that commit
            // behind cancellation while returning its next exact budget.
            if (!IsNativePersistenceViewCurrent(original, original.ContentRevision)
                || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh)
                return new(LifeModuleOriginDossierOutcomes.Blocked, null, [LifeModuleOriginDossierBlockers.WorkspaceStale]);
            await refresh.LoadAsync(owner, workspaceId, CancellationToken.None);
            await SyncShellAsync(CancellationToken.None);
            if (!IsNativePersistenceOwnerCurrent(owner) || State.WorkspaceId != workspaceId)
                return new(LifeModuleOriginDossierOutcomes.Blocked, null, [LifeModuleOriginDossierBlockers.WorkspaceStale]);
            _notice = "Life Module decision saved. Continue character creation.";
            NotifyChanged();
            return await BindCurrentLifeModuleBudgetAsync(State, result);
        }
        return result;
    }

    public CharacterCreationFoundationInteractionPrepareResult PrepareCreationFoundation(
        CharacterCreationFoundationSelectionInput input)
        => _foundationInteractionPresenter.Prepare(State, input);

    public async Task<CharacterCreationFoundationInteractionConfirmResult> ConfirmCreationFoundationAsync(
        CharacterCreationFoundationConfirmation confirmation,
        CancellationToken cancellationToken = default)
        => await WithWorkspaceActivationGateAsync(
            () => ConfirmCreationFoundationCoreAsync(confirmation, cancellationToken),
            cancellationToken);

    private async Task<CharacterCreationFoundationInteractionConfirmResult> ConfirmCreationFoundationCoreAsync(
        CharacterCreationFoundationConfirmation confirmation,
        CancellationToken cancellationToken)
    {
        CharacterCreationFoundationInteractionConfirmResult result =
            _foundationInteractionPresenter.Confirm(State, confirmation);
        if (!string.Equals(
                result.Outcome,
                CharacterCreationFoundationOutcomes.Success,
                StringComparison.Ordinal)
            || result.Receipt is not { } receipt)
        {
            return result;
        }

        await _presenter.LoadAsync(receipt.WorkspaceId, cancellationToken);
        await SyncShellAsync(cancellationToken);
        if (!OverviewMatchesFoundationReceipt(State, result, receipt))
        {
            _notice = null;
            NotifyChanged();
            return result with
            {
                Outcome = CharacterCreationFoundationOutcomes.Conflict,
                RefreshedState = null,
                Blockers = result.Blockers
                    .Append(CharacterCreationFoundationInteractionBlockers.RefreshAuthorityRequired)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(static blocker => blocker, StringComparer.Ordinal)
                    .ToArray()
            };
        }

        _notice = "Foundation draft saved. Character effects remain pending compilation.";
        NotifyChanged();
        return result;
    }

    private static bool PreviewMatchesSelections(
        CharacterCreationPrerequisitePreview preview,
        IReadOnlyDictionary<string, string> assignments,
        CreationPrerequisitePhoneSelections selections,
        CharacterCreationPrerequisiteState state)
    {
        if (!string.Equals(
                preview.Schema,
                CharacterCreationPrerequisiteSchemas.PreviewV1,
                StringComparison.Ordinal)
            || !CreationPrerequisitePhoneAuthority.BindingEquals(preview.Binding, state.Binding)
            || assignments.Count != CharacterCreationPriorityCategoryIds.Ordered.Count
            || preview.Assignments.Count != CharacterCreationPriorityCategoryIds.Ordered.Count)
        {
            return false;
        }

        for (int index = 0; index < CharacterCreationPriorityCategoryIds.Ordered.Count; index++)
        {
            string category = CharacterCreationPriorityCategoryIds.Ordered[index];
            CharacterCreationPriorityAssignment assignment = preview.Assignments[index];
            CharacterCreationPriorityOptionProjection? option =
                CreationPrerequisitePhoneAuthority.ResolveUniqueOption(
                    state,
                    category,
                    assignment.Rank);
            if (!assignments.TryGetValue(category, out string? rank)
                || assignment.Order != index
                || !string.Equals(assignment.CategoryId, category, StringComparison.Ordinal)
                || !string.Equals(assignment.Rank, rank, StringComparison.Ordinal)
                || option is null
                || !CreationPrerequisitePhoneAuthority.AssignmentMatchesOption(
                    assignment,
                    option))
            {
                return false;
            }
        }

        CharacterCreationPriorityOptionProjection? heritageRank = preview.Assignments
            .Where(assignment => string.Equals(
                assignment.CategoryId,
                CharacterCreationPriorityCategoryIds.Heritage,
                StringComparison.Ordinal))
            .Select(assignment => CreationPrerequisitePhoneAuthority.ResolveUniqueOption(
                state,
                assignment.CategoryId,
                assignment.Rank))
            .SingleOrDefault();
        CharacterCreationPriorityOptionProjection? talentRank = preview.Assignments
            .Where(assignment => string.Equals(
                assignment.CategoryId,
                CharacterCreationPriorityCategoryIds.Talent,
                StringComparison.Ordinal))
            .Select(assignment => CreationPrerequisitePhoneAuthority.ResolveUniqueOption(
                state,
                assignment.CategoryId,
                assignment.Rank))
            .SingleOrDefault();
        CharacterCreationPriorityOptionProjection? attributeRank = preview.Assignments
            .Where(assignment => string.Equals(
                assignment.CategoryId,
                CharacterCreationPriorityCategoryIds.Attributes,
                StringComparison.Ordinal))
            .Select(assignment => CreationPrerequisitePhoneAuthority.ResolveUniqueOption(
                state,
                assignment.CategoryId,
                assignment.Rank))
            .SingleOrDefault();
        CharacterCreationPriorityHeritageOptionProjection? heritageOption = heritageRank is null
            ? null
            : CreationPrerequisitePhoneAuthority.ResolveUniqueHeritageOption(
                heritageRank,
                selections.HeritageSelectionId);
        CharacterCreationPriorityTalentOptionProjection? talentOption = talentRank is null
            ? null
            : CreationPrerequisitePhoneAuthority.ResolveUniqueTalentOption(
                talentRank,
                selections.TalentSelectionId);

        return heritageRank is not null
               && talentRank is not null
               && attributeRank is not null
               && heritageOption is not null
               && talentOption is not null
               && preview.HeritageSelection is { } heritageSelection
               && preview.TalentSelection is { } talentSelection
               && CreationPrerequisitePhoneAuthority.HeritageSelectionMatchesOption(
                   heritageSelection,
                   heritageOption,
                   heritageRank.SourceId)
               && CreationPrerequisitePhoneAuthority.TalentSelectionMatchesOption(
                   talentSelection,
                   talentOption,
                   talentRank.SourceId)
               && CreationPrerequisitePhoneAuthority.TalentGrantPlanMatchesSelections(
                   talentSelection.GrantPlan,
                   talentOption,
                   selections.TalentActiveSkillSelectionIds,
                   selections.TalentSkillGroupSelectionIds)
               && preview.CreationKarmaBudget.IsExact
               && string.Equals(
                   preview.CreationKarmaBudget.BudgetId,
                   CharacterCreationBudgetIds.Karma,
                   StringComparison.Ordinal)
               && preview.CreationKarmaBudget.Blockers.Count == 0
               && preview.CreationKarmaBudget.Total == state.CreationKarmaBudget.Total
               && preview.CreationKarmaBudget.Used == heritageSelection.KarmaCost
               && preview.CreationKarmaBudget.Used >= 0m
               && preview.CreationKarmaBudget.Used <= preview.CreationKarmaBudget.Total
               && preview.CreationKarmaBudget.Remaining
                  == preview.CreationKarmaBudget.Total - preview.CreationKarmaBudget.Used
               && preview.SumToTenTarget == state.Authority.SumToTenTarget
               && preview.BaseNormalAttributePoints == attributeRank.BaseNormalAttributePoints
               && preview.BaseNormalAttributePoints >= 0
               && preview.EffectiveNormalAttributePoints >= 0
               && preview.TotalSpecialAttributePoints >= 0
               && !preview.RequiresMetatypeAttributeAdjustment;
    }

    public void AskRook(string question)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        CharacterCreationWizardSnapshot snapshot = State.CreationWizard
            ?? throw new InvalidOperationException(
                "Rook needs a current character-creation snapshot. Return to the wizard and try again.");
        if (State.WorkspaceId is not { } workspaceId
            || !string.Equals(snapshot.WorkspaceId, workspaceId.Value, StringComparison.Ordinal)
            || snapshot.WorkspaceRevision != State.ContentRevision)
        {
            throw new InvalidOperationException(
                "The runner changed before Rook could answer. Refresh the wizard and ask again.");
        }

        _rookConversations.AddGroundedTurn(snapshot, question);
        NotifyChanged();
    }

    private static bool OverviewMatchesFoundationReceipt(
        CharacterOverviewState overview,
        CharacterCreationFoundationInteractionConfirmResult result,
        CharacterCreationFoundationApplyReceipt receipt)
        => result.RefreshedState is { } refreshed
           && overview.WorkspaceId == receipt.WorkspaceId
           && overview.ContentRevision == receipt.ContentRevision
           && overview.SavedRevision == receipt.SavedRevision
           && overview.Profile?.Created == false
           && overview.CreationWizard is { } wizard
           && wizard.WorkspaceRevision == receipt.ContentRevision
           && string.Equals(wizard.SourceDigest, receipt.SourceDigest, StringComparison.Ordinal)
           && overview.CreationFoundation is { } foundation
           && foundation.Binding.WorkspaceId == receipt.WorkspaceId
           && foundation.Binding.ContentRevision == receipt.ContentRevision
           && foundation.Binding.SavedRevision == receipt.SavedRevision
           && string.Equals(foundation.Binding.SourceDigest, receipt.SourceDigest, StringComparison.Ordinal)
           && string.Equals(foundation.SnapshotDigest, refreshed.FoundationSnapshotDigest, StringComparison.Ordinal)
           && foundation.PendingDraft is { } draft
           && draft.DraftRevision == receipt.DraftRevision
           && string.Equals(draft.DraftDigest, receipt.DraftDigest, StringComparison.Ordinal)
           && !draft.CharacterEffectsApplied
           && !receipt.CharacterEffectsApplied;

    public Task InitializeAsync(CancellationToken cancellationToken = default)
        => InitializeWithProgressAsync(cancellationToken, null);

    internal NativeStartupInitialization BeginStartupInitialization()
    {
        var restoring = new TaskCompletionSource<NativeStartupRunner?>(TaskCreationOptions.RunContinuationsAsynchronously);
        return new(InitializeWithProgressAsync(default, restoring), restoring.Task);
    }

    private async Task InitializeWithProgressAsync(CancellationToken cancellationToken,
        TaskCompletionSource<NativeStartupRunner?>? restoring)
    {
        try { await InitializeCoreAsync(cancellationToken, restoring); }
        finally { restoring?.TrySetResult(null); }
    }

    internal bool IsStartupRunnerCurrent(NativeStartupRunner runner)
        => !_disposed && TryCaptureNativeDisplayOwner(out var owner)
           && runner.MatchesRoster(owner, State, _shellPresenter.State);

    internal bool CanOpenStartupRunner(NativeStartupRunner runner)
        => !_disposed && _initialized && !_workspaceOwnerInitializationPending
           && TryCaptureNativeDisplayOwner(out var owner)
           && runner.CanOpen(owner, State, _shellPresenter.State);

    private async Task InitializeCoreAsync(CancellationToken cancellationToken,
        TaskCompletionSource<NativeStartupRunner?>? restoring)
    {
        if (_initialized)
        {
            return;
        }

        await _initializeGate.WaitAsync(cancellationToken);
        try
        {
            if (_initialized)
            {
                return;
            }

            // Hydrate the actual account's local credential/owner authority before
            // Core publishes any roster, preferences or session. Hub validation
            // remains deferred until after this local Shell initialization.
            long startupStage = System.Diagnostics.Stopwatch.GetTimestamp();
            if (_account is IAndroidAccountLocalIdentityInitializer identity)
            {
                try
                {
                    await AccountStartupWorkScheduler.RunAsync(identity.InitializeLocalIdentityAsync, cancellationToken);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException
                    && exception is not OperationCanceledException && !TryCaptureWorkspaceOwner(out _))
                {
                    // Damaged/legacy credential metadata must leave recovery
                    // reachable. The account service publishes its own error;
                    // no exception text or fallback Local identity is invented.
                }
            }
            startupStage = TraceStartupStageTiming("local-identity", startupStage);
            if (TryCaptureWorkspaceOwner(out _)) RestoreCharacterSettingsCatalog();
            _rosterFavorites = _rosterFavoritePresenter.Load();
            _applicationSettings = _applicationSettingsPresenter.Load();
            _ = TraceStartupStageTiming("local-settings", startupStage);
            _workspaceOwnerInitializationPending = !await InitializeWorkspaceOwnerAsync(cancellationToken, restoring);
            _initialized = true;
            _accountInitialization = InitializeAccountWithInitialPhoneReadinessAsync();
            RequestPendingWorkspaceOwnerInitialization();
        }
        finally
        {
            _initializeGate.Release();
        }

        NotifyChanged();
    }

    private bool TryCaptureWorkspaceOwner(out OwnerContextStamp? owner)
    {
        owner = null;
        if (_client is not IOwnerBoundShellStateClient bound) return true;
        try
        {
            OwnerContextStamp captured = bound.CaptureOwnerContext();
            if (!captured.IsValid) return false;
            owner = captured;
            return true;
        }
        catch (InvalidOperationException) { return false; }
    }

    private bool IsWorkspaceOwnerInitialized()
        => !_localRunnerAdoptionRecoveryPending && TryCaptureWorkspaceOwner(out OwnerContextStamp? owner)
            && (owner is null || State.Session.OwnerContext == owner && _shellPresenter.State.OwnerContext == owner)
            && State.Error is null && _shellPresenter.State.Error is null;

    private bool UsesLocalRosterMetadata
        => _client is ILocalRosterMetadataClient { UsesLocalRosterMetadata: true };

    private async Task<bool> InitializeWorkspaceOwnerAsync(CancellationToken cancellationToken,
        TaskCompletionSource<NativeStartupRunner?>? restoring = null)
    {
        await _workspaceActivationGate.WaitAsync(cancellationToken);
        try
        {
            long startupStage = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!await RecoverLocalRunnerAdoptionsAsync(cancellationToken)) return false;
            startupStage = TraceStartupStageTiming("local-adoption-recovery", startupStage);
            if (!TryCaptureWorkspaceOwner(out OwnerContextStamp? startupOwner)) return false;
            if (!UsesLocalRosterMetadata && startupOwner is { } owner && _client is IOwnerBoundWorkspaceStartupObservationClient startup)
                return await startup.ObserveStartupDisplayAsync(owner, InitializeAdmittedWorkspaceAsync, cancellationToken);
            return await InitializeAdmittedWorkspaceAsync(cancellationToken);

            async Task<bool> InitializeAdmittedWorkspaceAsync(CancellationToken startupToken)
            {
                using var startupTiming = new StartupShellTiming8910();
                await _shellPresenter.InitializeAsync(startupToken);
                startupStage = TraceStartupStageTiming("shell-initialize", startupStage);
                await _presenter.InitializeAsync(startupToken);
                startupStage = TraceStartupStageTiming("presenter-initialize", startupStage);
                // Never consult the old device-wide selected-runner or play
                // preferences before a real owner-bound Shell has been established.
                StartupShellTiming8910.WritePostPresenterBegin8991();
                CharacterOverviewState? restored;
                // One listener follows bootstrap and restore, with separate fixed
                // allowances so roster initialization cannot consume restore detail.
                using (startupTiming.BeginSelectedRestore())
                {
                    var failureStage = InitialPhoneRouteFailureStage.OwnerCheck;
                    try
                    {
                        if (!IsWorkspaceOwnerInitialized()) return false;
                        failureStage = InitialPhoneRouteFailureStage.SelectedRestore;
                        // A metadata roster is a complete Home destination. Do not
                        // open the remembered runner until an explicit selection.
                        // Strict Load/Switch still validates current owner, data and rules.
                        restored = UsesLocalRosterMetadata ? null
                            : await RestoreSelectedWorkspaceAsync(startupToken, restoring);
                    }
                    catch (Exception exception)
                    {
                        InitialPhoneRouteFailureDiagnostic.Write(failureStage, exception);
                        throw;
                    }
                }
                startupTiming.Dispose();
                startupStage = TraceStartupStageTiming("selected-workspace-restore", startupStage);
                if (restored is not null)
                    await FinalizeShellAsync(syncPresenterContext: false, startupToken, restored);
                else
                    await SyncShellAsync(startupToken);
                startupStage = TraceStartupStageTiming("shell-finalize", startupStage);
                _ = await TryRefreshWorkspaceAuthorityAsync(State.WorkspaceId, null, startupToken);
                startupStage = TraceStartupStageTiming("workspace-authority-refresh", startupStage);
                if (!IsWorkspaceOwnerInitialized()) return false;
                RestorePlayState();
                _ = TraceStartupStageTiming("play-state-restore", startupStage);
                await StartReopenedSavedRunnerSyncAsync(startupToken);
                return true;
            }
        }
        finally
        {
            RefreshSurface();
            _workspaceActivationGate.Release();
        }
    }

    private bool WorkspaceOwnerNeedsInitialization()
        => !TryCaptureWorkspaceOwner(out OwnerContextStamp? owner)
            || owner is not null && (State.Session.OwnerContext != owner || _shellPresenter.State.OwnerContext != owner);

    private void RequestPendingWorkspaceOwnerInitialization()
    {
        if (_disposed || !_initialized) return;
        // A completed startup does not cover a later account/credential epoch.
        // Compare the entire stamp so A -> B -> A cannot revive the old Shell.
        if (WorkspaceOwnerNeedsInitialization()) _workspaceOwnerInitializationPending = true;
        if (!_workspaceOwnerInitializationPending) return;
        Interlocked.Exchange(ref _workspaceOwnerInitializationRequested, 1);
        if (Interlocked.CompareExchange(ref _workspaceOwnerInitializationScheduled, 1, 0) != 0) return;
        // Changed may run inside the account operation gate. Never re-enter
        // account recovery or synchronously bootstrap Core on that callback.
        _ = Task.Run(ResumePendingWorkspaceOwnerInitializationAsync);
    }

    private async Task ResumePendingWorkspaceOwnerInitializationAsync()
    {
        try
        {
            do
            {
                Interlocked.Exchange(ref _workspaceOwnerInitializationRequested, 0);
                await _initializeGate.WaitAsync(_lifetime.Token).ConfigureAwait(false);
                try
                {
                    // A coalesced account change may have arrived just as the
                    // previous initialization cleared Pending. Re-read authority
                    // under the gate instead of losing that newer request.
                    if (WorkspaceOwnerNeedsInitialization()) _workspaceOwnerInitializationPending = true;
                    // Changed may be raised while the actual account writer
                    // still owns its gate. Join its local-only hydration before
                    // Core's non-reentrant lease admission, rather than racing
                    // it and stranding the pending Shell until another event.
                    if (_workspaceOwnerInitializationPending && _account is IAndroidAccountLocalIdentityInitializer identity)
                        await AccountStartupWorkScheduler.RunAsync(identity.InitializeLocalIdentityAsync, _lifetime.Token).ConfigureAwait(false);
                    if (_disposed || !_workspaceOwnerInitializationPending || !TryCaptureWorkspaceOwner(out _)) continue;
                    _workspaceOwnerInitializationPending = !await InitializeWorkspaceOwnerAsync(_lifetime.Token).ConfigureAwait(false);
                    NotifyChanged();
                }
                finally { _initializeGate.Release(); }
            }
            while (Volatile.Read(ref _workspaceOwnerInitializationRequested) != 0 && !_disposed);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Keep the pending state retryable on the next explicit account
            // update. Never turn an observer failure into a valid Local owner.
            _ = exception;
        }
        finally
        {
            Interlocked.Exchange(ref _workspaceOwnerInitializationScheduled, 0);
            if (Volatile.Read(ref _workspaceOwnerInitializationRequested) != 0)
                RequestPendingWorkspaceOwnerInitialization();
        }
    }

    private async Task InitializeAccountInBackgroundAsync()
    {
        try
        {
            await AccountStartupWorkScheduler.RunAsync(
                    _account.InitializeAsync,
                    _lifetime.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // Process-scoped shutdown owns cancellation of startup account recovery.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The production account service publishes a fail-closed Error snapshot for
            // recoverable failures. Keep an unexpected implementation fault observed so
            // it cannot surface later as an unobserved background-task exception.
            _ = exception;
        }
    }

    public async Task<NativeWorkspaceActivationReceipt?> OpenLocalAsync(
        CancellationToken cancellationToken = default)
    {
        using var importCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        cancellationToken = importCancellation.Token;
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryCaptureWorkspaceOwner(out var pickerOwner)) return null;
        CharacterOverviewState original = State;
        bool IsImportOwnerCurrent()
            => !_disposed && TryCaptureWorkspaceOwner(out var currentOwner) && currentOwner == pickerOwner;
        bool IsImportViewCurrent(CharacterOverviewState expected)
        {
            CharacterOverviewState current = State;
            return IsImportOwnerCurrent()
                && current.WorkspaceId == expected.WorkspaceId
                && current.Session.ActiveWorkspaceId == expected.Session.ActiveWorkspaceId
                && current.DisplayOwnerContext == expected.DisplayOwnerContext
                && current.Session.OwnerContext == expected.Session.OwnerContext
                && current.ContentRevision == expected.ContentRevision
                && current.SavedRevision == expected.SavedRevision;
        }

        NativeWorkspaceActivationReceipt? RejectLocalFile(string reasonCode, string recovery)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsImportViewCurrent(original)) return null;
            _notice = $"Could not open this character file. {recovery} No local copy was created. Keep the original file. Support code: {reasonCode}.";
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            Api36ProofStatePublisher.TryRecordDocumentImportFailure(reasonCode);
#endif
            NotifyChanged();
            return null;
        }

        await _workspaceActivationGate.WaitAsync(cancellationToken);
        AndroidDocument? document = null;
        NativeWorkspaceActivationReceipt? activation = null;
        CharacterWorkspaceId? activatedWorkspaceId = null;
        NativeWorkspaceAuthoritySnapshot? verifiedAuthority = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsImportViewCurrent(original)) return null;
            try
            {
                document = await _documents.OpenAsync(cancellationToken);
            }
            catch (AndroidCharacterDocumentTooLargeException)
            {
                return RejectLocalFile("import-file-too-large", LocalCharacterImportTooLargeRecovery);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return RejectLocalFile("import-file-unreadable",
                    "Android could not read the selected file. Make it available offline, check access in Files, then select it again.");
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsImportViewCurrent(original)) return null;
            if (document is null)
            {
                return null;
            }
            if (Chummer.Presentation.WorkspacePortableRunnerFile.HasHeader(document.Content)
                || document.DisplayName.EndsWith(Chummer.Presentation.WorkspacePortableRunnerFile.Extension, StringComparison.OrdinalIgnoreCase))
            {
                _notice = "Use Import portable runner (.chummer-runner) to review the runner and its frozen rules before opening it.";
                NotifyChanged();
                return null;
            }
            // Raw file-byte evidence remains at AndroidDocumentService's stream boundary.
            // Authority/source commitments bind UTF-8 of the exact stored text, not its file encoding.
            WorkspaceImportDocument importDocument;
            string expectedPayloadSha256;
            try
            {
                // Await the worker itself: the finally below must not clear its
                // input while decoding/parsing/hashing still owns those bytes.
                (importDocument, expectedPayloadSha256) = await Task.Run(() =>
                {
                    var imported = ReadLocalImportDocument(document.Content, cancellationToken, out var digest);
                    return (imported, digest);
                }, cancellationToken);
            }
            catch (AndroidCharacterDocumentTooLargeException)
            {
                return RejectLocalFile("import-file-too-large", LocalCharacterImportTooLargeRecovery);
            }
            catch (Exception exception) when (exception is InvalidDataException or DecoderFallbackException
                or System.Xml.XmlException or System.Text.Json.JsonException or InvalidOperationException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsImportViewCurrent(original)) return null;
                _notice = "Could not open this character file. Choose an original XML character or a JSON export containing its native character payload. No local copy was created. Keep the original file. Support code: import-file-invalid-document.";
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                Api36ProofStatePublisher.TryRecordDocumentImportFailure("import-file-invalid-document");
#endif
                NotifyChanged();
                return null;
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsImportViewCurrent(original)) return null;
            _notice = null;
            AdvanceAfterRunRewardSelection();
            WorkspaceImportFailure? importFailure = null;
            // Owner reinitialization can replace shared presenter State as this
            // await completes. Retain this invocation's safe failure while it is
            // published; never recover it later from arbitrary exception text.
            EventHandler captureImportFailure = (_, _) =>
            {
                // State intentionally hides the old owner's projections. This
                // allowlisted feedback contains no owner or character data.
                if (_presenter.State.ImportFailure is { } failure)
                    Interlocked.CompareExchange(ref importFailure, failure, null);
            };
            _presenter.StateChanged += captureImportFailure;
            try
            {
                await _presenter.ImportAsync(
                    importDocument,
                    cancellationToken);
            }
            finally
            {
                _presenter.StateChanged -= captureImportFailure;
            }
            // After a write, retain the presenter's committed-copy recovery even
            // when its token was cancelled, but never publish to a different owner.
            if (!IsImportOwnerCurrent()) return null;
            CharacterOverviewState importedState = State;

            // The presenter reports import failures in State.Error instead of throwing.
            // Home renders Notice, so preserve a recoverable message before shell sync
            // can refresh that state. Never issue an activation for a failed import.
            if (importFailure is not null || !string.IsNullOrWhiteSpace(_presenter.State.Error))
            {
                if (importFailure?.LocalCopyCreated != true && !IsImportViewCurrent(original)) return null;
                WorkspaceImportFailure? failure = importFailure ?? _presenter.State.ImportFailure;
                _notice = failure is not null
                    ? $"Could not open this character file. {failure.RecoveryMessage} Support code: {failure.ReasonCode}."
                    : "Could not open this character file. Check the runner list for a local copy before importing again. Keep the original file. Support code: import-feedback-unavailable.";
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                Api36ProofStatePublisher.TryRecordDocumentImportFailure(
                    failure?.ReasonCode ?? "import-feedback-unavailable");
#endif
                // No activation to synchronize. Another store/owner read here can
                // throw again or erase the actionable failure and its copy status.
                NotifyChanged();
                return null;
            }
            else if (!State.ImportCommitted)
            {
                if (!IsImportViewCurrent(original)) return null;
                // A modeled conflict/unsaved-work guard may leave the old workspace
                // active, even with the exact same payload. It is not this import's
                // receipt and must not acquire the newly picked document's locator.
                _notice = _presenter.State.ImportCommitted
                    ? "A local copy was created, but could not be opened. Return to the original local/account session and open that copy from the runner list instead of importing it again. Support code: import-activation-unavailable."
                    : State.Notice
                        ?? "Opening the character was not completed. Check the runner list for a local copy before importing again. Keep the original file. Support code: import-not-committed.";
                NotifyChanged();
                return null;
            }
            else if (State.WorkspaceId is { } importedWorkspaceId)
            {
                NativeWorkspaceAuthoritySnapshot? authority = await TryRefreshWorkspaceAuthorityAsync(
                    importedWorkspaceId,
                    expectedPayloadSha256,
                    cancellationToken,
                    expectedOwner: pickerOwner);
                if (!IsImportViewCurrent(importedState)) return null;
                if (authority is not null)
                {
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                    Api36ProofStatePublisher.TryRecordDocumentWorkspace(
                        expectedPayloadSha256,
                        authority,
                        activationIssued: false);
#endif
                    RememberRosterLocator(importedWorkspaceId, document.ContentUri);
                    activatedWorkspaceId = importedWorkspaceId;
                    verifiedAuthority = authority;
                }
                else
                {
                    _notice = WorkspaceVerificationUnavailableNotice;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                    Api36ProofStatePublisher.TryRecordDocumentImportFailure(
                        "workspace-verification-unavailable");
#endif
                }
            }
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            else
            {
                Api36ProofStatePublisher.TryRecordDocumentImportFailure(
                    "workspace-not-activated");
            }
#endif
            await SyncShellAsync(cancellationToken);
            if (!IsImportViewCurrent(importedState)) return null;
            RestorePlayState();
            if (activatedWorkspaceId is { } stableWorkspaceId
                && verifiedAuthority?.Matches(State) == true
                && WorkspaceIsActive(State, stableWorkspaceId))
            {
                activation = new(
                    NativeWorkspaceActivationKind.LocalFile,
                    stableWorkspaceId);
                _notice = $"Opened {document.DisplayName}.";
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                Api36ProofStatePublisher.TryRecordDocumentWorkspace(
                    expectedPayloadSha256,
                    verifiedAuthority!,
                    activationIssued: true);
#endif
            }
            else if (_notice is null && string.IsNullOrWhiteSpace(State.Notice))
            {
                _notice = "Could not open this character file. Check the file and try again.";
            }
        }
        finally
        {
            if (document is not null)
            {
                CryptographicOperations.ZeroMemory(document.Content);
            }
            _workspaceActivationGate.Release();
        }

        NotifyChanged();
        return activation;
    }

    private const string LocalCharacterImportTooLargeRecovery =
        "The selected file exceeds the 8 MiB phone import limit. JSON can be larger than its native XML payload. For a phone round trip, use Download original file on the original native character (the native XML export option) and select an XML file no larger than 8 MiB.";

    private static WorkspaceImportDocument ReadLocalImportDocument(
        byte[] bytes, CancellationToken cancellationToken, out string expectedPayloadSha256)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string text = AndroidCharacterDocumentReader.Decode(bytes);
        cancellationToken.ThrowIfCancellationRequested();
        if (text.AsSpan().TrimStart().StartsWith("<", StringComparison.Ordinal))
        {
            expectedPayloadSha256 = Sha256Hex(text);
            cancellationToken.ThrowIfCancellationRequested();
            return new WorkspaceImportDocument(text, string.Empty, WorkspaceDocumentFormat.NativeXml);
        }

        using System.Text.Json.JsonDocument json = System.Text.Json.JsonDocument.Parse(text);
        cancellationToken.ThrowIfCancellationRequested();
        if (json.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object
            || !json.RootElement.TryGetProperty(nameof(DataExportBundle.NativeWorkspace), out var native)
            || native.ValueKind != System.Text.Json.JsonValueKind.Object
            || !native.TryGetProperty(nameof(WorkspacePayloadEnvelope.RulesetId), out var ruleset)
            || ruleset.ValueKind != System.Text.Json.JsonValueKind.String
            || string.IsNullOrWhiteSpace(ruleset.GetString())
            || !native.TryGetProperty(nameof(WorkspacePayloadEnvelope.Payload), out var payload)
            || payload.ValueKind != System.Text.Json.JsonValueKind.String
            || string.IsNullOrWhiteSpace(payload.GetString()))
            throw new InvalidDataException("The JSON export must contain a native character payload and ruleset.");

        // This is transport routing and an expected-payload commitment, not admission.
        // Pass the entire unmodified bundle to Core, which rejects duplicate/unknown
        // fields and validates the envelope, edition and native codec before storage.
        // An explicit envelope ruleset also prevents presenter fallback to the current
        // workspace's edition. Core stores the inner XML, not the outer JSON provenance.
        expectedPayloadSha256 = Sha256Hex(payload.GetString()!);
        cancellationToken.ThrowIfCancellationRequested();
        return new WorkspaceImportDocument(text, ruleset.GetString()!, WorkspaceDocumentFormat.Json);
    }

    private static bool WorkspaceIsActive(
        CharacterOverviewState state,
        CharacterWorkspaceId expectedWorkspaceId)
        => state.WorkspaceId is { } activeWorkspaceId
           && string.Equals(
               expectedWorkspaceId.Value,
               activeWorkspaceId.Value,
               StringComparison.Ordinal);

    public Task<NativeWorkspaceActivationReceipt?> OpenOnlineAsync(
        AndroidOnlineCharacter character,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(character);
        cancellationToken.ThrowIfCancellationRequested();
        // Compatibility entry point is intentionally non-mutating. Online XML
        // alone cannot restore workspace identity, both revisions and history.
        _notice = PhoneStrings.Get("OnlineContinuationReviewRequired", "Review the complete workspace before restoring it.");
        NotifyChanged();
        return Task.FromResult<NativeWorkspaceActivationReceipt?>(null);
    }

    public async Task CreateRunnerAsync(CancellationToken cancellationToken = default)
    {
        if (!TryCaptureWorkspaceOwner(out var owner)) return;
        // A linked Home can appear before account startup has admitted the
        // presenters. Join that work before issuing a creation command once.
        if (_workspaceOwnerInitializationPending || WorkspaceOwnerNeedsInitialization())
        {
            await _initializeGate.WaitAsync(cancellationToken);
            try
            {
                if (!TryCaptureWorkspaceOwner(out var current) || current != owner
                    || LocalRunnerAdoptionRecoveryState == NativeLocalRunnerAdoptionRecoveryState.PendingTransfer)
                    return;
                if (_workspaceOwnerInitializationPending || WorkspaceOwnerNeedsInitialization())
                    _workspaceOwnerInitializationPending = !await InitializeWorkspaceOwnerAsync(cancellationToken);
            }
            finally { _initializeGate.Release(); }
        }
        await WithWorkspaceActivationGateAsync(async () =>
        {
            if (_workspaceOwnerInitializationPending || HasPendingLocalRunnerAdoption
                || !TryCaptureWorkspaceOwner(out var current) || current != owner || WorkspaceOwnerNeedsInitialization())
                return;
            await ExecuteCommandCoreAsync("new_character", cancellationToken);
        }, cancellationToken);
    }

    public async Task<NativeWorkspaceActivationReceipt?> SwitchWorkspaceAsync(
        OpenWorkspaceState workspace,
        CancellationToken cancellationToken = default)
    {
        using var waiting = NativeSavedRunnerOpenProgress.BeginStage("saved-open-waiting");
        return await WithWorkspaceActivationGateAsync(
            async () =>
            {
                waiting?.Stop();
                AdvanceAfterRunRewardSelection();
                OwnerContextStamp? originalOwner = State.Session.OwnerContext;
                using (NativeSavedRunnerOpenProgress.BeginStage("saved-open-overview"))
                    await _presenter.SwitchWorkspaceAsync(workspace.Id, cancellationToken);
                // The concrete presenter already synchronized this shell through
                // the owner-bound client. Reuse that completed selection just as
                // startup restoration does; other presenters and incomplete or
                // changed contexts retain the full synchronization path.
                CharacterOverviewState switched = State;
                bool reuseShell = _presenter is CharacterOverviewPresenter
                    && _shellPresenter is ShellPresenter
                    && CanReuseRestoredShellContext(originalOwner, workspace.Id, switched, _shellPresenter.State);
                using (NativeSavedRunnerOpenProgress.BeginStage("saved-open-shell"))
                    await FinalizeShellAsync(syncPresenterContext: !reuseShell, cancellationToken, switched);
                NativeWorkspaceAuthoritySnapshot? authority;
                using (NativeSavedRunnerOpenProgress.BeginStage("saved-open-authority"))
                    authority = await TryRefreshWorkspaceAuthorityAsync(
                        expectedWorkspaceId: workspace.Id,
                        expectedPayloadSha256: null,
                        cancellationToken);
                using (NativeSavedRunnerOpenProgress.BeginStage("saved-open-play"))
                    RestorePlayState();
                bool authorityRequired = AndroidE2EAuthority.Enabled;

                if (WorkspaceIsActive(State, workspace.Id)
                    && (!authorityRequired || authority?.Matches(State) == true))
                    await StartReopenedSavedRunnerSyncAsync(cancellationToken);
                return WorkspaceIsActive(State, workspace.Id)
                       && (!authorityRequired || authority?.Matches(State) == true)
                    ? new NativeWorkspaceActivationReceipt(
                        NativeWorkspaceActivationKind.WorkspaceSwitch,
                        workspace.Id)
                    : null;
            },
            cancellationToken);
    }

    public NativeRunnerDeletionRequest? CaptureRunnerDeletionRequest(OpenWorkspaceState workspace)
    {
        CharacterOverviewState current = State;
        return !current.IsBusy
            && current.Session.OwnerContext is { IsValid: true } owner
            && IsNativePersistenceOwnerCurrent(owner)
            && ReferenceEquals(current.Session.FindWorkspace(workspace.Id), workspace)
            && _presenter is IOwnerBoundWorkspaceCleanupPresenter
                ? new(this, owner, workspace) : null;
    }

    // Only a failed read, a pre-dispatch refusal or a definite Core conflict can
    // request a retry. A lost or mismatched deletion receipt must never do so.
    private sealed class StaleDeletion : InvalidOperationException
    {
        public StaleDeletion() : base(PhoneStrings.Get("DeleteRunnerReview",
            "The runner list changed. Check the runner before deleting it.")) { }
    }

    private bool IsDeletionRowCurrent(NativeRunnerDeletionRequest request)
        => !State.IsBusy && State.Session.OwnerContext == request.Owner
           && IsNativePersistenceOwnerCurrent(request.Owner)
           && ReferenceEquals(State.Session.FindWorkspace(request.Workspace.Id), request.Workspace);

    internal TimeProvider RunnerDeletionTimeProvider { get; set; } = TimeProvider.System;

    private bool IsDeletionRetryTargetCurrent(NativeRunnerDeletionRequest request, CharacterOverviewState state)
    {
        var prior = request.Workspace;
        var row = state.Session.FindWorkspace(prior.Id);
        // Preparation can bind a stored revision while the unopened summary stays
        // at zero. Let that unchanged summary reach the single refresh, which
        // must still verify the exact prepared revision before retrying deletion.
        return state.Session.OwnerContext == request.Owner && IsNativePersistenceOwnerCurrent(request.Owner)
            && row is not null && row.Name == prior.Name && row.Alias == prior.Alias
            && row.ConflictState == prior.ConflictState
            && (prior.ContentRevision > 0 || row.LastOpenedUtc == prior.LastOpenedUtc)
            && (request.ExpectedRevision <= 0 || row.ContentRevision == request.ExpectedRevision
                || (prior.ContentRevision == 0 && row.ContentRevision == 0))
            && (RulesetDefaults.NormalizeOptional(row.RulesetId) is not { } rules
                || RulesetDefaults.NormalizeOptional(prior.RulesetId) is not { } priorRules || rules == priorRules);
    }

    private async Task<long> ReadDeletionRevisionAsync(NativeRunnerDeletionRequest request,
        CancellationToken cancellationToken)
    {
        if (_client is not IOwnerBoundWorkspacePersistenceClient roster) throw new StaleDeletion();
        var inventory = await roster.InspectLocalWorkspacesAsync(request.Owner, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!inventory.Success || inventory.Value is null) throw new StaleDeletion();
        var matches = inventory.Value.Where(item => item.Id == request.Workspace.Id).Take(2).ToArray();
        if (matches.Length != 1 || matches[0].ContentRevision <= 0) throw new StaleDeletion();
        return matches[0].ContentRevision;
    }

    public async Task<NativeRunnerDeletionRequest> PrepareRunnerDeletionAsync(
        NativeRunnerDeletionRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.TryClaim(this)) throw new InvalidOperationException(PhoneStrings.Get("DeleteRunnerReview",
            "The runner list changed. Check the runner before deleting it."));
        if (!IsDeletionRowCurrent(request)) throw new StaleDeletion();
        // An unopened row can lack counters. Establish the exact revision before
        // asking for consent. A later refresh may only verify this same revision.
        long revision = request.ExpectedRevision > 0 ? request.ExpectedRevision
            : await ReadDeletionRevisionAsync(request, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsDeletionRowCurrent(request)) throw new StaleDeletion();
        return new(this, request.Owner, request.Workspace, revision);
    }

    internal async Task<bool> DeleteRunnerFromListAsync(NativeRunnerDeletionRequest original,
        Func<Task<bool>> confirm, Func<bool> current, CancellationToken cancellationToken = default)
    {
        var request = original;
        bool confirmed = false;
        for (int attempt = 0; current(); attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!confirmed)
                {
                    request = await PrepareRunnerDeletionAsync(request, cancellationToken);
                    if (!current() || !await confirm()) return false;
                    confirmed = true;
                }
                return current() && await DeleteRunnerAsync(request, true, current, cancellationToken);
            }
            catch (StaleDeletion) when (attempt == 0 && current())
            {
                // Both the list refresh and the deletion take the activation gate.
                // Refresh outside the failed attempt, under the original account.
                if (State.Session.OwnerContext != original.Owner || !IsNativePersistenceOwnerCurrent(original.Owner))
                    throw;
                await RefreshLocalRunnersAsync(original.Owner, cancellationToken, request, current);
                if (!current()) return false;
                var row = State.Session.FindWorkspace(original.Workspace.Id);
                var prior = original.Workspace;
                if (row is null || row.Name != prior.Name || row.Alias != prior.Alias
                    || row.ConflictState != prior.ConflictState
                    || (prior.ContentRevision <= 0 && row.LastOpenedUtc != prior.LastOpenedUtc)
                    || CaptureRunnerDeletionRequest(row) is not { } fresh || fresh.Owner != original.Owner)
                    throw;
                long observed = await ReadDeletionRevisionAsync(fresh, cancellationToken);
                // A restored summary may omit the ruleset that the full display
                // supplies. Resolve that omission from this exact stored runner.
                string? previousRules = RulesetDefaults.NormalizeOptional(prior.RulesetId);
                string? currentRules = RulesetDefaults.NormalizeOptional(row.RulesetId);
                if (previousRules != currentRules)
                {
                    if ((previousRules is not null && currentRules is not null)
                        || _client is not IOwnerBoundWorkspaceProjectionClient reader
                        || !IsDeletionRowCurrent(fresh) || !current()) throw;
                    var stored = await reader.GetWorkspaceAsync(original.Owner, row.Id, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!stored.Success || stored.Outcome != WorkspaceOperationOutcome.Success
                        || stored.Value is not { } snapshot || snapshot.Id != row.Id
                        || snapshot.ContentRevision != observed
                        || RulesetDefaults.NormalizeOptional(snapshot.Document.RulesetId) != (currentRules ?? previousRules))
                        throw;
                }
                if (!IsDeletionRowCurrent(fresh)
                    || (row.ContentRevision > 0 && row.ContentRevision != observed)
                    || (request.ExpectedRevision > 0 && request.ExpectedRevision != observed))
                    throw;
                request = new(this, original.Owner, row, observed);
            }
        }
        return false;
    }

    public Task<bool> DeleteRunnerAsync(NativeRunnerDeletionRequest request, bool confirmed,
        CancellationToken cancellationToken = default)
        => DeleteRunnerAsync(request, confirmed, static () => true, cancellationToken);

    private async Task<bool> DeleteRunnerAsync(NativeRunnerDeletionRequest request, bool confirmed,
        Func<bool> current, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.TryClaim(this) || !confirmed) return false;
        return await WithWorkspaceActivationGateAsync(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!current()) return false;
            if (request.ExpectedRevision <= 0 || !IsDeletionRowCurrent(request)
                || _presenter is not IOwnerBoundWorkspaceCleanupPresenter cleanup)
                throw new StaleDeletion();

            // Core owns the exact revision-checked local deletion and retires
            // retained tabs/views. No remote delete or provider call is made.
            WorkspaceStoredDeletionResult result = await cleanup.DeleteStoredWorkspaceAsync(
                request.Owner, request.Workspace.Id, request.ExpectedRevision, true, cancellationToken);
            if (!result.Deletion.Success && result.Deletion.Value is null
                && result.Deletion.Outcome == WorkspaceOperationOutcome.Conflict)
                throw new StaleDeletion();
            if (!result.Deletion.Success || result.Deletion.Value is not { } receipt
                || receipt.Id != request.Workspace.Id
                || receipt.ContentRevision != request.ExpectedRevision)
                throw new InvalidOperationException(PhoneStrings.Get("DeleteRunnerUnverified",
                    "Couldn’t verify deletion on this device. Check the runner list before trying again."));

            // A committed deletion must not be replayed if refresh/cancellation
            // fails afterwards, nor publish a notice into a replacement account.
            if (IsNativePersistenceOwnerCurrent(request.Owner))
            {
                // Compact only already-resolved Gear custody after independently
                // observing the exact deleted original. Never replay deletion or
                // discard an unresolved command when follow-up cleanup is uncertain.
                bool gearHistoryCompacted = await CompactDeletedBeforeRunGearAsync(request.Owner, request.Workspace.Id);
                if (!IsNativePersistenceOwnerCurrent(request.Owner)) return true;
                // Retire only the confirmed deleted selection after Core's receipt.
                // A failed shell refresh must not leave it persisted for next startup.
                if (string.Equals(Preferences.Default.Get(SelectedWorkspacePreferenceKey, string.Empty),
                    request.Workspace.Id.Value, StringComparison.Ordinal))
                    Preferences.Default.Remove(SelectedWorkspacePreferenceKey);
                using var refreshBudget = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                bool refreshed = result.LocalProjectionRetired;
                try
                {
                    await SyncShellAsync(refreshBudget.Token);
                    RestorePlayState();
                }
                catch (Exception error) when (error is not OutOfMemoryException) { refreshed = false; }
                if (IsNativePersistenceOwnerCurrent(request.Owner))
                {
                    _notice = refreshed
                        ? PhoneStrings.Get("DeleteRunnerDone", "Runner deleted from this device. Online copies are kept.")
                        : PhoneStrings.Get("DeleteRunnerRefresh", "Runner deleted from this device. Reopen the runner list to refresh it.");
                    if (!gearHistoryCompacted) _notice += " Some local history of equipment changes could not be cleared.";
                    NotifyChanged();
                }
            }
            return true;
        }, cancellationToken);
    }

    public async Task CloseWorkspaceAsync(OpenWorkspaceState workspace, CancellationToken cancellationToken = default)
    {
        CharacterOverviewState original = State;
        // A stale roster item can survive even before this action reaches the queue.
        if (!ReferenceEquals(original.Session.FindWorkspace(workspace.Id), workspace)) return;
        await WithWorkspaceActivationGateAsync(
            async () =>
            {
                if (State.DisplayOwnerContext != original.DisplayOwnerContext
                    || !IsNativePersistenceOwnerCurrent(original.DisplayOwnerContext)
                    || !ReferenceEquals(State.Session.FindWorkspace(workspace.Id), workspace)) return;
                if (State.WorkspaceId == workspace.Id) AdvanceAfterRunRewardSelection();
                if (original.DisplayOwnerContext is { } owner)
                {
                    if (_presenter is not IOwnerBoundWorkspacePersistencePresenter bound)
                        throw new InvalidOperationException("Original-account Close is unavailable.");
                    await bound.CloseWorkspaceAsync(owner, workspace.Id, workspace.ContentRevision, cancellationToken);
                }
                else await _presenter.CloseWorkspaceAsync(workspace.Id, cancellationToken);
                if (!IsNativePersistenceOwnerCurrent(original.DisplayOwnerContext)) return;
                await SyncShellAsync(cancellationToken);
                _ = await TryRefreshWorkspaceAuthorityAsync(
                    expectedWorkspaceId: State.WorkspaceId,
                    expectedPayloadSha256: null,
                    cancellationToken);
                RestorePlayState();
            },
            cancellationToken);
    }

    private async Task WithWorkspaceActivationGateAsync(
        Func<Task> action,
        CancellationToken cancellationToken)
    {
        await _workspaceActivationGate.WaitAsync(cancellationToken);
        try
        {
            await action();
        }
        finally
        {
            _workspaceActivationGate.Release();
        }
    }

    private async Task<T> WithWorkspaceActivationGateAsync<T>(
        Func<Task<T>> action,
        CancellationToken cancellationToken)
    {
        await _workspaceActivationGate.WaitAsync(cancellationToken);
        try
        {
            return await action();
        }
        finally
        {
            _workspaceActivationGate.Release();
        }
    }

    public bool IsRosterFavorite(OpenWorkspaceState workspace)
    {
        CharacterRosterDocumentIdentity identity = ResolveRosterIdentity(workspace);
        return CharacterRosterFavoriteRules.IsFavorite(_rosterFavorites, identity);
    }

    public Task ToggleRosterFavoriteAsync(
        OpenWorkspaceState workspace,
        bool isFavorite,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CharacterRosterDocumentIdentity identity = ResolveRosterIdentity(workspace);
        _rosterFavorites = _rosterFavoritePresenter.Apply(new CharacterRosterFavoriteMutation(
            identity,
            isFavorite,
            expectedRevision));
        _notice = isFavorite
            ? $"{identity.DisplayName} added to favorites."
            : $"{identity.DisplayName} moved to recent runners.";
        NotifyChanged();
        return Task.CompletedTask;
    }

    public Task SortRosterAsync(
        CharacterRosterSortTarget target,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _rosterFavorites = _rosterFavoritePresenter.ApplySort(new CharacterRosterSortMutation(
            target,
            expectedRevision));
        _notice = target switch
        {
            CharacterRosterSortTarget.Favorites => "Favorite runners sorted by document locator.",
            CharacterRosterSortTarget.Recent => "Recent runners sorted by document locator.",
            _ => throw new ArgumentOutOfRangeException(nameof(target), "A known roster sort target is required.")
        };
        NotifyChanged();
        return Task.CompletedTask;
    }

    public bool IsRosterEntry(OpenWorkspaceState workspace, CharacterRosterRemoveTarget target)
    {
        CharacterRosterDocumentIdentity identity = ResolveRosterIdentity(workspace);
        return CharacterRosterFavoriteRules.Contains(_rosterFavorites, identity, target);
    }

    public Task RemoveRosterEntryAsync(
        OpenWorkspaceState workspace,
        CharacterRosterRemoveTarget target,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CharacterRosterDocumentIdentity identity = ResolveRosterIdentity(workspace);
        _rosterFavorites = _rosterFavoritePresenter.ApplyRemove(new CharacterRosterRemoveMutation(
            identity,
            target,
            expectedRevision));
        _notice = target switch
        {
            CharacterRosterRemoveTarget.Favorites => $"{identity.DisplayName} removed from favorites.",
            CharacterRosterRemoveTarget.Recent => $"{identity.DisplayName} removed from recent runners.",
            _ => throw new ArgumentOutOfRangeException(nameof(target), "A known roster removal target is required.")
        };
        NotifyChanged();
        return Task.CompletedTask;
    }

    public Task SaveDeleteConfirmationSettingAsync(
        bool confirmDelete,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _applicationSettings = _applicationSettingsPresenter.Apply(
            new ApplicationDeleteConfirmationMutation(
                ApplicationSettingIdentity.ConfirmDelete,
                confirmDelete,
                expectedRevision));
        _notice = "Application settings saved.";
        NotifyChanged();
        return Task.CompletedTask;
    }

    private CharacterRosterDocumentIdentity ResolveRosterIdentity(OpenWorkspaceState workspace)
    {
        string locator = Preferences.Default.Get(
            RosterLocatorPreferencePrefix + workspace.Id.Value,
            string.Empty);
        if (string.IsNullOrWhiteSpace(locator))
        {
            locator = $"chummer-workspace://local/{Uri.EscapeDataString(workspace.Id.Value)}";
        }
        string displayName = !string.IsNullOrWhiteSpace(workspace.Alias)
            ? workspace.Alias
            : !string.IsNullOrWhiteSpace(workspace.Name) ? workspace.Name : "Runner";
        return new CharacterRosterDocumentIdentity(locator, displayName);
    }

    private static void RememberRosterLocator(CharacterWorkspaceId? workspaceId, string locator)
    {
        if (workspaceId is null || string.IsNullOrWhiteSpace(locator))
            return;
        Preferences.Default.Set(RosterLocatorPreferencePrefix + workspaceId.Value.Value, locator.Trim());
    }

    public async Task SelectTabAsync(string tabId, CancellationToken cancellationToken = default)
    {
        await _presenter.SelectTabAsync(tabId, cancellationToken);
        await _shellPresenter.SelectTabAsync(tabId, cancellationToken);
        RefreshSurface();
    }

    internal WorkspaceSurfaceActionDefinition? ResolveSr5ConditionMonitorAction()
    {
        CharacterOverviewState state = State;
        ShellState shell = _shellPresenter.State;
        if (state.WorkspaceId is null || state.DisplayOwnerContext is not { IsValid: true } owner
            || state.Session.OwnerContext != owner || shell.OwnerContext != owner)
            return null;

        // Resolve the destination through the injected catalog without loading
        // a tab's unrelated default section (Combat defaults to weapons).
        var actions = state.NavigationTabs
            .Where(tab => string.Equals(tab.RulesetId, "sr5", StringComparison.OrdinalIgnoreCase)
                && _availability.IsNavigationTabEnabled(tab, state))
            .SelectMany(tab => _surfaceResolver.Resolve(state, shell with { ActiveTabId = tab.Id }).WorkspaceActions)
            .Where(action => action.Kind == WorkspaceSurfaceActionKind.Section
                && action.TargetId == "conditionmonitor"
                && string.Equals(action.RulesetId, "sr5", StringComparison.OrdinalIgnoreCase))
            .Distinct().Take(2).ToArray();
        return ReferenceEquals(State, state) && ReferenceEquals(_shellPresenter.State, shell)
            && actions.Length == 1 ? actions[0] : null;
    }

    public async Task ExecuteCommandAsync(string commandId, CancellationToken cancellationToken = default)
        => await WithWorkspaceActivationGateAsync(
            () => ExecuteCommandCoreAsync(commandId, cancellationToken),
            cancellationToken);

    private async Task ExecuteCommandCoreAsync(string commandId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandId);
        if (commandId == "new_character_origin") return;
        _notice = null;
        await PrepareOutputRequestAsync(() => _presenter.ExecuteCommandAsync(commandId, cancellationToken), cancellationToken);
        await SyncShellAsync(cancellationToken);
        await ProcessPendingOutputsAsync(cancellationToken);
    }

    public async Task HandleUiControlAsync(string controlId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(controlId);
        _notice = null;
        await PrepareOutputRequestAsync(() => _presenter.HandleUiControlAsync(controlId, cancellationToken), cancellationToken);
        await SyncShellAsync(cancellationToken);
        await ProcessPendingOutputsAsync(cancellationToken);
    }

    public async Task ExecuteWorkspaceActionAsync(
        WorkspaceSurfaceActionDefinition action,
        CancellationToken cancellationToken = default)
        => await WithWorkspaceActivationGateAsync(
            () => ExecuteWorkspaceActionCoreAsync(action, cancellationToken),
            cancellationToken);

    private async Task ExecuteWorkspaceActionCoreAsync(
        WorkspaceSurfaceActionDefinition action,
        CancellationToken cancellationToken)
    {
        await PrepareOutputRequestAsync(() => _presenter.ExecuteWorkspaceActionAsync(action, cancellationToken), cancellationToken);
        await SyncShellAsync(cancellationToken);
        await ProcessPendingOutputsAsync(cancellationToken);
    }

    public bool IsCommandEnabled(AppCommandDefinition command)
        => command.Id != "new_character_origin" && _availability.IsCommandEnabled(command, State);

    public bool IsTabEnabled(NavigationTabDefinition tab)
        => _availability.IsNavigationTabEnabled(tab, State);

    public Task UpdateDialogFieldAsync(string fieldId, string? value, CancellationToken cancellationToken = default)
        => _presenter.UpdateDialogFieldAsync(fieldId, value, cancellationToken);

    public async Task ApplyAttributeEditAsync(
        AttributeEditRequest request,
        CancellationToken cancellationToken = default)
        => await WithWorkspaceActivationGateAsync(
            () => ApplyAttributeEditCoreAsync(request, cancellationToken),
            cancellationToken);

    private async Task ApplyAttributeEditCoreAsync(
        AttributeEditRequest request,
        CancellationToken cancellationToken)
    {
        await _presenter.ApplyAttributeEditAsync(request, cancellationToken);
        _notice = State.Error is null ? "Attribute updated." : null;
        await SyncShellAsync(cancellationToken);
        NotifyChanged();
    }

    public async Task ApplyOriginDossierEditAsync(
        OriginDossierEditRequest request,
        CancellationToken cancellationToken = default)
    {
        CharacterOverviewState original = State;
        await WithWorkspaceActivationGateAsync(
            () => ApplyOriginDossierEditCoreAsync(original, request, cancellationToken),
            cancellationToken);
    }

    private async Task ApplyOriginDossierEditCoreAsync(
        CharacterOverviewState original,
        OriginDossierEditRequest request,
        CancellationToken cancellationToken)
    {
        if (!IsNativeEditDisplayCurrent(original)) return;
        if (StandaloneOriginDossierBlockReason(State) is { } reason)
        {
            _notice = reason;
            NotifyChanged();
            return;
        }
        await _presenter.ApplyOriginDossierEditAsync(request, cancellationToken);
        _notice = State.Error is null ? "Dossier updated." : null;
        await SyncShellAsync(cancellationToken);
        NotifyChanged();
    }

    public async Task<bool> ApplyCharacterNotesEditAsync(
        CharacterNotesEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        CharacterOverviewState original = State;
        if (original.WorkspaceId != request.WorkspaceId
            || original.ContentRevision != request.ExpectedContentRevision
            || original.DisplayOwnerContext != request.OriginalOwner
            || !IsNativePersistenceOwnerCurrent(request.OriginalOwner))
        {
            throw new InvalidOperationException(
                "This runner changed while its notes were open. Reopen Notes before saving.");
        }

        CharacterProfileSection profile = original.Profile
            ?? throw new InvalidOperationException("Open a runner before editing Notes.");
        var command = new UpdateWorkspaceMetadata(profile.Name, profile.Alias, request.CharacterNotes)
            {
                GameNotes = request.GameNotes,
                GroupNotes = request.GroupNotes
            };
        if (request.OriginalOwner is { } owner)
        {
            if (_presenter is not IOwnerBoundWorkspacePersistencePresenter bound)
                throw new InvalidOperationException("Original-account Notes persistence is unavailable.");
            CommandResult<WorkspaceMetadataResult> updated = await bound.UpdateMetadataAsync(
                owner, request.WorkspaceId, request.ExpectedContentRevision, command, cancellationToken);
            if (!updated.Success || updated.Value is null
                || !IsNativePersistenceViewCurrent(original, updated.Value.ContentRevision)) return false;
            CommandResult<WorkspaceSaveReceipt> saved = await bound.SaveAsync(
                owner, request.WorkspaceId, updated.Value.ContentRevision, cancellationToken);
            if (!saved.Success || saved.Value is null || saved.Value.Id != request.WorkspaceId
                || saved.Value.SavedRevision != updated.Value.ContentRevision
                || !IsNativePersistenceViewCurrent(original, saved.Value.ContentRevision)) return false;
        }
        else
        {
            await _presenter.UpdateMetadataAsync(command, cancellationToken);
            if (State.Error is not null || State.WorkspaceId != original.WorkspaceId) return false;
            await _presenter.SaveAsync(cancellationToken);
            if (State.Error is not null || State.WorkspaceId != original.WorkspaceId) return false;
        }
        long persistedRevision = State.ContentRevision;
        using var postCommitBudget = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try { await SyncShellAsync(postCommitBudget.Token); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Only shell follow-up is optional here: Metadata and Save have both
            // already returned canonical success. Never replay them on cancellation.
        }
        if (!IsNativePersistenceViewCurrent(original, persistedRevision)) return false;
        _characterNotesOwner = original.DisplayOwnerContext;
        _characterNotesWorkspaceId = request.WorkspaceId;
        _characterNotesRevision = persistedRevision;
        _characterNotes = request.CharacterNotes;
        _gameNotes = request.GameNotes;
        _groupNotes = request.GroupNotes;
        ShowDurableSaveFeedback(new(request.WorkspaceId, persistedRevision)
            { OriginalOwner = original.DisplayOwnerContext }, "Notes saved.");
        NotifyChanged();
        return true;
    }

    public Task ApplyCollectionMutationAsync(
        WorkspaceCollectionMutationRequest request,
        CancellationToken cancellationToken = default)
    {
        // Compatibility callers also retain display authority before queueing.
        // Native editors additionally pass the exact original rendered frame.
        CharacterOverviewState expected = State;
        return TryApplyBoundCollectionMutationAsync(request, expected, () => true, cancellationToken);
    }

    /// <summary>
    /// An adaptive inspector can be replaced while waiting for workspace activation.
    /// Recheck its captured document and render binding inside the same gate used
    /// by activation, before the existing typed presenter mutation is entered.
    /// </summary>
    internal Task<bool> TryApplyBoundCollectionMutationAsync(
        WorkspaceCollectionMutationRequest request,
        CharacterOverviewState expected,
        Func<bool> isCurrentInspector,
        CancellationToken cancellationToken = default)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(expected);
            ArgumentNullException.ThrowIfNull(isCurrentInspector);
            cancellationToken.ThrowIfCancellationRequested();
            CharacterOverviewState current = State;
            if (_disposed || current.IsBusy || current.Error is not null
                || expected.WorkspaceId is null
                || expected.ContentRevision <= 0
                || current.WorkspaceId != expected.WorkspaceId
                || current.DisplayOwnerContext != expected.DisplayOwnerContext
                || !IsNativePersistenceOwnerCurrent(expected.DisplayOwnerContext)
                || current.ContentRevision != expected.ContentRevision
                || current.SavedRevision != expected.SavedRevision
                || !string.Equals(current.ActiveSectionId, expected.ActiveSectionId, StringComparison.Ordinal)
                || !ReferenceEquals(current.ActiveCollectionEditor, expected.ActiveCollectionEditor)
                || expected.ActiveCollectionEditor is null
                || expected.ActiveCollectionEditor.Items.Count(item =>
                    CollectionItemEditorPage.TargetsMatch(item.Target, request.Target)) != 1
                || !isCurrentInspector())
                return false;

            return await ApplyCollectionMutationCoreAsync(request, expected, cancellationToken);
        }, cancellationToken);

    private async Task<bool> ApplyCollectionMutationCoreAsync(
        WorkspaceCollectionMutationRequest request,
        CharacterOverviewState expected,
        CancellationToken cancellationToken)
    {
        if (expected.DisplayOwnerContext is { } owner)
        {
            if (_presenter is not IOwnerBoundWorkspaceMutationPresenter bound) return false;
            // Dispatched is not a receipt: Core may have run even if observation
            // was lost. Preserve the presenter's recovery without retrying.
            await bound.ApplyCollectionMutationAsync(request, owner, cancellationToken);
        }
        else
        {
            if (_client is IOwnerBoundWorkspaceMutationClient) return false;
            await _presenter.ApplyCollectionMutationAsync(request, cancellationToken);
        }
        if (!HasCurrentCollectionObservation()) return false;
        await SyncShellAsync(cancellationToken);
        if (!HasCurrentCollectionObservation()) return false;
        _notice = "Runner item updated.";
        NotifyChanged();
        return true;

        // Current UI feedback only, not a canonical receipt or checkpoint.
        // A no-op/unknown observation gets no applied feedback and no retry.
        bool HasCurrentCollectionObservation()
            => !_disposed && !State.IsBusy && State.Error is null
               && State.WorkspaceId == expected.WorkspaceId
               && State.DisplayOwnerContext == expected.DisplayOwnerContext
               && IsNativePersistenceOwnerCurrent(expected.DisplayOwnerContext)
               && State.SavedRevision == expected.SavedRevision
               && expected.ContentRevision < long.MaxValue
               && State.ContentRevision == expected.ContentRevision + 1;
    }

    public async Task AttachLinkedCharacterAsync(
        WorkspaceCollectionItemTarget target,
        CancellationToken cancellationToken = default)
        => _ = await TryAttachBoundLinkedCharacterAsync(target, State, () => true, cancellationToken);

    public async Task RemoveLinkedCharacterAsync(
        WorkspaceCollectionItemTarget target,
        CancellationToken cancellationToken = default)
        => _ = await TryRemoveBoundLinkedCharacterAsync(target, State, () => true, cancellationToken);

    public async Task ApplyConditionMonitorEditAsync(
        ConditionMonitorEditRequest request,
        CancellationToken cancellationToken = default)
    {
        CharacterOverviewState original = State;
        if (!await TryApplyBoundConditionMonitorEditAsync(request, original, () => true, cancellationToken))
            throw new InvalidOperationException(
                "The damage change could not be verified for the original runner. Reopen it to review the outcome before retrying.");
    }

    private async Task<bool> ApplyConditionMonitorEditCoreAsync(
        ConditionMonitorEditRequest request,
        CharacterOverviewState original,
        CancellationToken cancellationToken)
    {
        if (original.DisplayOwnerContext is not { IsValid: true } owner
            || original.WorkspaceId is not { } workspaceId
            || _presenter is not IOwnerBoundWorkspaceMutationPresenter bound)
            return false;
        CommandResult<WorkspaceRevisionReceipt> result = await bound.ApplyConditionMonitorEditAsync(
            request, owner, workspaceId, original.ContentRevision, cancellationToken);
        if (!result.Success || result.Outcome != WorkspaceOperationOutcome.Success
            || result.Value is not { } receipt
            || receipt.Id != workspaceId || original.ContentRevision == long.MaxValue
            || receipt.ContentRevision != original.ContentRevision + 1
            || (receipt.SavedRevision != original.SavedRevision
                && receipt.SavedRevision != receipt.ContentRevision))
            return Unverified();
        if (receipt.SavedRevision == receipt.ContentRevision)
        {
            // Source-derived corrections checkpoint atomically. Join the same
            // original-owner read as the wizard; never Save again or infer a
            // checkpoint from the refreshed monitor.
            var saved = await ReadConditionCheckpointAsync(owner, workspaceId, receipt, cancellationToken);
            if (!saved.Success || saved.Outcome != WorkspaceOperationOutcome.Success
                || saved.Value is not { } checkpoint) return Unverified();
            await PublishConditionCheckpointAsync(original, owner, checkpoint);
            return true;
        }
        // Uncaptured legacy sources still produce a dirty edit, not a save.
        if (!IsNativeMutationObservationCurrent(original, receipt.ContentRevision)
            || State.SavedRevision != original.SavedRevision) return Unverified();
        await SyncShellAsync(cancellationToken);
        if (!IsNativeMutationObservationCurrent(original, receipt.ContentRevision)
            || State.SavedRevision != original.SavedRevision) return Unverified();
        _notice = "Damage track updated.";
        NotifyChanged();
        return true;

        bool Unverified()
        {
            if (State.DisplayOwnerContext == owner && State.WorkspaceId == workspaceId)
            {
                _notice = "The damage change could not be verified for the original runner. Reopen it to review the outcome before retrying.";
                NotifyChanged();
            }
            return false;
        }
    }

    internal Task<bool> TryApplyBoundConditionMonitorEditAsync(
        ConditionMonitorEditRequest request,
        CharacterOverviewState expected,
        Func<bool> isCurrentInspector,
        CancellationToken cancellationToken = default)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            CharacterOverviewState current = State;
            if (!IsNativeEditDisplayCurrent(expected)
                || expected.WorkspaceId is null
                || current.WorkspaceId != expected.WorkspaceId
                || current.ContentRevision != expected.ContentRevision
                || current.SavedRevision != expected.SavedRevision
                || !string.Equals(current.ActiveSectionId, expected.ActiveSectionId, StringComparison.Ordinal)
                || !ReferenceEquals(current.ActiveConditionMonitor, expected.ActiveConditionMonitor)
                || expected.ActiveConditionMonitor is not { CareerEditable: true } monitor
                || monitor.Tracks.Count(track => track.Track == request.Track) != 1
                || !isCurrentInspector())
                return false;

            return await ApplyConditionMonitorEditCoreAsync(request, expected, cancellationToken);
        }, cancellationToken);

    /// <summary>
    /// Wizard-only confirmation also checkpoints dirty legacy edits. Null is
    /// not proof of no mutation:
    /// callers must retain their durable Applying journal and must not replay.
    /// </summary>
    internal Task<WorkspaceSaveReceipt?> TryApplyAndSaveBoundConditionMonitorEditAsync(
        ConditionMonitorEditRequest request,
        CharacterOverviewState expected,
        Func<bool> isCurrentReview,
        CancellationToken cancellationToken = default)
        => WithWorkspaceActivationGateAsync<WorkspaceSaveReceipt?>(async () =>
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(expected);
            ArgumentNullException.ThrowIfNull(isCurrentReview);
            cancellationToken.ThrowIfCancellationRequested();
            CharacterOverviewState current = State;
            if (!IsNativeEditDisplayCurrent(expected)
                || expected.IsDirty || expected.ContentRevision != expected.SavedRevision
                || expected.ContentRevision == long.MaxValue
                || expected.WorkspaceId is not { } workspaceId
                || expected.DisplayOwnerContext is not { IsValid: true } owner
                || current.WorkspaceId != workspaceId
                || !ReferenceEquals(current.ActiveConditionMonitor, expected.ActiveConditionMonitor)
                || expected.ActiveConditionMonitor is not { CareerEditable: true } monitor
                || !Sr5PlaytimeDamageIntegrity.IsSupportedTrack(request.Track)
                || monitor.Tracks.Count(track => track.Track == request.Track) != 1
                || _presenter is not IOwnerBoundWorkspaceMutationPresenter bound
                || _presenter is not IOwnerBoundWorkspacePersistencePresenter persistence
                || !isCurrentReview())
                return null;

            // Pass the issued frame's stamp through both operations. Neither the
            // queue nor a postcommit continuation may recapture the current user.
            CommandResult<WorkspaceRevisionReceipt> mutation = await bound.ApplyConditionMonitorEditAsync(
                request, owner, workspaceId, expected.ContentRevision, cancellationToken);
            if (!mutation.Success || mutation.Outcome != WorkspaceOperationOutcome.Success
                || mutation.Value is not { } committed
                || committed.Id != workspaceId
                || committed.ContentRevision != expected.ContentRevision + 1
                || (committed.SavedRevision != expected.SavedRevision
                    && committed.SavedRevision != committed.ContentRevision))
                return null;

            // Once dispatched, page departure does not authorize cancellation or
            // replay. The runtime still requires this exact live account for Save.
            // Typed source-derived correction already atomically checkpoints its
            // receipt. Do not issue a second write after that canonical commit.
            CommandResult<WorkspaceSaveReceipt> saved = committed.SavedRevision == committed.ContentRevision
                ? await ReadConditionCheckpointAsync(owner, workspaceId, committed, cancellationToken)
                : await persistence.SaveAsync(owner, workspaceId, committed.ContentRevision, cancellationToken);
            if (!saved.Success || saved.Outcome != WorkspaceOperationOutcome.Success
                || saved.Value is not { } receipt
                || receipt.Id != workspaceId
                || receipt.ContentRevision != committed.ContentRevision
                || receipt.SavedRevision != committed.ContentRevision)
                return null;

            await PublishConditionCheckpointAsync(expected, owner, receipt);
            return receipt;
        }, cancellationToken);

    private async Task PublishConditionCheckpointAsync(CharacterOverviewState expected,
        OwnerContextStamp owner, WorkspaceSaveReceipt receipt)
    {
        // A joined canonical receipt stays known even when its original view
        // can no longer publish. Current display truth only gates feedback.
        try
        {
            if (!IsNativeMutationObservationCurrent(expected, receipt.ContentRevision)
                || State.SavedRevision != receipt.SavedRevision || State.IsDirty) return;
            // A condition checkpoint does not change the selected runner. If the
            // presenter already published the exact saved roster, only refresh
            // the display. An unrelated shell sync must not hold up the receipt.
            CharacterOverviewState saved = State;
            ShellState shell = _shellPresenter.State;
            if (CanReuseCareerNonstructuralShell(expected, saved)
                && ReferenceEquals(State, saved) && ReferenceEquals(_shellPresenter.State, shell)
                && (_client is not IOwnerBoundShellStateClient bound || bound.CaptureOwnerContext() == owner))
            {
                RefreshSurface();
            }
            else
            {
                using var postCommitBudget = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await RefreshShellAfterCareerNonstructuralSaveAsync(expected, postCommitBudget.Token);
            }
            if (!IsNativeMutationObservationCurrent(expected, receipt.ContentRevision)
                || State.SavedRevision != receipt.SavedRevision || State.IsDirty) return;
            ShowDurableSaveFeedback(new(receipt.Id, receipt.SavedRevision) { OriginalOwner = owner },
                "Damage saved.");
            NotifySaveFeedbackProgress();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Includes subscriber exceptions and lost/cancelled observations.
            // They cannot erase the known save or authorize a second write.
        }
    }

    private async Task<CommandResult<WorkspaceSaveReceipt>> ReadConditionCheckpointAsync(
        Chummer.Application.Owners.OwnerContextStamp owner, CharacterWorkspaceId id,
        WorkspaceRevisionReceipt committed, CancellationToken token)
    {
        if (_client is not IOwnerBoundWorkspaceMutationClient client)
            return new(false, null, "Condition checkpoint read is unavailable.", WorkspaceOperationOutcome.Unavailable);
        var observed = await client.GetWorkspaceAsync(owner, id, token);
        if (!observed.Success || observed.Outcome != WorkspaceOperationOutcome.Success
            || observed.Value is not { } saved || saved.Id != id
            || saved.ContentRevision != committed.ContentRevision || saved.SavedRevision != committed.ContentRevision)
            return new(false, null, "The committed condition checkpoint could not be read.", WorkspaceOperationOutcome.Unavailable);
        return new(true, new(id, saved.Document.Content.Length, saved.Document.RulesetId,
            ContentRevision: saved.ContentRevision, SavedRevision: saved.SavedRevision), null, WorkspaceOperationOutcome.Success);
    }

    public Task<CareerReputationEditorState?> PrepareCareerReputationEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCareerReputationEditAsync(cancellationToken);

    public async Task<bool> ApplyCareerReputationEditAsync(
        CareerReputationEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        CharacterOverviewState original = State;
        if (original.WorkspaceId != request.WorkspaceId
            || original.ContentRevision != request.ExpectedContentRevision
            || original.DisplayOwnerContext != request.OriginalOwner
            || !IsNativePersistenceOwnerCurrent(request.OriginalOwner))
        {
            throw new InvalidOperationException(
                "This runner changed while reputation was open. Reopen Reputation before saving.");
        }

        if (original.DisplayOwnerContext is { } owner)
        {
            if (_presenter is not IOwnerBoundWorkspaceMutationPresenter bound)
                throw new InvalidOperationException("Original-account reputation editing is unavailable.");
            var result = await bound.ApplyCareerReputationEditAsync(request, owner, cancellationToken);
            return await CompleteOriginalMutationSaveAsync(original, result, "Reputation saved.", cancellationToken);
        }
        await _presenter.ApplyCareerReputationEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Reputation saved.", cancellationToken);
        return State.Error is null && IsNativePersistenceViewCurrent(original, State.ContentRevision);
    }

    public async Task<bool> ApplyBurnStreetCredAsync(
        BurnStreetCredRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        CharacterOverviewState original = State;
        if (original.WorkspaceId != request.WorkspaceId
            || original.ContentRevision != request.ExpectedContentRevision
            || original.DisplayOwnerContext != request.OriginalOwner
            || !IsNativePersistenceOwnerCurrent(request.OriginalOwner))
        {
            throw new InvalidOperationException(
                "This runner changed while reputation was open. Reopen Reputation before burning Street Cred.");
        }

        if (original.DisplayOwnerContext is { } owner)
        {
            if (_presenter is not IOwnerBoundWorkspaceMutationPresenter bound)
                throw new InvalidOperationException("Original-account Street Cred editing is unavailable.");
            var result = await bound.ApplyBurnStreetCredAsync(request, owner, cancellationToken);
            return await CompleteOriginalMutationSaveAsync(original, result, "2 Street Cred burned.", cancellationToken);
        }
        await _presenter.ApplyBurnStreetCredAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("2 Street Cred burned.", cancellationToken);
        return State.Error is null && IsNativePersistenceViewCurrent(original, State.ContentRevision);
    }

    // The edit has already run. Read State again after Save because the save
    // itself may fail. Always refresh the shell before notifying the page.
    private async Task SaveAndRefreshAfterEditAsync(string successNotice, CancellationToken cancellationToken)
    {
        if (State.Error is null)
        {
            await _presenter.SaveAsync(cancellationToken);
        }
        _notice = State.Error is null ? successNotice : null;
        await SyncShellAsync(cancellationToken);
        NotifyChanged();
    }

    private async Task<bool> CompleteOriginalMutationSaveAsync(CharacterOverviewState original,
        CommandResult<WorkspaceRevisionReceipt> mutation, string notice, CancellationToken ct)
    {
        if (!mutation.Success || mutation.Outcome != WorkspaceOperationOutcome.Success || mutation.Value is not { } committed
            || original.WorkspaceId != committed.Id
            || !IsNativePersistenceViewCurrent(original, committed.ContentRevision)) return false;
        if (original.DisplayOwnerContext is not { } owner
            || _presenter is not IOwnerBoundWorkspacePersistencePresenter persistence)
            throw new InvalidOperationException("The edit committed, but original-account Save is unavailable. Reload to review it.");
        CommandResult<WorkspaceSaveReceipt> saved = await persistence.SaveAsync(
            owner, committed.Id, committed.ContentRevision, ct);
        if (!saved.Success || saved.Outcome != WorkspaceOperationOutcome.Success
            || saved.Value is not { } receipt || receipt.Id != committed.Id
            || receipt.ContentRevision != committed.ContentRevision
            || receipt.SavedRevision != committed.ContentRevision
            || !IsNativePersistenceViewCurrent(original, receipt.ContentRevision)) return false;
        using var postCommitBudget = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try { await SyncShellAsync(postCommitBudget.Token); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Both writes have joined. A failed shell observation must not retry them.
        }
        if (!IsNativePersistenceViewCurrent(original, receipt.ContentRevision)) return false;
        ShowDurableSaveFeedback(new(receipt.Id, receipt.SavedRevision) { OriginalOwner = owner }, notice);
        NotifyChanged();
        return true;
    }

    public Task<SituationalModifiersEditorState?> PrepareSituationalModifiersEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareSituationalModifiersEditAsync(cancellationToken);

    public async Task ApplySituationalModifiersEditAsync(
        SituationalModifiersEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while situational modifiers were open. Reopen them before saving.");
        }

        await _presenter.ApplySituationalModifiersEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Situational modifiers saved.", cancellationToken);
    }

    public Task<PrimaryArmEditorState?> PreparePrimaryArmEditAsync(
        CancellationToken cancellationToken = default)
        => PreparePrimaryArmEditAsync(State, cancellationToken);

    internal async Task<PrimaryArmEditorState?> PreparePrimaryArmEditAsync(
        CharacterOverviewState original, CancellationToken cancellationToken = default)
    {
        if (!IsNativeEditDisplayCurrent(original)) return null;
        PrimaryArmEditorState? editor = await _presenter.PreparePrimaryArmEditAsync(cancellationToken);
        if (editor is null || !IsNativeEditDisplayCurrent(original)
            || editor.WorkspaceId != original.WorkspaceId
            || editor.ContentRevision != original.ContentRevision) return null;
        _primaryArmEditors.GetValue(editor, _ => original);
        return editor;
    }

    internal bool IsPrimaryArmEditorCurrent(PrimaryArmEditorState editor)
        => _primaryArmEditors.TryGetValue(editor, out CharacterOverviewState? original)
           && editor.WorkspaceId == original.WorkspaceId
           && editor.ContentRevision == original.ContentRevision
           && IsNativeEditDisplayCurrent(original);

    internal Task<bool> TryApplyBoundPrimaryArmEditAsync(
        PrimaryArmEditorState editor, string value, Func<bool> isCurrentEditor,
        CancellationToken cancellationToken = default)
    {
        if (!_primaryArmEditors.TryGetValue(editor, out CharacterOverviewState? original))
            return Task.FromResult(false);
        return WithWorkspaceActivationGateAsync(
            () => !isCurrentEditor() ? Task.FromResult(false)
                : ApplyPrimaryArmEditCoreAsync(
                    new(editor.WorkspaceId, editor.ContentRevision, value), original, cancellationToken),
            cancellationToken);
    }

    internal bool IsPrimaryArmSaveCurrent(PrimaryArmEditorState editor)
        => _primaryArmEditors.TryGetValue(editor, out CharacterOverviewState? original)
           && original.ContentRevision < long.MaxValue
           && IsNativeMutationObservationCurrent(original, original.ContentRevision + 1)
           && State.SavedRevision == original.ContentRevision + 1;

    public async Task ApplyPrimaryArmEditAsync(
        PrimaryArmEditRequest request,
        CancellationToken cancellationToken = default)
    {
        CharacterOverviewState original = State;
        if (!await WithWorkspaceActivationGateAsync(
            () => ApplyPrimaryArmEditCoreAsync(request, original, cancellationToken), cancellationToken))
            throw new InvalidOperationException(
                "The primary-arm change could not be verified for the original runner. Reopen it to review the outcome before retrying.");
    }

    private async Task<bool> ApplyPrimaryArmEditCoreAsync(
        PrimaryArmEditRequest request,
        CharacterOverviewState original,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!IsNativeEditDisplayCurrent(original)
            || original.WorkspaceId != request.WorkspaceId
            || original.ContentRevision != request.ExpectedContentRevision
            || original.DisplayOwnerContext is not { IsValid: true } owner
            || _presenter is not IOwnerBoundWorkspaceMutationPresenter bound
            || _presenter is not IOwnerBoundWorkspacePersistencePresenter persistence)
            return false;

        CommandResult<WorkspaceRevisionReceipt> mutation = await bound.ApplyPrimaryArmEditAsync(
            request, owner, cancellationToken);
        if (!mutation.Success || mutation.Value is not { } committed
            || committed.Id != request.WorkspaceId || original.ContentRevision == long.MaxValue
            || committed.ContentRevision != original.ContentRevision + 1
            || committed.SavedRevision != original.SavedRevision
            || !IsNativeMutationObservationCurrent(original, committed.ContentRevision)) return false;
        CommandResult<WorkspaceSaveReceipt> saved = await persistence.SaveAsync(
            owner, committed.Id, committed.ContentRevision, cancellationToken);
        if (!saved.Success || saved.Value is not { } receipt || receipt.Id != committed.Id
            || receipt.ContentRevision != committed.ContentRevision
            || receipt.SavedRevision != committed.ContentRevision
            || !IsNativeMutationObservationCurrent(original, receipt.ContentRevision)
            || State.SavedRevision != receipt.SavedRevision) return false;
        using var postCommitBudget = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try { await SyncShellAsync(postCommitBudget.Token); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Both canonical calls joined. Never replay them on observation failure.
            return false;
        }
        if (!IsNativeMutationObservationCurrent(original, receipt.ContentRevision)
            || State.SavedRevision != receipt.SavedRevision) return false;
        ShowDurableSaveFeedback(new(receipt.Id, receipt.SavedRevision) { OriginalOwner = owner },
            "Primary arm saved.");
        NotifyChanged();
        return true;
    }

    private bool IsNativeEditDisplayCurrent(CharacterOverviewState original)
        => !_disposed && !State.IsBusy && State.Error is null && State.ConflictState is null
           && original.WorkspaceId is not null && original.ContentRevision > 0
           && State.WorkspaceId == original.WorkspaceId
           && State.ContentRevision == original.ContentRevision
           && State.SavedRevision == original.SavedRevision
           && ReferenceEquals(State.Profile, original.Profile)
           && State.ActiveTabId == original.ActiveTabId
           && State.ActiveActionId == original.ActiveActionId
           && State.ActiveSectionId == original.ActiveSectionId
           && State.DisplayOwnerContext == original.DisplayOwnerContext
           && State.Session.OwnerContext == original.DisplayOwnerContext
           && _shellPresenter.State.OwnerContext == original.DisplayOwnerContext
           && IsNativePersistenceOwnerCurrent(original.DisplayOwnerContext);

    private bool IsNativeMutationObservationCurrent(CharacterOverviewState original, long revision)
        => !_disposed && !State.IsBusy && State.Error is null && State.ConflictState is null
           && State.Session.ActiveWorkspaceId == original.WorkspaceId
           && State.Session.OwnerContext == original.DisplayOwnerContext
           && IsNativePersistenceViewCurrent(original, revision);

    public Task<CareerMugshotEditorState?> PrepareCareerMugshotEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCareerMugshotEditAsync(cancellationToken);

    public async Task ApplyCareerMugshotMainEditAsync(
        CareerMugshotMainEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Mugshots was open. Reopen it before saving.");
        }

        await _presenter.ApplyCareerMugshotMainEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Main Mugshot state saved.", cancellationToken);
    }

    public async Task ApplyCareerMugshotDeleteAsync(
        CareerMugshotDeleteRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Mugshots was open. Reopen it before deleting.");
        }

        await _presenter.ApplyCareerMugshotDeleteAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Selected mugshot deleted.", cancellationToken);
    }

    public Task<CreationMugshotEditorState?> PrepareCreationMugshotEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCreationMugshotEditAsync(cancellationToken);

    public async Task ApplyCreationMugshotMainEditAsync(
        CreationMugshotMainEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This Creation runner changed while Mugshots was open. Reopen it before saving.");
        }

        await _presenter.ApplyCreationMugshotMainEditAsync(request, cancellationToken);
        if (State.Error is null)
        {
            await _presenter.SaveAsync(cancellationToken);
        }
        _notice = State.Error is null ? "Creation Main Mugshot state saved." : null;
        await SyncShellAsync(cancellationToken);
        NotifyChanged();
    }

    public async Task ApplyCreationMugshotDeleteAsync(
        CreationMugshotDeleteRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This Creation runner changed while Mugshots was open. Reopen it before deleting.");
        }

        await _presenter.ApplyCreationMugshotDeleteAsync(request, cancellationToken);
        if (State.Error is null)
        {
            await _presenter.SaveAsync(cancellationToken);
        }
        _notice = State.Error is null ? "Selected Creation mugshot deleted." : null;
        await SyncShellAsync(cancellationToken);
        NotifyChanged();
    }

    public Task<GroupMembershipEditorState?> PrepareGroupMembershipEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareGroupMembershipEditAsync(cancellationToken);

    public async Task ApplyGroupMembershipEditAsync(
        GroupMembershipEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Group Membership was open. Reopen it before saving.");
        }

        await _presenter.ApplyGroupMembershipEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Group membership saved.", cancellationToken);
    }

    public Task<GroupNameEditorState?> PrepareGroupNameEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareGroupNameEditAsync(cancellationToken);

    public async Task ApplyGroupNameEditAsync(
        GroupNameEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Group Name was open. Reopen it before saving.");
        }

        await _presenter.ApplyGroupNameEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Group name saved.", cancellationToken);
    }

    public Task<TraditionNameEditorState?> PrepareTraditionNameEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareTraditionNameEditAsync(cancellationToken);

    public async Task ApplyTraditionNameEditAsync(
        TraditionNameEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Tradition Name was open. Reopen it before saving.");
        }

        await _presenter.ApplyTraditionNameEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Tradition name saved.", cancellationToken);
    }

    public Task<TraditionDrainEditorState?> PrepareTraditionDrainEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareTraditionDrainEditAsync(cancellationToken);

    public async Task ApplyTraditionDrainEditAsync(
        TraditionDrainEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Tradition Drain was open. Reopen it before saving.");
        }

        await _presenter.ApplyTraditionDrainEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Tradition drain attributes saved.", cancellationToken);
    }

    public Task<TraditionSpiritCategoryEditorState?> PrepareTraditionSpiritCategoryEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareTraditionSpiritCategoryEditAsync(cancellationToken);

    public async Task ApplyTraditionSpiritCategoryEditAsync(
        TraditionSpiritCategoryEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Spirit Categories was open. Reopen it before saving.");
        }

        await _presenter.ApplyTraditionSpiritCategoryEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Tradition spirit categories saved.", cancellationToken);
    }

    public Task<ArmorTreeFlagEditorState?> PrepareArmorTreeFlagEditAsync(
        Guid armorId,
        CancellationToken cancellationToken = default)
        => _presenter.PrepareArmorTreeFlagEditAsync(armorId, cancellationToken);

    public async Task ApplyArmorTreeFlagEditAsync(
        ArmorTreeFlagEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Armor Flags was open. Reopen it before saving.");
        }

        await _presenter.ApplyArmorTreeFlagEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Armor-tree flags saved.", cancellationToken);
    }

    public Task<GearStolenEditorState?> PrepareGearStolenEditAsync(
        Guid rootGearId,
        CancellationToken cancellationToken = default)
        => _presenter.PrepareGearStolenEditAsync(rootGearId, cancellationToken);

    public async Task ApplyGearStolenEditAsync(
        GearStolenEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Gear Stolen was open. Reopen it before saving.");
        }

        await _presenter.ApplyGearStolenEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Gear Stolen state saved.", cancellationToken);
    }

    public Task<WeaponStolenEditorState?> PrepareWeaponStolenEditAsync(
        Guid rootWeaponId,
        CancellationToken cancellationToken = default)
        => _presenter.PrepareWeaponStolenEditAsync(rootWeaponId, cancellationToken);

    public async Task ApplyWeaponStolenEditAsync(
        WeaponStolenEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Weapon Stolen was open. Reopen it before saving.");
        }

        await _presenter.ApplyWeaponStolenEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Weapon Stolen state saved.", cancellationToken);
    }

    public Task<GearEquipmentEditorState?> PrepareGearEquipmentEditAsync(
        Guid rootGearId,
        CancellationToken cancellationToken = default)
        => _presenter.PrepareGearEquipmentEditAsync(rootGearId, cancellationToken);

    public async Task ApplyGearEquipmentEditAsync(
        GearEquipmentEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.Profile?.Created == true)
            throw new InvalidOperationException("Open Before run to change equipped gear for this runner.");
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision
            || State.DisplayOwnerContext != request.OriginalOwner
            || !IsNativePersistenceOwnerCurrent(request.OriginalOwner))
        {
            throw new InvalidOperationException(
                "This runner changed while Gear Equipped was open. Reopen it before saving.");
        }

        await _presenter.ApplyGearEquipmentEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Gear Equipped state saved.", cancellationToken);
    }

    public Task<VehicleEquipmentInstalledEditorState?> PrepareVehicleEquipmentInstalledEditAsync(
        Guid vehicleId,
        CancellationToken cancellationToken = default)
        => _presenter.PrepareVehicleEquipmentInstalledEditAsync(vehicleId, cancellationToken);

    public async Task ApplyVehicleEquipmentInstalledEditAsync(
        VehicleEquipmentInstalledEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Vehicle Installed was open. Reopen it before saving.");
        }

        await _presenter.ApplyVehicleEquipmentInstalledEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Vehicle Installed state saved.", cancellationToken);
    }

    public Task<VehicleDataProcessingFirewallSwapEditorState?> PrepareVehicleDataProcessingFirewallSwapEditAsync(
        Guid vehicleId,
        CancellationToken cancellationToken = default)
        => _presenter.PrepareVehicleDataProcessingFirewallSwapEditAsync(vehicleId, cancellationToken);

    public async Task ApplyVehicleDataProcessingFirewallSwapEditAsync(
        VehicleDataProcessingFirewallSwapEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
            throw new InvalidOperationException(
                "This runner changed while Vehicle Matrix swapping was open. Reopen it.");
        await _presenter.ApplyVehicleDataProcessingFirewallSwapEditAsync(request, cancellationToken);
        if (State.Error is null) await _presenter.SaveAsync(cancellationToken);
        _notice = State.Error is null ? "Vehicle Matrix values swapped." : null;
        await SyncShellAsync(cancellationToken);
        NotifyChanged();
    }

    public Task<CyberwareMatrixSwapEditorState?> PrepareCyberwareMatrixSwapEditAsync(
        Guid cyberwareId,
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCyberwareMatrixSwapEditAsync(cyberwareId, cancellationToken);

    public async Task ApplyCyberwareMatrixSwapEditAsync(
        CyberwareMatrixSwapEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Cyberware Matrix swapping was open. Reopen it.");
        }

        await _presenter.ApplyCyberwareMatrixSwapEditAsync(request, cancellationToken);
        if (State.Error is null)
            await _presenter.SaveAsync(cancellationToken);
        _notice = State.Error is null ? "Cyberware Matrix values swapped." : null;
        await SyncShellAsync(cancellationToken);
        NotifyChanged();
    }

    public Task<WeaponMatrixSwapEditorState?> PrepareWeaponMatrixSwapEditAsync(
        Guid weaponId,
        CancellationToken cancellationToken = default)
        => _presenter.PrepareWeaponMatrixSwapEditAsync(weaponId, cancellationToken);

    public async Task ApplyWeaponMatrixSwapEditAsync(
        WeaponMatrixSwapEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.Profile?.Created != true
            || State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This Career runner changed while Weapon Matrix swapping was open. Reopen it.");
        }

        await _presenter.ApplyWeaponMatrixSwapEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Weapon Matrix values swapped.", cancellationToken);
    }

    public Task<CareerWeaponFireEditorState?> PrepareCareerWeaponFireAsync(
        Guid weaponId,
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCareerWeaponFireAsync(weaponId, cancellationToken);

    public Task<CareerWeaponFireCatalogEditorState?> PrepareCareerWeaponFireCatalogAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCareerWeaponFireCatalogAsync(cancellationToken);

    public async Task ApplyCareerWeaponFireAsync(
        CareerWeaponFireRequest request,
        CancellationToken cancellationToken = default)
    {
        ResetWizardMutationObservation();
        ArgumentNullException.ThrowIfNull(request);
        if (State.Profile?.Created != true
            || State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This Career runner changed while Weapon firing was open. Reopen it.");
        }

        await _presenter.ApplyCareerWeaponFireAsync(request, cancellationToken)
            .ConfigureAwait(false);
        bool exactMutationApplied = State.Error is null
            && State.WorkspaceId == request.WorkspaceId
            && request.ExpectedContentRevision < long.MaxValue
            && State.ContentRevision == request.ExpectedContentRevision + 1
            && (State.IsDirty || State.SavedRevision == State.ContentRevision);
        long appliedContentRevision = exactMutationApplied ? State.ContentRevision : 0;
        if (exactMutationApplied && State.IsDirty)
        {
            await _presenter.SaveAsync(cancellationToken).ConfigureAwait(false);
        }

        bool durableState = exactMutationApplied
            && State.Error is null
            && State.WorkspaceId == request.WorkspaceId
            && State.ContentRevision == appliedContentRevision
            && State.SavedRevision == appliedContentRevision
            && !State.IsDirty;
        NativeWorkspaceAuthoritySnapshot? authority = durableState
            ? await TryRefreshWorkspaceAuthorityAsync(
                expectedWorkspaceId: request.WorkspaceId,
                expectedPayloadSha256: null,
                cancellationToken).ConfigureAwait(false)
            : null;
        bool persisted = durableState
            && (!AndroidE2EAuthority.Enabled
                || authority is not null && authority.Matches(State));
        _notice = persisted ? "Weapon ammo updated." : null;
        await SyncShellAsync(cancellationToken).ConfigureAwait(false);
        NotifyChanged();
    }

    public Task<VehicleWeaponFiringModeEditorState?> PrepareVehicleWeaponFiringModeEditAsync(
        Guid vehicleId,
        CancellationToken cancellationToken = default)
        => _presenter.PrepareVehicleWeaponFiringModeEditAsync(vehicleId, cancellationToken);

    public async Task ApplyVehicleWeaponFiringModeEditAsync(
        VehicleWeaponFiringModeEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Vehicle Weapon firing-mode editing was open. Reopen it.");
        }

        await _presenter.ApplyVehicleWeaponFiringModeEditAsync(request, cancellationToken);
        if (State.Error is null)
            await _presenter.SaveAsync(cancellationToken);
        _notice = State.Error is null ? "Vehicle Weapon firing mode saved." : null;
        await SyncShellAsync(cancellationToken);
        NotifyChanged();
    }

    public Task<GearOverclockerEditorState?> PrepareGearOverclockerEditAsync(
        Guid rootGearId,
        CancellationToken cancellationToken = default)
        => _presenter.PrepareGearOverclockerEditAsync(rootGearId, cancellationToken);

    public async Task ApplyGearOverclockerEditAsync(
        GearOverclockerEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Gear Overclocker was open. Reopen it before saving.");
        }

        await _presenter.ApplyGearOverclockerEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Gear Overclocker attribute saved.", cancellationToken);
    }

    public Task<GearAttackSwapEditorState?> PrepareGearAttackSwapEditAsync(
        Guid rootGearId,
        CancellationToken cancellationToken = default)
        => _presenter.PrepareGearAttackSwapEditAsync(rootGearId, cancellationToken);

    public async Task ApplyGearAttackSwapEditAsync(
        GearAttackSwapEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
            throw new InvalidOperationException(
                "This runner changed while Gear Attack was open. Reopen it before saving.");

        await _presenter.ApplyGearAttackSwapEditAsync(request, cancellationToken);
        if (State.Error is null)
            await _presenter.SaveAsync(cancellationToken);
        _notice = State.Error is null ? "Gear Attack value swapped." : null;
        await SyncShellAsync(cancellationToken);
        NotifyChanged();
    }

    public Task<GearSleazeSwapEditorState?> PrepareGearSleazeSwapEditAsync(Guid rootGearId,
        CancellationToken cancellationToken = default)
        => _presenter.PrepareGearSleazeSwapEditAsync(rootGearId, cancellationToken);

    public async Task ApplyGearSleazeSwapEditAsync(GearSleazeSwapEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId || State.ContentRevision != request.ExpectedContentRevision)
            throw new InvalidOperationException("This runner changed while Gear Sleaze was open. Reopen it.");
        await _presenter.ApplyGearSleazeSwapEditAsync(request, cancellationToken);
        if (State.Error is null) await _presenter.SaveAsync(cancellationToken);
        _notice = State.Error is null ? "Gear Sleaze value swapped." : null;
        await SyncShellAsync(cancellationToken); NotifyChanged();
    }

    public Task<GearDataProcessingFirewallSwapEditorState?> PrepareGearDataProcessingFirewallSwapEditAsync(
        Guid rootGearId,
        CancellationToken cancellationToken = default)
        => _presenter.PrepareGearDataProcessingFirewallSwapEditAsync(rootGearId, cancellationToken);

    public async Task ApplyGearDataProcessingFirewallSwapEditAsync(
        GearDataProcessingFirewallSwapEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Gear Data Processing or Firewall was open. Reopen it.");
        }

        await _presenter.ApplyGearDataProcessingFirewallSwapEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Gear Data Processing or Firewall value swapped.", cancellationToken);
    }

    public Task<GearWirelessEditorState?> PrepareGearWirelessEditAsync(
        Guid rootGearId,
        CancellationToken cancellationToken = default)
        => _presenter.PrepareGearWirelessEditAsync(rootGearId, cancellationToken);

    public async Task ApplyGearWirelessEditAsync(
        GearWirelessEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Gear Wireless was open. Reopen it before saving.");
        }

        await _presenter.ApplyGearWirelessEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Gear Wireless state saved.", cancellationToken);
    }

    public Task<ImprovementActiveEditorState?> PrepareImprovementActiveEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareImprovementActiveEditAsync(cancellationToken);

    public async Task ApplyImprovementActiveEditAsync(
        ImprovementActiveEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Improvement Active was open. Reopen it before saving.");
        }

        await _presenter.ApplyImprovementActiveEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Improvement active state saved.", cancellationToken);
    }

    public Task<ImprovementNotesEditorState?> PrepareImprovementNotesEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareImprovementNotesEditAsync(cancellationToken);

    public async Task ApplyImprovementNotesEditAsync(
        ImprovementNotesEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Improvement notes were open. Reopen them before saving.");
        }

        await _presenter.ApplyImprovementNotesEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Improvement notes saved.", cancellationToken);
    }

    public Task<ImprovementGroupActiveEditorState?> PrepareImprovementGroupActiveEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareImprovementGroupActiveEditAsync(cancellationToken);

    public async Task ApplyImprovementGroupActiveEditAsync(
        ImprovementGroupActiveEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Improvement groups was open. Reopen it before saving.");
        }

        await _presenter.ApplyImprovementGroupActiveEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Improvement group states saved.", cancellationToken);
    }

    public Task<ImprovementGroupAddEditorState?> PrepareImprovementGroupAddAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareImprovementGroupAddAsync(cancellationToken);

    public async Task ApplyImprovementGroupAddAsync(
        ImprovementGroupAddRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Add Improvement Group was open. Reopen it before saving.");
        }

        await _presenter.ApplyImprovementGroupAddAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Improvement group added.", cancellationToken);
    }

    public Task<FreeSpriteConversionEditorState?> PrepareFreeSpriteConversionAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareFreeSpriteConversionAsync(cancellationToken);

    public async Task ApplyFreeSpriteConversionAsync(
        FreeSpriteConversionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Convert to Free Sprite was open. Reopen it before saving.");
        }

        await _presenter.ApplyFreeSpriteConversionAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Converted to Free Sprite.", cancellationToken);
    }

    public Task<MartialArtNotesEditorState?> PrepareMartialArtNotesEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareMartialArtNotesEditAsync(cancellationToken);

    public async Task ApplyMartialArtNotesEditAsync(
        MartialArtNotesEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Martial Arts notes was open. Reopen it before saving.");
        }
        await _presenter.ApplyMartialArtNotesEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Martial Arts notes saved.", cancellationToken);
    }

    public Task<MartialArtDeleteEditorState?> PrepareMartialArtDeleteAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareMartialArtDeleteAsync(cancellationToken);

    public async Task ApplyMartialArtDeleteAsync(
        MartialArtDeleteRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Confirmed)
        {
            throw new InvalidOperationException("Martial Art deletion requires explicit confirmation.");
        }
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Martial Art deletion was open. Reopen it before saving.");
        }
        await _presenter.ApplyMartialArtDeleteAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Martial Art or Technique deleted.", cancellationToken);
    }

    public Task<CreationLifestyleDeleteEditorState?> PrepareCreationLifestyleDeleteAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCreationLifestyleDeleteAsync(cancellationToken);

    public async Task ApplyCreationLifestyleDeleteAsync(
        CreationLifestyleDeleteRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Confirmed)
        {
            throw new InvalidOperationException("Lifestyle deletion requires explicit confirmation authority.");
        }
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Lifestyle deletion was open. Reopen it before deleting.");
        }
        await _presenter.ApplyCreationLifestyleDeleteAsync(request, cancellationToken);
        if (State.Error is null)
        {
            await _presenter.SaveAsync(cancellationToken);
        }
        _notice = State.Error is null ? "Lifestyle deleted." : null;
        await SyncShellAsync(cancellationToken);
        NotifyChanged();
    }

    public Task<CareerEdgeUseEditorState?> PrepareCareerEdgeUseEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCareerEdgeUseEditAsync(cancellationToken);

    public async Task ApplyCareerEdgeUseEditAsync(
        CareerEdgeUseEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ResetWizardMutationObservation();
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Edge use was open. Reopen it before saving.");
        }

        await _presenter.ApplyCareerEdgeUseEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Edge use saved.", cancellationToken);
    }

    public Task<CareerManualKarmaEditorState?> PrepareCareerManualKarmaEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCareerManualKarmaEditAsync(cancellationToken);

    public async Task ApplyCareerManualKarmaEditAsync(
        CareerManualKarmaEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while manual Karma was open. Reopen it before saving.");
        }

        CharacterOverviewState original = State;
        _notice = null;
        await _presenter.ApplyCareerManualKarmaEditAsync(request, cancellationToken);
        // A committed edit can deliberately retire display authority when its
        // recovery/overview refresh needs review. Keep that custody intact;
        // Save must not turn this review state into an empty runner view.
        long editedRevision = original.ContentRevision < long.MaxValue
            ? original.ContentRevision + 1 : 0;
        // The typed transaction already persists and performs outbound sync.
        // Do not run a second Save/recovery pass over its reconciled revision.
        bool typedSaved = _presenter is ICharacterOverviewWizardMutationPresenter
            { LastWizardMutationResult: { Applied: true, Receipt: { } typedReceipt } }
            && typedReceipt.WorkspaceId == original.WorkspaceId
            && typedReceipt.PreviousRevision == original.ContentRevision
            && typedReceipt.CommittedRevision == editedRevision
            && original.DisplayOwnerContext is { IsValid: true } receiptOwner
            && typedReceipt.OwnerId == receiptOwner.Owner.NormalizedValue
            && !State.IsDirty && State.SavedRevision == editedRevision;
        CommandResult<WorkspaceSaveReceipt>? saved = null;
        if (!typedSaved && editedRevision > 0
            && IsNativePersistenceViewCurrent(original, editedRevision)
            && State.Session.OwnerContext == original.DisplayOwnerContext
            && State.Session.ActiveWorkspaceId == original.WorkspaceId
            && !State.IsBusy && State.Error is null && State.ConflictState is null
            && original.DisplayOwnerContext is { IsValid: true } owner
            && original.WorkspaceId is { } workspaceId
            && _presenter is IOwnerBoundWorkspacePersistencePresenter bound)
        {
            saved = await bound.SaveAsync(owner, workspaceId, editedRevision, cancellationToken);
        }
        await RefreshShellAfterCareerNonstructuralSaveAsync(original, cancellationToken);
        _notice = (typedSaved || saved is { Success: true, Value: { } receipt }
            && receipt.Id == original.WorkspaceId
            && receipt.ContentRevision == editedRevision && receipt.SavedRevision == editedRevision)
            && IsNativePersistenceViewCurrent(original, editedRevision)
            && State.Session.OwnerContext == original.DisplayOwnerContext
            && State.Session.ActiveWorkspaceId == original.WorkspaceId
            && !State.IsBusy && State.Error is null && State.ConflictState is null
            && !State.IsDirty && State.SavedRevision == editedRevision
                ? "Manual Karma saved." : null;
        NotifyChanged();
    }

    public Task<CareerManualNuyenEditorState?> PrepareCareerManualNuyenEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCareerManualNuyenEditAsync(cancellationToken);

    public async Task ApplyCareerManualNuyenEditAsync(
        CareerManualNuyenEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        CharacterOverviewState original = State;
        if (original.WorkspaceId != request.WorkspaceId
            || original.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while manual Nuyen was open. Reopen it before saving.");
        }

        CareerNonstructuralSaveAttempt attempt = BeginCareerNonstructuralSave(original);
        await _presenter.ApplyCareerManualNuyenEditAsync(request, cancellationToken);
        bool persisted = await SaveExactCareerNonstructuralSuccessorAsync(attempt, cancellationToken);
        if (persisted)
        {
            await PublishCareerNonstructuralSaveAsync(attempt, "Manual Nuyen saved.");
            return;
        }
        // Without exact durable proof, refresh/cancellation failures retain their
        // ordinary error semantics. They must not be reported as a saved edit.
        await RefreshShellAfterCareerNonstructuralSaveAsync(attempt.Original, cancellationToken);
        NotifyChanged();
    }

    private CareerNonstructuralSaveAttempt BeginCareerNonstructuralSave(CharacterOverviewState original)
    {
        if (!IsNativeMutationObservationCurrent(original, original.ContentRevision))
            throw new InvalidOperationException("The account or runner changed. Reopen it before saving.");
        var attempt = new CareerNonstructuralSaveAttempt(original,
            Interlocked.Read(ref _afterRunRewardSelectionGeneration),
            Interlocked.Increment(ref _careerNonstructuralSaveOperation));
        _notice = null;
        return attempt;
    }

    private bool IsCareerNonstructuralSuccessorCurrent(CareerNonstructuralSaveAttempt attempt)
        => Interlocked.Read(ref _careerNonstructuralSaveOperation) == attempt.Operation
           && Interlocked.Read(ref _afterRunRewardSelectionGeneration) == attempt.Selection
           && attempt.Original.ContentRevision is > 0 and < long.MaxValue
           && IsNativeMutationObservationCurrent(attempt.Original, attempt.Original.ContentRevision + 1);

    private async Task<bool> SaveExactCareerNonstructuralSuccessorAsync(
        CareerNonstructuralSaveAttempt attempt, CancellationToken cancellationToken)
    {
        if (!IsCareerNonstructuralSuccessorCurrent(attempt)) return false;
        CharacterOverviewState original = attempt.Original;
        long revision = original.ContentRevision + 1;
        // Typed Career mutations already checkpoint their exact successor. A
        // redundant Save could reconcile/replay work after that durable commit.
        if (!State.IsDirty) return State.SavedRevision == revision;

        if (original.DisplayOwnerContext is { IsValid: true } owner
            && original.WorkspaceId is { } workspaceId
            && _presenter is IOwnerBoundWorkspacePersistencePresenter persistence)
        {
            CommandResult<WorkspaceSaveReceipt> saved = await persistence.SaveAsync(
                owner, workspaceId, revision, cancellationToken);
            // This receipt remains proof even if its display has since retired.
            return saved.Success && saved.Outcome == WorkspaceOperationOutcome.Success
                && saved.Value is { } receipt && receipt.Id == workspaceId
                && receipt.ContentRevision == revision && receipt.SavedRevision == revision;
        }
        if (original.DisplayOwnerContext is not null)
            throw new InvalidOperationException(
                "The edit committed, but original-account Save is unavailable. Reload to review it.");

        // Preserve the ownerless legacy presenter contract, with exact state
        // verification after Save. No exception here is a refresh-only failure.
        await _presenter.SaveAsync(cancellationToken);
        return IsCareerNonstructuralSuccessorCurrent(attempt)
            && !State.IsDirty && State.SavedRevision == revision;
    }

    internal readonly record struct CareerSaveFeedback(bool Recorded, bool MayReturn);

    // A verified edit stays saved even when refreshing the next screen fails.
    private async Task<CareerSaveFeedback> PublishCareerNonstructuralSaveAsync(
        CareerNonstructuralSaveAttempt attempt, string notice)
    {
        // Only callers holding exact durable proof enter this observation path.
        // Departure/cancellation cannot turn its outcome into permission to retry.
        try
        {
            if (!IsCareerNonstructuralSuccessorCurrent(attempt)) return default;
            long feedbackContext = Volatile.Read(ref _saveFeedbackContextGeneration);
            bool refreshed = false;
            using var postCommitBudget = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                await RefreshShellAfterCareerNonstructuralSaveAsync(attempt.Original, postCommitBudget.Token);
                refreshed = true;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                // Shell observation failed after persistence. Keep the receipt.
            }
            if (!IsCareerNonstructuralSuccessorCurrent(attempt)
                || Volatile.Read(ref _saveFeedbackContextGeneration) != feedbackContext
                || State.IsDirty || State.SavedRevision != attempt.Original.ContentRevision + 1
                || _notice is not null) return default;
            ShowDurableSaveFeedback(new(attempt.Original.WorkspaceId!.Value, State.SavedRevision)
                { OriginalOwner = attempt.Original.DisplayOwnerContext }, notice);
            NotifySaveFeedbackProgress();
            return IsCareerNonstructuralSuccessorCurrent(attempt) ? new(true, refreshed) : default;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Lost display observations/subscribers cannot undo a verified save.
            return default;
        }
    }

    public Task<CareerCreateExpenseEditorState?> PrepareCareerCreateExpenseEditAsync(
        CharacterCareerCreateExpenseOperation operation,
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCareerCreateExpenseEditAsync(operation, cancellationToken);

    public async Task ApplyCareerCreateExpenseEditAsync(
        CareerCreateExpenseEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Create Expense was open. Reopen it before saving.");
        }

        await _presenter.ApplyCareerCreateExpenseEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Expense saved.", cancellationToken);
    }

    public Task<CareerNuyenExpenseEditorState?> PrepareCareerNuyenExpenseEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCareerNuyenExpenseEditAsync(cancellationToken);

    public async Task<bool> ApplyCareerNuyenExpenseEditAsync(
        CareerNuyenExpenseEditRequest request,
        CancellationToken cancellationToken = default)
        => (await ApplyCareerNuyenExpenseWithFeedbackAsync(request, cancellationToken)).Recorded;

    internal async Task<CareerSaveFeedback> ApplyCareerNuyenExpenseWithFeedbackAsync(
        CareerNuyenExpenseEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        CharacterOverviewState original = State;
        if (original.WorkspaceId != request.WorkspaceId
            || original.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while a Nuyen expense was open. Reopen it before saving.");
        }

        CareerNonstructuralSaveAttempt attempt = BeginCareerNonstructuralSave(original);
        await _presenter.ApplyCareerNuyenExpenseEditAsync(request, cancellationToken);
        return await CompleteExpenseCorrectionAsync(attempt, new WorkspaceNuyenExpenseEdit(
            request.ExpectedAvailableNuyen, request.ExpectedExpense, request.Amount,
            request.Reason, request.ExpenseDateLocal), "Nuyen expense saved.", cancellationToken);
    }

    public Task<CareerKarmaExpenseEditorState?> PrepareCareerKarmaExpenseEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCareerKarmaExpenseEditAsync(cancellationToken);

    public async Task<bool> ApplyCareerKarmaExpenseEditAsync(
        CareerKarmaExpenseEditRequest request,
        CancellationToken cancellationToken = default)
        => (await ApplyCareerKarmaExpenseWithFeedbackAsync(request, cancellationToken)).Recorded;

    internal async Task<CareerSaveFeedback> ApplyCareerKarmaExpenseWithFeedbackAsync(
        CareerKarmaExpenseEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        CharacterOverviewState original = State;
        string currentReasonNormalizationLanguage = DesktopLocalizationCatalog.NormalizeOrDefault(
            original.Preferences.Language);
        if (original.WorkspaceId != request.WorkspaceId
            || original.ContentRevision != request.ExpectedContentRevision
            || !string.Equals(
                request.ExpectedReasonNormalizationLanguage,
                currentReasonNormalizationLanguage,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "This runner changed while a Karma expense was open. Reopen it before saving.");
        }

        CareerNonstructuralSaveAttempt attempt = BeginCareerNonstructuralSave(original);
        await _presenter.ApplyCareerKarmaExpenseEditAsync(request, cancellationToken);
        return await CompleteExpenseCorrectionAsync(attempt, new WorkspaceKarmaExpenseEdit(
            request.ExpectedAvailableKarma, request.ExpectedExpense, request.Amount,
            request.Reason, request.ExpenseDateLocal, request.ExpectedReasonNormalizationLanguage),
            "Karma expense saved.", cancellationToken);
    }

    private async Task<CareerSaveFeedback> CompleteExpenseCorrectionAsync(
        CareerNonstructuralSaveAttempt attempt, WorkspaceWizardAction action,
        string notice, CancellationToken cancellationToken)
    {
        CharacterOverviewState original = attempt.Original;
        bool durable = false;
        if (IsCareerNonstructuralSuccessorCurrent(attempt) && original.WorkspaceId is { } id)
        {
            // Typed corrections checkpoint in Core. A clean revision alone could be a
            // different edit, and a missing or uncertain receipt cannot authorize Save.
            var wizard = _presenter as ICharacterOverviewWizardMutationPresenter;
            WorkspaceWizardResult? result = wizard?.LastWizardMutationResult;
            if (result is { Applied: true, Receipt: { } receipt, Error: null })
            {
                long revision = original.ContentRevision;
                Guid operation = WorkspaceWizardTransaction.OperationIdentity(id, revision, action);
                durable = original.DisplayOwnerContext is { IsValid: true } owner
                    && receipt.OwnerId == owner.Owner.NormalizedValue && receipt.OperationId == operation
                    && receipt.PreviousRevision == revision && receipt.CommittedRevision == revision + 1
                    && receipt.CommandDigest == WorkspaceWizardTransaction.RequestDigest(new(id, revision, operation, action))
                    && WorkspaceWizardTransaction.ValidLedger(id, revision + 1, [receipt])
                    && !State.IsDirty && State.SavedRevision == revision + 1;
            }
            // A legacy replacement leaves a dirty successor. The concrete
            // presenter clears the result on Legacy and retains its pre-dispatch
            // sentinel when the client has no wizard interface at all.
            else if (State.IsDirty && (wizard is null || wizard.WizardMutationDispatched
                && (result is null || _client is not IWorkspaceWizardMutationClient
                    && _presenter is CharacterOverviewPresenter
                    && result is { Outcome: WorkspaceWizardOutcome.Rejected, Receipt: null })))
            {
                durable = await SaveExactCareerNonstructuralSuccessorAsync(attempt, cancellationToken);
            }
        }

        NativeWorkspaceAuthoritySnapshot? authority = durable && IsCareerNonstructuralSuccessorCurrent(attempt)
            ? await TryRefreshWorkspaceAuthorityAsync(
                expectedWorkspaceId: original.WorkspaceId,
                expectedPayloadSha256: null,
                cancellationToken, expectedOwner: original.DisplayOwnerContext)
            : null;
        if (durable && (!AndroidE2EAuthority.Enabled || authority is not null && authority.Matches(State)))
            return await PublishCareerNonstructuralSaveAsync(attempt, notice);

        if (IsCareerNonstructuralSuccessorCurrent(attempt))
            await RefreshShellAfterCareerNonstructuralSaveAsync(original, cancellationToken);
        NotifyChanged();
        return default;
    }

    public Task<CareerCalendarEditorState?> PrepareCareerCalendarEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCareerCalendarEditAsync(cancellationToken);

    public async Task<bool> ApplyCareerCalendarAddAsync(
        CareerCalendarAddRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await ApplyCareerCalendarMutationAsync(
            request.WorkspaceId,
            request.ExpectedContentRevision,
            token => _presenter.ApplyCareerCalendarAddAsync(request, token),
            "Calendar week added.",
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> ApplyCareerCalendarEditAsync(
        CareerCalendarEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await ApplyCareerCalendarMutationAsync(
            request.WorkspaceId,
            request.ExpectedContentRevision,
            token => _presenter.ApplyCareerCalendarEditAsync(request, token),
            "Calendar week saved.",
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> ApplyCareerCalendarDeleteAsync(
        CareerCalendarDeleteRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await ApplyCareerCalendarMutationAsync(
            request.WorkspaceId,
            request.ExpectedContentRevision,
            token => _presenter.ApplyCareerCalendarDeleteAsync(request, token),
            "Calendar week deleted.",
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> ApplyCareerCalendarMutationAsync(
        CharacterWorkspaceId workspaceId,
        long expectedContentRevision,
        Func<CancellationToken, Task> apply,
        string successNotice,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apply);
        if (State.WorkspaceId != workspaceId
            || State.ContentRevision != expectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while the calendar was open. Reopen it before saving.");
        }

        await apply(cancellationToken).ConfigureAwait(false);
        bool exactMutationApplied = State.Error is null
            && State.WorkspaceId == workspaceId
            && expectedContentRevision < long.MaxValue
            && State.ContentRevision == expectedContentRevision + 1
            && (State.IsDirty || State.SavedRevision == State.ContentRevision);
        long appliedContentRevision = exactMutationApplied ? State.ContentRevision : 0;
        if (exactMutationApplied && State.IsDirty)
        {
            await _presenter.SaveAsync(cancellationToken).ConfigureAwait(false);
        }

        bool durableState = exactMutationApplied
            && State.Error is null
            && State.WorkspaceId == workspaceId
            && State.ContentRevision == appliedContentRevision
            && State.SavedRevision == appliedContentRevision
            && !State.IsDirty;
        NativeWorkspaceAuthoritySnapshot? authority = durableState
            ? await TryRefreshWorkspaceAuthorityAsync(
                expectedWorkspaceId: workspaceId,
                expectedPayloadSha256: null,
                cancellationToken).ConfigureAwait(false)
            : null;
        bool persisted = durableState
            && (!AndroidE2EAuthority.Enabled
                || authority is not null && authority.Matches(State));
        _notice = persisted ? successNotice : null;
        await SyncShellAsync(cancellationToken).ConfigureAwait(false);
        NotifyChanged();
        return persisted;
    }

    public Task<CareerActiveSkillAdvanceEditorState?> PrepareCareerActiveSkillAdvanceAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCareerActiveSkillAdvanceAsync(cancellationToken);

    public async Task<bool> ApplyCareerActiveSkillAdvanceAsync(
        CareerActiveSkillAdvanceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while active-skill advancement was open. Reopen it before saving.");
        }

        await _presenter.ApplyCareerActiveSkillAdvanceAsync(request, cancellationToken)
            .ConfigureAwait(false);
        bool exactMutationApplied = State.Error is null
            && State.WorkspaceId == request.WorkspaceId
            && request.ExpectedContentRevision < long.MaxValue
            && State.ContentRevision == request.ExpectedContentRevision + 1
            && (State.IsDirty || State.SavedRevision == State.ContentRevision);
        long appliedContentRevision = exactMutationApplied ? State.ContentRevision : 0;
        if (exactMutationApplied && State.IsDirty)
        {
            await _presenter.SaveAsync(cancellationToken).ConfigureAwait(false);
        }

        bool durableState = exactMutationApplied
            && State.Error is null
            && State.WorkspaceId == request.WorkspaceId
            && State.ContentRevision == appliedContentRevision
            && State.SavedRevision == appliedContentRevision
            && !State.IsDirty;
        NativeWorkspaceAuthoritySnapshot? authority = durableState
            ? await TryRefreshWorkspaceAuthorityAsync(
                expectedWorkspaceId: request.WorkspaceId,
                expectedPayloadSha256: null,
                cancellationToken).ConfigureAwait(false)
            : null;
        bool persisted = durableState
            && (!AndroidE2EAuthority.Enabled
                || authority is not null && authority.Matches(State));
        _notice = persisted ? "Active skill advanced and Karma expense saved." : null;
        await SyncShellAsync(cancellationToken).ConfigureAwait(false);
        NotifyChanged();
        return persisted;
    }

    public Task<CareerAttributeAdvanceEditorState?> PrepareCareerAttributeAdvanceAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCareerAttributeAdvanceAsync(cancellationToken);

    public Task<CareerKnowledgeSkillAdvanceEditorState?> PrepareCareerKnowledgeSkillAdvanceAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCareerKnowledgeSkillAdvanceAsync(cancellationToken);

    public Task<CareerSkillGroupAdvanceEditorState?> PrepareCareerSkillGroupAdvanceAsync(
        CancellationToken cancellationToken = default)
        => PrepareCurrentCareerSkillGroupsAsync(cancellationToken);

    public Task<CareerSkillSpecializationEditorState?> PrepareCareerSkillSpecializationAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCareerSkillSpecializationAsync(cancellationToken);

    /// <summary>
    /// Loads only governed run identities and Core quote bindings. Until both
    /// the Run Services catalog and the concrete Core workspace adapter are
    /// composed, the route remains visible but explicitly unavailable.
    /// </summary>
    public async Task<Sr5AfterRunSettlementEditorState> PrepareAfterRunSettlementAsync(
        CancellationToken cancellationToken = default)
    {
        Sr5CareerRunnerBinding before = new(
            State.Profile?.Created == true,
            State.Rules?.GameEdition,
            State.WorkspaceId,
            State.ContentRevision,
            State.SavedRevision,
            State.IsDirty,
            State.Error);
        Sr5AfterRunSettlementEntryGuard.Require(before);
        CharacterWorkspaceId workspaceId = before.WorkspaceId!.Value;

        ICharacterAfterRunSettlementService? service = _afterRunSettlementService;
        IAndroidAfterRunProposalCatalog? catalog = _afterRunProposalCatalog;
        if (service is null || catalog is null)
        {
            return Sr5AfterRunSettlementEditorState.Unavailable(
                workspaceId,
                before.ContentRevision,
                "The governed After Run proposal catalog and atomic workspace adapter are not composed in this build. No fallback mutation is available.");
        }

        Sr5AfterRunProposalCatalogResult projected = await ReadAfterRunCatalogAsync(
            () => catalog.Load(workspaceId),
            cancellationToken).ConfigureAwait(false);
        if (projected is null
            || !Enum.IsDefined(projected.Status)
            || projected.Entries is null
            || projected.Blockers is null
            || projected.OmittedProposalCount < 0
            || projected.OmittedProposalCount
                > Sr5AfterRunProposalCatalogContract.MaximumProposalCount
            || projected.Entries.Count
                > Sr5AfterRunProposalCatalogContract.MaximumProposalCount
            || projected.Blockers.Any(blocker =>
                string.IsNullOrWhiteSpace(blocker)
                || blocker.Length
                    > CharacterAfterRunSettlementRules.MaximumTextLength)
            || projected.Status == Sr5AfterRunCatalogStatus.Available
                && projected.Blockers.Count > 0)
        {
            return new Sr5AfterRunSettlementEditorState(
                workspaceId,
                before.ContentRevision,
                Sr5AfterRunCatalogStatus.Corrupt,
                [],
                0,
                ["The governed After Run proposal catalog returned an invalid projection."]);
        }
        if (projected.Status != Sr5AfterRunCatalogStatus.Available)
        {
            string blocker = projected.Blockers.FirstOrDefault()
                ?? "The governed After Run proposal catalog is unavailable.";
            return new Sr5AfterRunSettlementEditorState(
                workspaceId,
                before.ContentRevision,
                projected.Status,
                [],
                projected.OmittedProposalCount,
                [blocker]);
        }
        if (projected.Entries.Count == 0
            || projected.Entries.Any(entry =>
                entry is null
                || entry.Identity.ProposalId == Guid.Empty
                || entry.Identity.RunId == Guid.Empty
                || entry.Identity.CharacterId == Guid.Empty
                || entry.RewardContext is null
                || !entry.RewardContext.IsExact())
            || projected.Entries.Select(entry => entry.Identity).Distinct().Count()
                != projected.Entries.Count)
        {
            return new Sr5AfterRunSettlementEditorState(
                workspaceId,
                before.ContentRevision,
                Sr5AfterRunCatalogStatus.Corrupt,
                [],
                projected.OmittedProposalCount,
                ["The governed After Run catalog contains an invalid or duplicate typed proposal identity."]);
        }

        var candidates = new List<Sr5AfterRunSettlementCandidate>();
        int omitted = projected.OmittedProposalCount;
        foreach (Sr5AfterRunProposalCatalogEntry entry in projected.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CharacterAfterRunSettlementQuoteResult quoted = await ReadAfterRunCatalogAsync(
                () => service.Quote(new CharacterAfterRunSettlementQuoteRequest(
                    workspaceId,
                    entry.Identity)),
                cancellationToken).ConfigureAwait(false);
            if (quoted.Outcome != CharacterAfterRunSettlementServiceOutcome.Available
                || quoted.Binding is not { } binding
                || binding.WorkspaceId != workspaceId
                || binding.WorkspaceRevision != before.ContentRevision
                || binding.Identity != entry.Identity)
            {
                omitted = checked(omitted + 1);
                continue;
            }
            var candidate = new Sr5AfterRunSettlementCandidate(
                entry.RewardContext,
                binding);
            if (!candidate.IsExact(workspaceId, before.ContentRevision))
            {
                omitted = checked(omitted + 1);
                continue;
            }
            candidates.Add(candidate);
        }

        Sr5CareerRunnerBinding after = new(
            State.Profile?.Created == true,
            State.Rules?.GameEdition,
            State.WorkspaceId,
            State.ContentRevision,
            State.SavedRevision,
            State.IsDirty,
            State.Error);
        if (after != before)
        {
            throw new InvalidOperationException(
                "The saved runner changed while After Run proposals were being quoted.");
        }
        if (candidates.Count == 0)
        {
            return Sr5AfterRunSettlementEditorState.Unavailable(
                workspaceId,
                before.ContentRevision,
                "No exact unsettled completed-run proposal is available for this runner revision.") with
            {
                OmittedProposalCount = omitted
            };
        }
        var editor = new Sr5AfterRunSettlementEditorState(
            workspaceId,
            before.ContentRevision,
            Sr5AfterRunCatalogStatus.Available,
            candidates,
            omitted,
            []);
        if (!editor.IsExact())
        {
            throw new InvalidOperationException(
                "The After Run editor projection failed exact identity and digest validation.");
        }
        return editor;
    }

    private static async Task<T> ReadAfterRunCatalogAsync<T>(Func<T> read, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Task<T> pending = Task.Run(read, cancellationToken);
        try
        {
            // Catalog/quote reads are synchronous and may ignore cancellation once
            // started. Retire this appearance's wait so its hub gate can release;
            // the abandoned read has no continuation that can publish page state.
            T result = await pending.WaitAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // WaitAsync detaches on cancellation. Observe a later fault even when
            // the caller and page have already returned; do not capture either.
            _ = pending.ContinueWith(static failed => { _ = failed.Exception; },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            throw;
        }
    }

    public bool SupportsManualAfterRunProposalEntry
        => !_disposed && _afterRunProposalCatalog is ISr5AfterRunManualProposalAuthority;

    internal bool CanEnterManualAfterRunProposal(
        CharacterWorkspaceId workspaceId, long workspaceRevision)
    {
        // One immutable overview supplies every field; a mixed read must not
        // authorize a stale page against another runner or lifecycle state.
        CharacterOverviewState current = State;
        return SupportsManualAfterRunProposalEntry
            && !current.IsBusy
            && current.WorkspaceId == workspaceId
            && current.ContentRevision == workspaceRevision
            && Sr5AfterRunSettlementEntryGuard.TryValidate(new(
                current.Profile?.Created == true,
                current.Rules?.GameEdition,
                current.WorkspaceId,
                current.ContentRevision,
                current.SavedRevision,
                current.IsDirty,
                current.Error), out _);
    }

    /// <summary>
    /// Publishes one fully typed manual run result through the Android host
    /// authority. The authority independently re-reads and digest-binds the
    /// exact clean workspace before Core can see the proposal.
    /// </summary>
    public async Task<Sr5AfterRunManualProposalPublishResult>
        PublishManualAfterRunProposalAsync(
            Sr5AfterRunManualProposalSubmission submission,
            CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(submission);
        if (_afterRunProposalCatalog is not ISr5AfterRunManualProposalAuthority authority
            || !CanEnterManualAfterRunProposal(submission.WorkspaceId, submission.ExpectedWorkspaceRevision))
        {
            return Rejected();
        }
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        Sr5AfterRunManualProposalPublishResult result = await Task.Run(
            () => CanEnterManualAfterRunProposal(submission.WorkspaceId, submission.ExpectedWorkspaceRevision)
                ? authority.Publish(submission)
                : Rejected(),
            lifetime.Token).ConfigureAwait(false);
        if (!CanEnterManualAfterRunProposal(submission.WorkspaceId, submission.ExpectedWorkspaceRevision))
        {
            throw new InvalidOperationException(
                "The saved runner changed while the manual After Run proposal was being registered.");
        }
        return result;

        static Sr5AfterRunManualProposalPublishResult Rejected() => new(
            Published: false,
            Replayed: false,
            Proposal: null,
            "Manual After Run entry does not own the exact current clean saved SR5 Career runner revision.");
    }

    public Task<CharacterCareerSkillSpecializationQuote?> PrepareCareerSkillSpecializationQuoteAsync(
        CareerSkillSpecializationQuoteRequest request,
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCareerSkillSpecializationQuoteAsync(request, cancellationToken);

    public async Task<Sr5CareerSpecializationApplyObservation?> ApplyCareerSkillSpecializationAsync(
        CareerSkillSpecializationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision
            || State.SavedRevision != request.ExpectedContentRevision
            || State.IsDirty
            || !string.IsNullOrWhiteSpace(State.Error)
            || !CharacterCareerSkillSpecializationRules.IsCoherent(request.ExpectedQuote)
            || !request.ExpectedQuote.CanAdd
            || !string.Equals(request.ExpectedQuote.CharacterRevision, request.ExpectedCharacterRevision, StringComparison.Ordinal)
            || !string.Equals(request.ExpectedQuote.SourceRevision, request.ExpectedSourceRevision, StringComparison.Ordinal)
            || !string.Equals(request.ExpectedQuote.RuleDigest, request.ExpectedRuleDigest, StringComparison.Ordinal)
            || !string.Equals(request.ExpectedQuote.LogicalRevision, request.ExpectedLogicalRevision, StringComparison.Ordinal)
            || !CharacterCareerSkillSpecializationRules.TryPlanAdd(
                request.ExpectedQuote,
                request.ExpectedCharacterRevision,
                request.ExpectedSourceRevision,
                request.ExpectedRuleDigest,
                request.ExpectedLogicalRevision,
                request.Confirmed,
                request.SpecializationId,
                request.ExpenseId,
                request.ExpenseDateLocal,
                out CharacterCareerSkillSpecializationPlan plan))
        {
            throw new InvalidOperationException(
                "Core rejected the specialization identity, selection, confirmation, IDs, date, Karma, or four-revision CAS before mutation.");
        }

        await _presenter.ApplyCareerSkillSpecializationAsync(request, cancellationToken)
            .ConfigureAwait(false);
        bool exactMutationApplied = State.Error is null
            && State.WorkspaceId == request.WorkspaceId
            && request.ExpectedContentRevision < long.MaxValue
            && State.ContentRevision == request.ExpectedContentRevision + 1
            && State.IsDirty;
        long appliedRevision = exactMutationApplied ? State.ContentRevision : 0;
        if (exactMutationApplied)
        {
            await _presenter.SaveAsync(cancellationToken).ConfigureAwait(false);
        }

        bool durable = exactMutationApplied
            && State.Error is null
            && State.WorkspaceId == request.WorkspaceId
            && State.ContentRevision == appliedRevision
            && State.SavedRevision == appliedRevision
            && !State.IsDirty;
        NativeWorkspaceAuthoritySnapshot? authority = durable
            ? await TryRefreshWorkspaceAuthorityAsync(
                expectedWorkspaceId: request.WorkspaceId,
                expectedPayloadSha256: null,
                cancellationToken).ConfigureAwait(false)
            : null;
        if (!durable
            || AndroidE2EAuthority.Enabled && (authority is null || !authority.Matches(State)))
        {
            await SyncShellAsync(cancellationToken).ConfigureAwait(false);
            NotifyChanged();
            return null;
        }

        CareerSkillSpecializationEditorState? editor =
            await _presenter.PrepareCareerSkillSpecializationAsync(cancellationToken)
                .ConfigureAwait(false);
        CharacterCareerSkillSpecializationQuote? freshQuote = editor is null
            ? null
            : await _presenter.PrepareCareerSkillSpecializationQuoteAsync(
                new CareerSkillSpecializationQuoteRequest(
                    request.WorkspaceId,
                    appliedRevision,
                    request.ExpectedQuote.Identity,
                    request.ExpectedQuote.Selection),
                cancellationToken).ConfigureAwait(false);
        bool exactProjection = editor is not null
            && freshQuote is not null
            && editor.WorkspaceId == request.WorkspaceId
            && editor.ContentRevision == appliedRevision
            && freshQuote.Identity == request.ExpectedQuote.Identity
            && freshQuote.Selection == request.ExpectedQuote.Selection
            && freshQuote.ExistingSpecializationCount
                == request.ExpectedQuote.ExistingSpecializationCount + 1
            && freshQuote.AvailableKarma == plan.SavedCharacterKarma
            && freshQuote.TotalBaseRating == request.ExpectedQuote.TotalBaseRating
            && string.Equals(freshQuote.SourceRevision, request.ExpectedSourceRevision, StringComparison.Ordinal)
            && string.Equals(freshQuote.RuleDigest, request.ExpectedRuleDigest, StringComparison.Ordinal);
        _notice = exactProjection
            ? "Specialization and Karma expense saved; current-process typed projection verified."
            : null;
        await SyncShellAsync(cancellationToken).ConfigureAwait(false);
        NotifyChanged();
        return exactProjection
            ? new Sr5CareerSpecializationApplyObservation(editor!, freshQuote!, appliedRevision)
            : null;
    }

    /// <summary>
    /// Executes only the atomic Core service command. The Presentation
    /// skill-group request is deliberately not used as mutation authority
    /// because that compatibility path cannot return a persisted receipt.
    /// </summary>
    public Task<CharacterCareerSkillGroupAdvanceResult?> AdvanceCareerSkillGroupAsync(
        CharacterCareerSkillGroupAdvanceCommand command, CancellationToken cancellationToken = default)
        => AdvanceCurrentCareerSkillGroupAsync(command, cancellationToken);

    /// <summary>
    /// Executes only the atomic Core settlement service. Missing composition
    /// returns null; Android never substitutes manual Karma/Nuyen/reputation or
    /// generic XML writes for the combined governed transaction.
    /// </summary>
    public Task<CharacterAfterRunSettlementResult?> SettleAfterRunAsync(
        CharacterAfterRunSettlementCommand command, CancellationToken cancellationToken = default)
        => ExecuteAfterRunSettlementAsync(command, false, cancellationToken);

    public Task<CharacterAfterRunSettlementResult?> LookupAfterRunAsync(
        CharacterAfterRunSettlementCommand original, CancellationToken cancellationToken = default)
        => ExecuteAfterRunSettlementAsync(original, true, cancellationToken);

    private async Task<CharacterAfterRunSettlementResult?> ExecuteAfterRunSettlementAsync(
        CharacterAfterRunSettlementCommand command, bool lookupOnly, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        CharacterOverviewState original;
        long selectionGeneration;
        lock (_afterRunRewardSelectionGate)
        {
            original = State;
            ObserveAfterRunRewardWorkspaceLocked(original.WorkspaceId);
            selectionGeneration = _afterRunRewardSelectionGeneration;
        }

        void RequireOriginalSelection(bool requireOriginalRevision = false)
        {
            lock (_afterRunRewardSelectionGate)
            {
                CharacterOverviewState current = State;
                ObserveAfterRunRewardWorkspaceLocked(current.WorkspaceId);
                if (_disposed || _afterRunRewardSelectionGeneration != selectionGeneration
                    || current.WorkspaceId != original.WorkspaceId
                    || current.DisplayOwnerContext != original.DisplayOwnerContext
                    || current.Session.OwnerContext != original.Session.OwnerContext
                    || !IsNativePersistenceOwnerCurrent(original.DisplayOwnerContext)
                    || current.IsBusy || current.IsDirty
                    || !string.IsNullOrWhiteSpace(current.Error)
                    || (requireOriginalRevision && (current.ContentRevision != original.ContentRevision
                        || current.SavedRevision != original.SavedRevision)))
                {
                    throw new InvalidOperationException(
                        "The After Run runner selection changed. Keep the Applying checkpoint for explicit recovery.");
                }
            }
        }

        // A later clean save may observe the original receipt only. Even an
        // idempotent Settle call must never be dispatched from changed state.
        if (!CharacterAfterRunSettlementServiceIntegrity.TryComputeCommandDigest(
                command,
                out string commandDigest)
            || original.WorkspaceId != command.WorkspaceId
            || original.IsBusy
            || original.IsDirty
            || !string.IsNullOrWhiteSpace(original.Error)
            || original.SavedRevision != original.ContentRevision
            || (lookupOnly
                ? original.ContentRevision < command.ExpectedWorkspaceRevision
                : original.ContentRevision != command.ExpectedWorkspaceRevision))
        {
            throw new InvalidOperationException(
                "The atomic After Run command does not own this exact clean saved runner revision.");
        }

        ICharacterAfterRunSettlementService? service = _afterRunSettlementService;
        if (service is null || lookupOnly && service is not ICharacterAfterRunSettlementRecoveryService)
        {
            return null;
        }

        // Transfer publication and new settlement dispatch share admission.
        // Original receipt inspection remains available while a transfer waits.
        if (!lookupOnly) await _workspaceActivationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        CharacterAfterRunSettlementResult result;
        try
        {
            result = await Task.Run(
            () =>
            {
                if (!lookupOnly && ReadAfterRunConditionTransferBlocker(
                        original.DisplayOwnerContext, command.WorkspaceId) is { } blocker)
                    throw new Sr5AfterRunMutationBlockedException(blocker);
                RequireOriginalSelection(requireOriginalRevision: true);
                return lookupOnly ? ((ICharacterAfterRunSettlementRecoveryService)service).Lookup(command) : service.Settle(command);
            },
            cancellationToken).ConfigureAwait(false);
        }
        finally { if (!lookupOnly) _workspaceActivationGate.Release(); }
        if (!string.Equals(
                result.ContractName,
                CharacterAfterRunSettlementServiceSchemas.ResultV1,
                StringComparison.Ordinal)
            || result.WorkspaceId != command.WorkspaceId
            || result.ExpectedWorkspaceRevision != command.ExpectedWorkspaceRevision
            || result.Identity != command.Identity
            || result.TransactionId != command.TransactionId
            || !string.Equals(result.CommandDigest, commandDigest, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Core returned an After Run result for another command or runner.");
        }

        RequireOriginalSelection(requireOriginalRevision: true);
        await _workspaceActivationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Selection or edits may have changed while Core or another activation
            // held us up. Recheck the captured clean revision before any reload.
            // After our own reload, the clean Core successor is allowed instead.
            RequireOriginalSelection(requireOriginalRevision: true);
            if (result.CurrentWorkspaceRevision > 0
                && result.CurrentWorkspaceRevision != State.ContentRevision)
            {
                await RefreshAfterRunSavedWorkspaceAsync(
                    original.DisplayOwnerContext, command.WorkspaceId, cancellationToken)
                    .ConfigureAwait(false);
                RequireOriginalSelection();
            }
            bool applied = result.Outcome is CharacterAfterRunSettlementServiceOutcome.Applied
                or CharacterAfterRunSettlementServiceOutcome.Replayed;
            if (applied)
            {
                if (State.WorkspaceId != command.WorkspaceId
                    || State.ContentRevision != result.CurrentWorkspaceRevision
                    || State.SavedRevision != result.CurrentWorkspaceRevision
                    || State.IsDirty
                    || !string.IsNullOrWhiteSpace(State.Error))
                {
                    throw new InvalidOperationException(
                        "The atomic After Run receipt was returned without the exact clean saved runner revision.");
                }
            }

            RequireOriginalSelection();
            await SyncShellAsync(cancellationToken).ConfigureAwait(false);
            RequireOriginalSelection();
            if (applied)
                _notice = "After Run Heat, reputation and contacts settled; exact Core receipt saved.";
            NotifyChanged();
            return result;
        }
        finally { _workspaceActivationGate.Release(); }
    }

    public async Task<bool> ApplyCareerKnowledgeSkillAdvanceAsync(
        CareerKnowledgeSkillAdvanceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Knowledge/Language advancement was open. Reopen it before saving.");
        }
        if (!CharacterCareerKnowledgeSkillAdvanceRules.IsCoherent(request.ExpectedSkill)
            || !request.ExpectedSkill.CanAdvance
            || !string.Equals(request.ExpectedSkill.CharacterRevision, request.ExpectedCharacterRevision, StringComparison.Ordinal)
            || !string.Equals(request.ExpectedSkill.LogicalRevision, request.ExpectedLogicalRevision, StringComparison.Ordinal)
            || !string.Equals(request.ExpectedSkill.SourceRevision, request.ExpectedSourceRevision, StringComparison.Ordinal)
            || !string.Equals(request.ExpectedSkill.RuleDigest, request.ExpectedRuleDigest, StringComparison.Ordinal)
            || !CharacterCareerKnowledgeSkillAdvanceRules.TryPlanAdvance(
                request.ExpectedSkill,
                request.ExpectedCharacterRevision,
                request.ExpectedLogicalRevision,
                request.ExpectedSourceRevision,
                request.ExpectedRuleDigest,
                request.Confirmed,
                request.ExpenseId,
                request.ExpenseDateLocal,
                out CharacterCareerKnowledgeSkillAdvancePlan expectedPlan))
        {
            throw new InvalidOperationException(
                "Core rejected the Knowledge/Language identity, native-language gate, Karma budget, confirmation, expense, or reviewed CAS revisions before mutation.");
        }

        CharacterCareerKnowledgeSkillAdvanceReceipt? preparedReceipt =
            await _presenter.ApplyCareerKnowledgeSkillAdvanceAsync(request, cancellationToken)
                .ConfigureAwait(false);
        bool exactReceipt = preparedReceipt is not null
            && CharacterCareerKnowledgeSkillAdvanceRules.TryCreateReceipt(
                request.ExpenseId,
                request.ExpectedSkill,
                expectedPlan,
                preparedReceipt.SkillKarmaAfter,
                preparedReceipt.CharacterKarmaAfter,
                expenseExistsExactlyOnce: true,
                out CharacterCareerKnowledgeSkillAdvanceReceipt expectedReceipt)
            && preparedReceipt == expectedReceipt;
        bool exactMutationApplied = exactReceipt
            && State.Error is null
            && State.WorkspaceId == request.WorkspaceId
            && request.ExpectedContentRevision < long.MaxValue
            && State.ContentRevision == request.ExpectedContentRevision + 1
            && State.IsDirty;
        long appliedContentRevision = exactMutationApplied ? State.ContentRevision : 0;
        if (exactMutationApplied)
        {
            await _presenter.SaveAsync(cancellationToken).ConfigureAwait(false);
        }

        bool durableState = exactMutationApplied
            && State.Error is null
            && State.WorkspaceId == request.WorkspaceId
            && State.ContentRevision == appliedContentRevision
            && State.SavedRevision == appliedContentRevision
            && !State.IsDirty;
        NativeWorkspaceAuthoritySnapshot? authority = durableState
            ? await TryRefreshWorkspaceAuthorityAsync(
                expectedWorkspaceId: request.WorkspaceId,
                expectedPayloadSha256: null,
                cancellationToken).ConfigureAwait(false)
            : null;
        bool persisted = durableState
            && (!AndroidE2EAuthority.Enabled
                || authority is not null && authority.Matches(State));
        _notice = persisted
            ? "Knowledge/Language skill advanced and exact Karma expense receipt saved."
            : null;
        await SyncShellAsync(cancellationToken).ConfigureAwait(false);
        NotifyChanged();
        return persisted;
    }

    public async Task<bool> ApplyCareerAttributeAdvanceAsync(
        CareerAttributeAdvanceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        CharacterOverviewState original = State;
        if (original.WorkspaceId != request.WorkspaceId
            || original.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while attribute advancement was open. Reopen it before saving.");
        }
        if (!CharacterCareerAttributeAdvanceRules.IsCoherent(request.ExpectedAttribute)
            || !request.ExpectedAttribute.CanAdvance
            || !string.Equals(
                request.ExpectedAttribute.LogicalRevision,
                request.ExpectedLogicalRevision,
                StringComparison.Ordinal)
            || !string.Equals(
                request.ExpectedAttribute.SourceRevision,
                request.ExpectedSourceRevision,
                StringComparison.Ordinal)
            || !string.Equals(
                request.ExpectedAttribute.RuleDigest,
                request.ExpectedRuleDigest,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Core rejected the attribute identity, legality, Karma budget, confirmation, expense, or reviewed revisions before mutation.");
        }
        if (!CharacterCareerAttributeAdvanceRules.TryPlanAdvance(
                request.ExpectedAttribute,
                request.ExpectedLogicalRevision,
                request.ExpectedSourceRevision,
                request.ExpectedRuleDigest,
                request.Confirmed,
                request.ExpenseId,
                request.ExpenseDateLocal,
                out CharacterCareerAttributeAdvancePlan expectedPlan))
        {
            throw new InvalidOperationException(
                "Core rejected the attribute identity, legality, Karma budget, confirmation, expense, or reviewed revisions before mutation.");
        }

        CareerNonstructuralSaveAttempt attempt = BeginCareerNonstructuralSave(original);
        CharacterCareerAttributeAdvanceReceipt? preparedReceipt =
            await _presenter.ApplyCareerAttributeAdvanceAsync(request, cancellationToken)
                .ConfigureAwait(false);
        bool exactReceipt = preparedReceipt is not null
            && CharacterCareerAttributeAdvanceRules.TryCreateReceipt(
                request.ExpenseId,
                request.ExpectedAttribute,
                expectedPlan,
                preparedReceipt.AttributeKarmaAfter,
                preparedReceipt.CharacterKarmaAfter,
                preparedReceipt.BurnedEdgePointsAfter,
                expenseExistsExactlyOnce: true,
                out CharacterCareerAttributeAdvanceReceipt expectedReceipt)
            && preparedReceipt == expectedReceipt;
        bool exactMutationApplied = exactReceipt
            && IsCareerNonstructuralSuccessorCurrent(attempt)
            && (State.IsDirty || State.SavedRevision == State.ContentRevision);
        bool durableState = exactMutationApplied
            && await SaveExactCareerNonstructuralSuccessorAsync(attempt, cancellationToken).ConfigureAwait(false);
        NativeWorkspaceAuthoritySnapshot? authority = durableState && IsCareerNonstructuralSuccessorCurrent(attempt)
            ? await TryRefreshWorkspaceAuthorityAsync(
                expectedWorkspaceId: request.WorkspaceId,
                expectedPayloadSha256: null,
                cancellationToken, expectedOwner: attempt.Original.DisplayOwnerContext).ConfigureAwait(false)
            : null;
        bool persisted = durableState
            && (!AndroidE2EAuthority.Enabled
                || authority is not null && authority.Matches(State));
        if (persisted)
        {
            await PublishCareerNonstructuralSaveAsync(attempt,
                "Attribute advanced and exact Karma expense receipt saved.").ConfigureAwait(false);
        }
        else
        {
            await RefreshShellAfterCareerNonstructuralSaveAsync(attempt.Original, cancellationToken).ConfigureAwait(false);
            NotifyChanged();
        }
        return persisted;
    }

    internal bool IsCareerQualityOwnerCurrent(OwnerContextStamp? expectedOwner, CharacterWorkspaceId workspaceId)
    {
        // Same synchronous owner/session admission as the journal boundary.
        // Dispose immediately: no UI lease crosses an await or Core's own lease.
        if (!TryAcquireDamageJournalOwner(expectedOwner, workspaceId, out var lease)) return false;
        using (lease) return true;
    }

    internal bool IsCareerNavigationOwnerCurrent(OwnerContextStamp? expectedOwner)
        => State.DisplayOwnerContext == expectedOwner
           && State.Session.OwnerContext == expectedOwner
           && IsNativePersistenceOwnerCurrent(expectedOwner);

    private CareerQualityInteractionPresenter? QualityPresenterForOwner(OwnerContextStamp? expectedOwner)
        => expectedOwner is { IsValid: true } owner && State.WorkspaceId is { } workspaceId
            && IsCareerQualityOwnerCurrent(owner, workspaceId)
            && _careerQualityWorkspace is IOwnerBoundCareerQualityAtomicWorkspace bound
                ? new CareerQualityInteractionPresenter(bound.ForOwner(owner)) : null;

    public async Task<CareerQualityEditorState?> PrepareCareerQualityAsync(
        CancellationToken cancellationToken = default, OwnerContextStamp? expectedOwner = null)
    {
        var quality = QualityPresenterForOwner(expectedOwner);
        if (quality is null || State.WorkspaceId is not { } workspaceId) return null;
        var editor = await quality.ProjectAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        return IsCareerQualityOwnerCurrent(expectedOwner, workspaceId) ? editor : null;
    }

    internal async Task<CareerQualityAuthoritySnapshot?> ReadCareerQualityRecoverySnapshotAsync(
        CancellationToken cancellationToken, OwnerContextStamp? expectedOwner)
    {
        if (expectedOwner is not { IsValid: true } owner || State.WorkspaceId is not { } workspaceId
            || !IsCareerQualityOwnerCurrent(owner, workspaceId)
            || _careerQualityWorkspace is not IOwnerBoundCareerQualityAtomicWorkspace bound) return null;
        var snapshot = await bound.ForOwner(owner).ReadAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        return IsCareerQualityOwnerCurrent(owner, workspaceId) ? snapshot : null;
    }

    internal async Task<CharacterCareerQualityCommitResult?> RecoverCareerQualityReceiptAsync(
        CharacterCareerQualityPlan plan, CancellationToken cancellationToken, OwnerContextStamp? expectedOwner)
    {
        if (expectedOwner is not { IsValid: true } owner || State.WorkspaceId is not { } workspaceId
            || workspaceId.Value != plan.WorkspaceId || !IsCareerQualityOwnerCurrent(owner, workspaceId)
            || _careerQualityWorkspace is not IOwnerBoundCareerQualityAtomicWorkspace bound) return null;
        var recovered = await bound.ForOwner(owner).RecoverReceiptAsync(plan, cancellationToken).ConfigureAwait(false);
        return IsCareerQualityOwnerCurrent(owner, workspaceId) ? recovered : null;
    }

    public async Task<CareerQualityReview> ReviewCareerQualityAsync(
        CareerQualityDraft draft,
        CancellationToken cancellationToken = default, OwnerContextStamp? expectedOwner = null)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var quality = QualityPresenterForOwner(expectedOwner);
        if (quality is null
            || State.WorkspaceId != draft.WorkspaceId
            || State.ContentRevision != draft.ExpectedWorkspaceRevision
            || State.SavedRevision != draft.ExpectedSavedRevision
            || State.IsDirty
            || !string.IsNullOrWhiteSpace(State.Error))
        {
            throw new InvalidOperationException(
                "Exact atomic SR5 quality authority is unavailable or the runner revision changed.");
        }
        return await quality.ReviewAsync(draft, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<CareerQualityConfirmation> ConfirmCareerQualityAsync(
        CareerQualityReview review,
        Guid transactionId,
        DateTime expenseDateLocal,
        CancellationToken cancellationToken = default, OwnerContextStamp? expectedOwner = null)
    {
        ArgumentNullException.ThrowIfNull(review);
        CareerQualityDraft draft = review.Draft;
        var quality = QualityPresenterForOwner(expectedOwner);
        if (quality is null
            || expectedOwner is not { } owner
            || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh
            || State.WorkspaceId != draft.WorkspaceId
            || State.ContentRevision != draft.ExpectedWorkspaceRevision
            || State.SavedRevision != draft.ExpectedSavedRevision
            || State.IsDirty
            || !string.IsNullOrWhiteSpace(State.Error))
        {
            throw new InvalidOperationException(
                "The atomic quality transaction no longer owns this clean saved revision.");
        }

        CareerQualityConfirmation confirmation = await quality.ConfirmAsync(
                review,
                confirmed: true,
                transactionId,
                expenseDateLocal,
                cancellationToken)
            .ConfigureAwait(false);
        await refresh.LoadAsync(owner, draft.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);
        bool exact = IsCareerQualityOwnerCurrent(owner, draft.WorkspaceId) && State.Error is null
            && State.WorkspaceId == draft.WorkspaceId
            && State.ContentRevision == confirmation.PersistedState.WorkspaceRevision
            && State.SavedRevision == confirmation.PersistedState.SavedRevision
            && !State.IsDirty;
        _notice = exact ? "Quality transaction and exact receipt saved atomically." : null;
        await SyncShellAsync(cancellationToken).ConfigureAwait(false);
        NotifyChanged();
        return exact
            ? confirmation
            : throw new InvalidOperationException(
                "The atomically persisted quality receipt did not reopen as the exact saved runner revision.");
    }

    public async Task<CareerQualityCorrectionConfirmation> CorrectCareerQualityAsync(
        CareerQualityCorrectionRequest request,
        CancellationToken cancellationToken = default, OwnerContextStamp? expectedOwner = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        var quality = QualityPresenterForOwner(expectedOwner);
        if (quality is null
            || expectedOwner is not { } owner
            || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh
            || State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedWorkspaceRevision
            || State.SavedRevision != request.ExpectedSavedRevision
            || State.IsDirty
            || !string.IsNullOrWhiteSpace(State.Error))
        {
            throw new InvalidOperationException(
                "The atomic quality correction no longer owns this clean saved receipt revision.");
        }

        CareerQualityCorrectionConfirmation confirmation =
            await quality.CorrectAsync(request, cancellationToken)
                .ConfigureAwait(false);
        await refresh.LoadAsync(owner, request.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);
        bool exact = IsCareerQualityOwnerCurrent(owner, request.WorkspaceId) && State.Error is null
            && State.WorkspaceId == request.WorkspaceId
            && State.ContentRevision == confirmation.PersistedState.WorkspaceRevision
            && State.SavedRevision == confirmation.PersistedState.SavedRevision
            && !State.IsDirty;
        _notice = exact ? "Quality transaction corrected atomically." : null;
        await SyncShellAsync(cancellationToken).ConfigureAwait(false);
        NotifyChanged();
        return exact
            ? confirmation
            : throw new InvalidOperationException(
                "The atomically corrected quality transaction did not reopen as the exact saved revision.");
    }

    public Task<SustainedObjectsEditorState?> PrepareSustainedObjectsEditAsync(
        CancellationToken cancellationToken = default)
        => _presenter.PrepareSustainedObjectsEditAsync(cancellationToken);

    public async Task ApplySustainedObjectEditAsync(
        SustainedObjectEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while sustained effects were open. Reopen them before saving.");
        }

        await _presenter.ApplySustainedObjectEditAsync(request, cancellationToken);
        if (State.Error is null)
        {
            await _presenter.SaveAsync(cancellationToken);
        }
        _notice = State.Error is null
            ? request.Action == CharacterSustainedObjectAction.Delete
                ? "Sustained effect removed."
                : "Sustained effect saved."
            : null;
        await SyncShellAsync(cancellationToken);
        NotifyChanged();
    }

    public async Task ApplyPsycheActiveEditAsync(
        PsycheActiveEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Psyche state was open. Reopen sustained effects before saving.");
        }

        await _presenter.ApplyPsycheActiveEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Psyche state saved.", cancellationToken);
    }

    public async Task ApplyGearLocationAddAsync(
        GearLocationAddRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Add Gear Location was open. Reopen it before saving.");
        }

        await _presenter.ApplyGearLocationAddAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Gear location added.", cancellationToken);
    }

    public async Task ApplyWeaponLocationAddAsync(
        WeaponLocationAddRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Add Weapon Location was open. Reopen it before saving.");
        }

        await _presenter.ApplyWeaponLocationAddAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Weapon location added.", cancellationToken);
    }

    public async Task ApplyVehicleLocationAddAsync(
        VehicleLocationAddRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Add Vehicle Location was open. Reopen it before saving.");
        }

        await _presenter.ApplyVehicleLocationAddAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Vehicle location added.", cancellationToken);
    }

    public async Task ApplyVehicleHomeNodeEditAsync(
        VehicleHomeNodeEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Vehicle Home Node was open. Reopen it before saving.");
        }

        await _presenter.ApplyVehicleHomeNodeEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Vehicle Home Node saved.", cancellationToken);
    }

    public async Task ApplyArmorHomeNodeEditAsync(
        ArmorHomeNodeEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Armor Home Node was open. Reopen it before saving.");
        }

        await _presenter.ApplyArmorHomeNodeEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Armor Home Node saved.", cancellationToken);
    }

    public async Task ApplyWeaponHomeNodeEditAsync(
        WeaponHomeNodeEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Weapon Home Node was open. Reopen it before saving.");
        }

        await _presenter.ApplyWeaponHomeNodeEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Weapon Home Node saved.", cancellationToken);
    }

    public async Task ApplyWeaponActiveCommlinkEditAsync(
        WeaponActiveCommlinkEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Weapon Active Commlink was open. Reopen it before saving.");
        }

        await _presenter.ApplyWeaponActiveCommlinkEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Weapon Active Commlink saved.", cancellationToken);
    }

    public async Task ApplyArmorActiveCommlinkEditAsync(
        ArmorActiveCommlinkEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Armor Active Commlink was open. Reopen it before saving.");
        }

        await _presenter.ApplyArmorActiveCommlinkEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Armor Active Commlink saved.", cancellationToken);
    }

    public async Task ApplyGearActiveCommlinkEditAsync(
        GearActiveCommlinkEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Gear Active Commlink was open. Reopen it before saving.");
        }

        await _presenter.ApplyGearActiveCommlinkEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Gear Active Commlink saved.", cancellationToken);
    }

    public async Task ApplyCyberwareActiveCommlinkEditAsync(
        CyberwareActiveCommlinkEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Cyberware Active Commlink was open. Reopen it before saving.");
        }

        await _presenter.ApplyCyberwareActiveCommlinkEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Cyberware Active Commlink saved.", cancellationToken);
    }

    public async Task ApplyVehicleActiveCommlinkEditAsync(
        VehicleActiveCommlinkEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Vehicle Active Commlink was open. Reopen it before saving.");
        }

        await _presenter.ApplyVehicleActiveCommlinkEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Vehicle Active Commlink saved.", cancellationToken);
    }

    public async Task ApplyPrototypeTranshumanEditAsync(
        PrototypeTranshumanEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Prototype Transhuman was open. Reopen it before saving.");
        }

        await _presenter.ApplyPrototypeTranshumanEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Prototype Transhuman state saved.", cancellationToken);
    }

    public async Task ApplyArmorDamageAdjustmentAsync(
        ArmorDamageAdjustmentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Armor Condition was open. Reopen it before adjusting damage.");
        }

        await _presenter.ApplyArmorDamageAdjustmentAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Armor condition saved.", cancellationToken);
    }

    public async Task ApplyArmorEquipmentEditAsync(
        ArmorEquipmentEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Armor Equipment was open. Reopen it before saving.");
        }

        await _presenter.ApplyArmorEquipmentEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Armor equipment saved.", cancellationToken);
    }

    public async Task ApplyWeaponAccessoryIncludedEditAsync(
        WeaponAccessoryIncludedEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Included in Weapon was open. Reopen it before saving.");
        }

        await _presenter.ApplyWeaponAccessoryIncludedEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Included-in-weapon state saved.", cancellationToken);
    }

    public async Task ApplyCritterPowerCountEditAsync(
        CritterPowerCountEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Critter Power Count was open. Reopen it before saving.");
        }

        await _presenter.ApplyCritterPowerCountEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Critter Power count state saved.", cancellationToken);
    }

    public async Task ApplySpiritFetteredEditAsync(
        SpiritFetteredEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!await TryApplyBoundSpiritFetteredEditAsync(CaptureSpiritFetteredEditorBinding(),
            request, () => true, cancellationToken))
            throw new InvalidOperationException(PhoneStrings.Get("SpiritFetteredUnverified",
                "The save result could not be verified. Reopen the original runner and check its Fettered/Pet state before trying again."));
    }

    public async Task ApplySpiritNameChoiceEditAsync(
        SpiritNameChoiceEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Spirit/Sprite Metatype was open. Reopen it before saving.");
        }

        await _presenter.ApplySpiritNameChoiceEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Spirit/Sprite metatype saved.", cancellationToken);
    }

    public async Task ApplyGearQuantityEditAsync(
        GearQuantityEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Gear Quantity was open. Reopen it before saving.");
        }

        await _presenter.ApplyGearQuantityEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Gear quantity saved.", cancellationToken);
    }

    public async Task ApplyLifestyleIncrementEditAsync(
        LifestyleIncrementEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Lifestyle intervals were open. Reopen them before saving.");
        }

        await _presenter.ApplyLifestyleIncrementEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Lifestyle intervals saved.", cancellationToken);
    }

    public async Task ApplyQualityLevelEditAsync(
        QualityLevelEditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Quality Level was open. Reopen it before saving.");
        }

        await _presenter.ApplyQualityLevelEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Quality level saved.", cancellationToken);
    }

    public Task<CyberwareCommerceEditorState?> PrepareCyberwareCommerceEditAsync(
        Guid cyberwareId,
        CancellationToken cancellationToken = default)
        => _presenter.PrepareCyberwareCommerceEditAsync(cyberwareId, cancellationToken);

    public async Task ApplyCyberwareCommerceEditAsync(
        CyberwareCommerceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Cyberware Commerce was open. Reopen it before saving.");
        }

        await _presenter.ApplyCyberwareCommerceEditAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Cyberware commerce saved.", cancellationToken);
    }

    public async Task ApplyLocationRenameAsync(
        LocationRenameRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.WorkspaceId != request.WorkspaceId
            || State.ContentRevision != request.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "This runner changed while Rename Location was open. Reopen it before saving.");
        }

        await _presenter.ApplyLocationRenameAsync(request, cancellationToken);
        await SaveAndRefreshAfterEditAsync("Location renamed.", cancellationToken);
    }

    public async Task ExecuteDialogActionAsync(string actionId, CancellationToken cancellationToken = default)
    {
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        Api36ProofStatePublisher.TraceCreationDialogStage(actionId, "activation-queued");
#endif
        using var creationStage = NativeCreationStageTiming.Begin(
            actionId == CreateCharacterActionId, NativeCreationStage.ActivationQueued);
        try
        {
            await WithWorkspaceActivationGateAsync(
                () => ExecuteDialogActionCoreAsync(actionId, cancellationToken, creationStage),
                cancellationToken);
        }
        catch
        {
            creationStage?.Mark(NativeCreationStage.CoordinatorFailed);
            throw;
        }
    }

    private async Task ExecuteDialogActionCoreAsync(string actionId, CancellationToken cancellationToken, NativeCreationStageTiming? creationStage)
    {
        if (State.ActiveDialog?.Id == "dialog.new_character" && actionId == "start_from_origin") return;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        Api36ProofStatePublisher.TraceCreationDialogStage(actionId, "activation-admitted");
#endif
        creationStage?.Mark(NativeCreationStage.ActivationAdmitted);
        CharacterWorkspaceId? workspaceBeforeAction = State.WorkspaceId;
        NativeCreationBootstrapTiming? bootstrapTiming = string.Equals(
            actionId,
            CreateCharacterActionId,
            StringComparison.Ordinal)
                ? new NativeCreationBootstrapTiming()
                : null;
        EventHandler? bootstrapObserver = bootstrapTiming is null
            ? null
            : (_, _) =>
            {
                NativeCreationBootstrapObservation observation = bootstrapTiming.Observe(State);
                if (observation == NativeCreationBootstrapObservation.LoadStarted)
                    creationStage?.Mark(NativeCreationStage.BootstrapLoadObserved);
                else if (observation == NativeCreationBootstrapObservation.WorkspaceStatePublished)
                    creationStage?.Mark(NativeCreationStage.WorkspacePublishedObserved);
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                // Partial observations are diagnostics, never the completed bootstrap marker.
                if (observation == NativeCreationBootstrapObservation.LoadStarted)
                    Api36ProofStatePublisher.TraceCreationDialogStage(actionId, "bootstrap-load-start-observed");
                else if (observation == NativeCreationBootstrapObservation.WorkspaceStatePublished)
                    Api36ProofStatePublisher.TraceCreationDialogStage(actionId, "bootstrap-workspace-published-observed");
#endif
            };
        if (bootstrapObserver is not null)
        {
            _presenter.StateChanged += bootstrapObserver;
        }

        long contentRevision = State.ContentRevision;
        WorkspaceSurfaceActionDefinition? activeSectionAction = Surface.WorkspaceActions.FirstOrDefault(action =>
            action.Kind == WorkspaceSurfaceActionKind.Section
            && (string.Equals(action.Id, State.ActiveActionId, StringComparison.Ordinal)
                || string.Equals(action.TargetId, State.ActiveSectionId, StringComparison.Ordinal)));
        try
        {
            await PrepareOutputRequestAsync(() => _presenter.ExecuteDialogActionAsync(actionId, cancellationToken), cancellationToken);
        }
        finally
        {
            if (bootstrapObserver is not null)
            {
                _presenter.StateChanged -= bootstrapObserver;
            }
        }

        long presenterCompletedTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        creationStage?.Mark(NativeCreationStage.PresenterReturned);
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        Api36ProofStatePublisher.TraceCreationDialogStage(actionId, "presenter-returned");
#endif
        if (activeSectionAction is not null
            && State.ActiveDialog is null
            && State.ContentRevision > contentRevision)
        {
            await _presenter.ExecuteWorkspaceActionAsync(activeSectionAction, cancellationToken);
        }
        long activeSectionCompletedTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        NativeCreationBootstrapTimingSnapshot? bootstrapSnapshot = bootstrapTiming?.Snapshot();
        bool reusePresenterShellSync = CanReusePresenterShellSync(
            actionId,
            workspaceBeforeAction,
            State,
            bootstrapSnapshot);
        await ExecutePostDialogShellSyncAsync(
            reusePresenterShellSync,
            SyncShellAsync,
            RefreshShellAfterPresenterSyncAsync,
            cancellationToken);
        long androidShellCompletedTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        creationStage?.Mark(NativeCreationStage.ShellReturned);
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        Api36ProofStatePublisher.TraceCreationDialogStage(actionId, "shell-complete");
#endif
        await ProcessPendingOutputsAsync(cancellationToken);
        long pendingOutputsCompletedTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        creationStage?.Mark(NativeCreationStage.OutputsReturned);
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        Api36ProofStatePublisher.TraceCreationDialogStage(actionId, "outputs-complete");
#endif
        if (bootstrapSnapshot is not null && AndroidE2EAuthority.Enabled)
        {
            TraceCreationBootstrapTiming(
                bootstrapSnapshot,
                presenterCompletedTimestamp,
                activeSectionCompletedTimestamp,
                androidShellCompletedTimestamp,
                pendingOutputsCompletedTimestamp,
                reusePresenterShellSync,
                State);
        }
    }

    internal static bool CanReusePresenterShellSync(
        string actionId,
        CharacterWorkspaceId? workspaceBeforeAction,
        CharacterOverviewState stateAfterAction,
        NativeCreationBootstrapTimingSnapshot? timing)
        => string.Equals(actionId, CreateCharacterActionId, StringComparison.Ordinal)
           && timing is
           {
               LoadStartObserved: true,
               WorkspaceStatePublished: true,
               PublishedWorkspaceId: { } publishedWorkspaceId
           }
           && stateAfterAction is
           {
               IsBusy: false,
               Error: null,
               ActiveDialog: null,
               WorkspaceId: { } workspaceAfterAction,
               Profile.Created: false
           }
           && !string.Equals(
               workspaceBeforeAction?.Value,
               workspaceAfterAction.Value,
               StringComparison.Ordinal)
           && string.Equals(
               publishedWorkspaceId,
               workspaceAfterAction.Value,
               StringComparison.Ordinal);

    internal static Task ExecutePostDialogShellSyncAsync(
        bool reusePresenterShellSync,
        Func<CancellationToken, Task> fullShellSync,
        Func<CancellationToken, Task> retainedAndroidRefresh,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fullShellSync);
        ArgumentNullException.ThrowIfNull(retainedAndroidRefresh);
        return reusePresenterShellSync
            ? retainedAndroidRefresh(cancellationToken)
            : fullShellSync(cancellationToken);
    }

    public Task CloseDialogAsync(CancellationToken cancellationToken = default)
        => _presenter.CloseDialogAsync(cancellationToken);

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        if (_client is IOwnerBoundWorkspaceMutationClient)
        {
            await SaveToolbarRunnerAsync(cancellationToken);
            return;
        }
        CharacterOverviewState original = State;
        var display = BeginSyncDisplay(original, PhoneStrings.Get("SavingRunnerSync", "Saving runner…"));
        _durableSaveNotice = null;
        try
        {
            WorkspaceSaveReceipt? receipt = null;
            Chummer.Desktop.Runtime.DesktopWorkspaceRoamingResult? syncResult = null;
            if (_client is IOwnerBoundWorkspaceMutationClient)
            {
                if (original.DisplayOwnerContext is not { } owner || original.WorkspaceId is not { } workspaceId
                    || _presenter is not IOwnerBoundWorkspacePersistencePresenter bound)
                    throw new InvalidOperationException("Original-account Save is unavailable. Reopen the runner.");
                using var observation = _continuationRoaming?.ObserveSave(owner, workspaceId,
                    original.ContentRevision, () => IsSyncDisplayCurrent(display));
                display.ProgressIdentity = observation;
                CommandResult<WorkspaceSaveReceipt> saved = await bound.SaveAsync(owner, workspaceId,
                    original.ContentRevision, cancellationToken);
                // Freeze this invocation before optional follow-up reads. A runtime
                // timeout may leave roaming finishing in the background.
                observation?.Dispose();
                syncResult = observation?.Result;
                if (!saved.Success || saved.Value is null || saved.Value.Id != workspaceId
                    || !IsNativePersistenceViewCurrent(original, saved.Value.ContentRevision)) return;
                receipt = saved.Value;
                await RefreshLifeModuleDashboardAfterSaveAsync(original, receipt, cancellationToken);
            }
            else await _presenter.SaveAsync(cancellationToken);
            if (State.Error is null)
            {
                using var postCommitBudget = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try
                {
                    _ = await TryRefreshWorkspaceAuthorityAsync(
                        expectedWorkspaceId: original.WorkspaceId,
                        expectedPayloadSha256: null,
                        receipt is not null ? postCommitBudget.Token : cancellationToken,
                        expectedOwner: original.DisplayOwnerContext);
                }
                catch (Exception error) when (receipt is not null && error is not OutOfMemoryException)
                {
                    // Preserve the exact joined save result; observation is not a second save.
                }
            }
            bool durableSaveVerified = IsSyncDisplayCurrent(display)
                                       && IsNativePersistenceViewCurrent(original, receipt?.ContentRevision ?? State.ContentRevision)
                                       && State.Error is null
                                       && State.ContentRevision > 0
                                       && State.ContentRevision == State.SavedRevision;
            if (durableSaveVerified && State.WorkspaceId is { } verifiedWorkspaceId)
            {
                _durableSaveNotice = new NativeDurableSaveNotice(
                    verifiedWorkspaceId,
                    receipt?.SavedRevision ?? State.SavedRevision) { OriginalOwner = original.DisplayOwnerContext };
                display.SavedRevision = receipt?.SavedRevision ?? State.SavedRevision;
                SetSyncDisplayNotice(display, SaveSyncMessage(original.DisplayOwnerContext, syncResult));
            }
        }
        finally
        {
            FinishSyncDisplay(display);
            NotifyChanged();
        }
    }

    private bool IsNativePersistenceOwnerCurrent(OwnerContextStamp? originalOwner)
    {
        if (_client is not IOwnerBoundWorkspaceMutationClient bound) return originalOwner is null;
        try { return originalOwner is { IsValid: true } owner && bound.CaptureOwnerContext() == owner; }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        { return false; }
    }

    private bool IsNativePersistenceViewCurrent(CharacterOverviewState original, long revision)
        => State.WorkspaceId == original.WorkspaceId && State.ContentRevision == revision
           && State.DisplayOwnerContext == original.DisplayOwnerContext
           && IsNativePersistenceOwnerCurrent(original.DisplayOwnerContext);

    internal const string CharacterJsonPhoneRoundTripGuidance =
        "To reopen JSON on this phone, it must contain the native character payload and the whole file must be no larger than 8 MiB. For native characters, Download original file is the native XML export option for a phone round trip; XML must also fit 8 MiB. Projection-only JSON cannot be opened as a character.";

    public async Task DownloadOriginalCharacterAsync(CancellationToken cancellationToken = default)
    {
        // Download retains the stored format. A projection stays JSON; it is
        // never converted or advertised as a native character.
        await PrepareOutputRequestAsync(() => _presenter.ExecuteCommandAsync("save_character_as", cancellationToken), cancellationToken);
        await ProcessPendingOutputsAsync(cancellationToken);
    }

    public async Task ExportAsync(CancellationToken cancellationToken = default)
    {
        await PrepareOutputRequestAsync(() => _presenter.ExportAsync(cancellationToken), cancellationToken);
        await ProcessPendingOutputsAsync(cancellationToken);
    }

    public async Task PrintAsync(CancellationToken cancellationToken = default)
    {
        await PrepareOutputRequestAsync(() => _presenter.PrintAsync(cancellationToken), cancellationToken);
        await ProcessPendingOutputsAsync(cancellationToken);
    }

    public async Task BeginAccountLinkAsync(CancellationToken cancellationToken = default)
    {
        if (_account.Snapshot.IsLoading)
        {
            _notice = AccountRecoveryPendingNotice;
            NotifyChanged();
            return;
        }

        await _account.BeginLinkAsync(cancellationToken);
    }

    public AndroidAccountUnlinkRequest? CaptureAccountUnlinkRequest()
        => _account.CaptureUnlinkRequest();

    public async Task UnlinkAccountAsync(CancellationToken cancellationToken = default)
    {
        // Capture before the scheduler queue as well as before the service gate.
        AndroidAccountLinkSnapshot original = _account.Snapshot;
        if (CaptureAccountUnlinkRequest() is { } request)
            await UnlinkAccountAsync(request, cancellationToken);
        else
        {
            // Legacy implementations without an authority still bind the queued
            // call to the original view; null never authorizes a changed account.
            await AccountStartupWorkScheduler.RunAsync(ct =>
                ReferenceEquals(_account.Snapshot, original)
                    ? _account.UnlinkAsync(ct) : Task.CompletedTask, cancellationToken);
            RefreshAfterAccountUnlink();
        }
    }

    public async Task<bool> UnlinkAccountAsync(AndroidAccountUnlinkRequest request,
        CancellationToken cancellationToken = default)
    {
        bool current = false;
        await AccountStartupWorkScheduler.RunAsync(async ct =>
            current = await _account.UnlinkAsync(request, ct), cancellationToken);
        RefreshAfterAccountUnlink();
        return current;
    }

    private void RefreshAfterAccountUnlink()
    {
        if (_account.Snapshot.Status == AndroidAccountLinkStatus.Unlinked)
        {
            _onlineCharacters = [];
            _groups = [];
            _chronicles = [];
        }
        NotifyChanged();
    }

    public Task OpenAccountAsync(CancellationToken cancellationToken = default)
        => _account.OpenAccountAsync(cancellationToken);

    public Task OpenAccountDeletionInfoAsync()
        => _system.OpenUriAsync(ChummerWebRoutes.Resolve(ChummerWebRoutes.AccountDeletion));

    public NativeAccountErasureRequest CaptureAccountErasureRequest()
    {
        CharacterOverviewState original = State;
        OwnerContextStamp? owner = original.DisplayOwnerContext;
        if (owner is null && original.WorkspaceId is null && _client is IOwnerBoundShellStateClient bound)
            owner = bound.CaptureOwnerContext();
        return new(this, owner, _account.Snapshot, original.OpenWorkspaces.ToArray(), _groups.ToArray());
    }

    public Task<NativeAccountErasureResult> EraseAccountAsync(
        bool removeLocalRunners,
        CancellationToken cancellationToken = default)
        => EraseAccountAsync(CaptureAccountErasureRequest(), removeLocalRunners, cancellationToken);

    public bool IsAccountErasureResultCurrent(NativeAccountErasureResult result)
        => result.PostAccount is { Status: AndroidAccountLinkStatus.Unlinked } postAccount
           && ReferenceEquals(_account.Snapshot, postAccount)
           && IsNativePersistenceOwnerCurrent(result.OriginalOwner);

    public Task<NativeAccountErasureResult> EraseAccountAsync(NativeAccountErasureRequest request,
        bool removeLocalRunners, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.TryClaim(this))
            throw new InvalidOperationException("This deletion confirmation was already used. Open deletion again.");
        return WithWorkspaceActivationGateAsync(
            () => EraseAccountCoreAsync(request, removeLocalRunners, cancellationToken),
            cancellationToken);
    }

    private async Task<NativeAccountErasureResult> EraseAccountCoreAsync(
        NativeAccountErasureRequest request,
        bool removeLocalRunners,
        CancellationToken cancellationToken)
    {
        bool IsOriginalAccountCurrent() => ReferenceEquals(request.OriginalAccount, _account.Snapshot)
            && request.OriginalAccount.IsLinked && IsNativePersistenceOwnerCurrent(request.OriginalOwner);
        if (!IsOriginalAccountCurrent())
            throw new InvalidOperationException("The account changed. Open deletion again before confirming.");
        OpenWorkspaceState[] openWorkspaces = request.Workspaces;
        AndroidLinkedGroup[] linkedGroups = request.Groups;
        bool localCoverageComplete = false;
        (CharacterWorkspaceId Id, long Revision)[] cleanupTargets = [];
        if (removeLocalRunners && request.OriginalOwner is { } original && _client is IOwnerBoundWorkspacePersistenceClient roster)
        {
            try
            {
                var inventory = await roster.InspectLocalWorkspacesAsync(original, cancellationToken);
                if (inventory.Success && inventory.Value is { } localRunners)
                {
                    localCoverageComplete = true;
                    cleanupTargets = localRunners.Select(item => (item.Id,
                        openWorkspaces.FirstOrDefault(opened => opened.Id == item.Id)?.ContentRevision
                            ?? item.ContentRevision)).ToArray();
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch { /* Unknown local coverage cannot become a complete-cleanup claim. */ }
        }
        AndroidAccountErasureReceipt receipt = await _account.EraseAccountAsync(
            AndroidAccountErasureConfirmation.RequiredPhrase,
            IsOriginalAccountCurrent,
            cancellationToken);
        if (!receipt.Erased)
            throw new InvalidDataException("Chummer did not confirm account deletion.");

        // Independently current Android and Core sessions need not be the same
        // account. The actual grant-authenticated subject, not a display label
        // or the erasure journal's server-HMAC, must match the original owner.
        bool localOwnerMatched = request.OriginalOwner is { IsValid: true } originalOwner
            && originalOwner.Owner != OwnerScope.LocalSingleUser
            && !string.IsNullOrWhiteSpace(receipt.LocalWorkspaceOwnerKey)
            && string.Equals(originalOwner.Owner.Value, receipt.LocalWorkspaceOwnerKey, StringComparison.Ordinal);

        AndroidAccountLinkSnapshot postAccount = _account.Snapshot;
        bool CanContinue() => postAccount.Status == AndroidAccountLinkStatus.Unlinked
            && ReferenceEquals(postAccount, _account.Snapshot)
            && IsNativePersistenceOwnerCurrent(request.OriginalOwner);
        // Once the online commit exists, caller cancellation must not discard
        // its receipt or replay erasure. Follow-up has its own bounded lifetime.
        using var postCommitBudget = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        bool localRunnersRemoved = removeLocalRunners && localCoverageComplete && localOwnerMatched;
        if (removeLocalRunners && localOwnerMatched)
        {
            foreach ((CharacterWorkspaceId id, long revision) in cleanupTargets)
            {
                try
                {
                    if (!CanContinue() || request.OriginalOwner is not { } owner
                        || _presenter is not IOwnerBoundWorkspaceCleanupPresenter bound)
                    {
                        localRunnersRemoved = false;
                        break;
                    }
                    WorkspaceStoredDeletionResult deleted = await bound.DeleteStoredWorkspaceAsync(
                        owner, id, revision, confirmed: true, postCommitBudget.Token);
                    bool deletedExactly = deleted.Deletion.Success && deleted.Deletion.Value?.Id == id
                        && deleted.Deletion.Value.ContentRevision == revision;
                    if (deletedExactly) localRunnersRemoved &= await CompactDeletedBeforeRunGearAsync(owner, id);
                    localRunnersRemoved &= deleted.Deletion.Success && deleted.Deletion.Value?.Id == id
                        && deleted.Deletion.Value.ContentRevision == revision && deleted.LocalProjectionRetired;
                }
                catch
                {
                    localRunnersRemoved = false;
                }
            }

            // An online round trip can outlive a local create/import. The
            // original open-tab snapshot is not evidence that no runners
            // remain after cleanup. Never retarget this read to a new owner.
            if (localRunnersRemoved)
            {
                try
                {
                    if (CanContinue() && request.OriginalOwner is { } cleanupOwner
                        && _client is IOwnerBoundWorkspacePersistenceClient cleanupRoster)
                    {
                        var remaining = await cleanupRoster.InspectLocalWorkspacesAsync(cleanupOwner, postCommitBudget.Token);
                        localRunnersRemoved = remaining.Success && remaining.Value is { Count: 0 } && CanContinue();
                    }
                    else localRunnersRemoved = false;
                }
                catch { localRunnersRemoved = false; }
            }

            if (CanContinue())
            {
                ClearPlayPreferences(openWorkspaces, linkedGroups);
                try
                {
                    localRunnersRemoved &= request.OriginalOwner is { } recoveryOwner
                        && _presenter is IOwnerBoundWorkspaceCleanupPresenter cleanup
                        && cleanup.RetireOwnerRecovery(recoveryOwner);
                }
                catch { localRunnersRemoved = false; }
            }
            else localRunnersRemoved = false;
        }

        if (CanContinue())
        {
            try
            {
                Preferences.Default.Remove(SelectedGroupPreferenceKey);
                _onlineCharacters = [];
                _groups = [];
                _chronicles = [];
                _play = NativePlaySnapshot.Empty;
                _notice = !removeLocalRunners ? "Account deletion completed. Local runners were kept."
                    : localRunnersRemoved ? "Account deletion completed."
                    : "Account deletion completed. Some runners could not be removed from this device.";
                await SyncShellAsync(postCommitBudget.Token);
                NotifyChanged();
            }
            catch { /* The completed online receipt must remain available. */ }
        }
        return new NativeAccountErasureResult(receipt, localRunnersRemoved, removeLocalRunners)
        { OriginalOwner = request.OriginalOwner, PostAccount = postAccount };
    }

    public Task<AndroidUpdateCheckResult> CheckForUpdatesAsync()
        => _system.CheckForUpdatesAsync();

    public Task ShareTextAsync(string text)
        => _system.ShareTextAsync(text);

    public Task RefreshLinkedDataAsync(CancellationToken cancellationToken = default)
        => RefreshLinkedDataWithBudgetAsync(TimeSpan.FromSeconds(30), cancellationToken);

    public void SelectGroup(AndroidLinkedGroup? group)
    {
        string? previousGroupId = SelectedGroup?.GroupId;
        if (group is null)
        {
            Preferences.Default.Remove(SelectedGroupPreferenceKey);
        }
        else
        {
            Preferences.Default.Set(SelectedGroupPreferenceKey, group.GroupId);
        }

        if (!string.Equals(previousGroupId, group?.GroupId, StringComparison.Ordinal))
        {
            _chronicles = [];
        }

        RestorePlayState();
        NotifyChanged();
    }

    public async Task<AndroidLinkedGroup> CreateGroupAsync(
        string name,
        string visibility,
        CancellationToken cancellationToken = default)
    {
        AndroidLinkedGroup group = await _account.CreateGroupAsync(name.Trim(), visibility, cancellationToken);
        await RefreshLinkedDataAsync(cancellationToken);
        SelectGroup(_groups.FirstOrDefault(item => string.Equals(item.GroupId, group.GroupId, StringComparison.Ordinal)) ?? group);
        _notice = $"Created {group.Name}.";
        return group;
    }

    public async Task<AndroidLinkedGroup> UpdateGroupAsync(
        AndroidLinkedGroup group,
        string name,
        string visibility,
        CancellationToken cancellationToken = default)
    {
        AndroidLinkedGroup updated = await _account.UpdateGroupAsync(
            group.GroupId,
            name.Trim(),
            visibility,
            cancellationToken);
        await RefreshLinkedDataAsync(cancellationToken);
        SelectGroup(_groups.FirstOrDefault(item => string.Equals(item.GroupId, updated.GroupId, StringComparison.Ordinal)) ?? updated);
        _notice = $"Updated {updated.Name}.";
        return updated;
    }

    public Task<Uri> CreateGroupInviteAsync(AndroidLinkedGroup group, CancellationToken cancellationToken = default)
        => _account.CreateGroupInviteAsync(group.GroupId, cancellationToken);

    public async Task RefreshChroniclesAsync(
        AndroidLinkedGroup group,
        CancellationToken cancellationToken = default)
    {
        _chronicles = await _account.ListChroniclesAsync(group.GroupId, cancellationToken);
        NotifyChanged();
    }

    public async Task<AndroidChronicleProject> CreateChronicleAsync(
        AndroidLinkedGroup group,
        AndroidChronicleDraft draft,
        CancellationToken cancellationToken = default)
    {
        AndroidChronicleProject project = await _account.CreateChronicleAsync(group.GroupId, draft, cancellationToken);
        await RefreshChroniclesAsync(group, cancellationToken);
        _notice = $"Created {project.Title}.";
        return project;
    }

    public async Task<AndroidChronicleProject> ReviseChronicleAsync(
        AndroidLinkedGroup group,
        AndroidChronicleProject project,
        AndroidChronicleDraft draft,
        CancellationToken cancellationToken = default)
    {
        AndroidChronicleProject revised = await _account.ReviseChronicleAsync(
            group.GroupId,
            project.ChronicleProjectId,
            draft,
            cancellationToken);
        await RefreshChroniclesAsync(group, cancellationToken);
        _notice = $"Updated {revised.Title}.";
        return revised;
    }

    public async Task<AndroidChronicleProject> AdvanceChronicleAsync(
        AndroidLinkedGroup group,
        AndroidChronicleProject project,
        string action,
        string? externalProjectRef = null,
        string? artifactUrl = null,
        string? artifactSha256 = null,
        string? exportFormat = null,
        CancellationToken cancellationToken = default)
    {
        AndroidChronicleProject updated = await _account.AdvanceChronicleAsync(
            group.GroupId,
            project.ChronicleProjectId,
            action,
            externalProjectRef,
            artifactUrl,
            artifactSha256,
            exportFormat,
            cancellationToken);
        await RefreshChroniclesAsync(group, cancellationToken);
        _notice = $"{updated.Title}: {HumanizeId(updated.Status)}.";
        return updated;
    }

    public async Task SaveChroniclePacketAsync(
        AndroidLinkedGroup group,
        AndroidChronicleProject project,
        CancellationToken cancellationToken = default)
    {
        AndroidChroniclePacket packet = await _account.DownloadChroniclePacketAsync(
            group.GroupId,
            project.ChronicleProjectId,
            cancellationToken);
        await SaveBase64Async(packet.FileName, packet.MediaType, packet.ContentBase64, cancellationToken);
    }

    public async Task SaveChronicleHandoffAsync(
        AndroidLinkedGroup group,
        AndroidChronicleProject project,
        CancellationToken cancellationToken = default)
    {
        AndroidChroniclePacket handoff = await _account.DownloadChronicleHandoffAsync(
            group.GroupId,
            project.ChronicleProjectId,
            cancellationToken);
        await SaveBase64Async(handoff.FileName, handoff.MediaType, handoff.ContentBase64, cancellationToken);
    }

    public NativePlaySnapshot RollDice(int pool)
    {
        pool = Math.Clamp(pool, 1, 100);
        int[] dice = Enumerable.Range(0, pool)
            .Select(static _ => RandomNumberGenerator.GetInt32(1, 7))
            .OrderByDescending(static value => value)
            .ToArray();
        int hits = dice.Count(static value => value >= 5);
        int ones = dice.Count(static value => value == 1);
        _play = _play with
        {
            LastPool = pool,
            LastRoll = dice,
            Hits = hits,
            Glitch = ones >= (pool + 1) / 2
        };
        SavePlayState();
        NotifyChanged();
        return _play;
    }

    public void SetDamage(int physical, int stun)
    {
        _play = _play with
        {
            PhysicalDamage = Math.Clamp(physical, 0, 18),
            StunDamage = Math.Clamp(stun, 0, 18)
        };
        SavePlayState();
        NotifyChanged();
    }

    public void SetPlayNotes(string? notes)
    {
        _play = _play with { Notes = (notes ?? string.Empty).Trim().Length <= 4000
            ? (notes ?? string.Empty).Trim()
            : (notes ?? string.Empty).Trim()[..4000] };
        SavePlayState();
        NotifyChanged();
    }

    public static string HumanizeId(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return "Action";
        }

        string value = id.Replace("tab-", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace('_', ' ')
            .Replace('-', ' ')
            .Trim();
        value = string.Concat(value.Select(static (character, index) =>
            index > 0 && char.IsUpper(character)
                ? $" {character}"
                : character.ToString()));
        return System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(value);
    }

    private async Task<NativeWorkspaceAuthoritySnapshot?> TryRefreshWorkspaceAuthorityAsync(
        CharacterWorkspaceId? expectedWorkspaceId,
        string? expectedPayloadSha256,
        CancellationToken cancellationToken,
        bool allowReadOnlyProductCapture = false,
        OwnerContextStamp? expectedOwner = null)
    {
        if (!allowReadOnlyProductCapture
            && !AndroidE2EAuthority.Enabled
            && expectedPayloadSha256 is null)
        {
            ClearWorkspaceAuthority();
            return null;
        }
        if (expectedWorkspaceId is not { } workspaceId)
        {
            ClearWorkspaceAuthority();
            return null;
        }

        long authorityEpoch;
        long optInGeneration = AndroidE2EAuthority.Generation;
        lock (_workspaceAuthoritySync)
        {
            if (_disposed)
            {
                _workspaceAuthority = null;
                _workspaceAuthorityOptInGeneration = 0;
                return null;
            }
            authorityEpoch = _workspaceAuthorityEpoch;
        }

        try
        {
            using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                _lifetime.Token);
            WorkspaceOperationExecution<NativeWorkspaceAuthoritySnapshot> execution =
                await _workspaceOperationCoordinator.RunCurrentAsync(
                    workspaceId,
                    async token =>
                    {
                        NativeWorkspaceAuthoritySnapshot candidate =
                            await ReadWorkspaceAuthorityAsync(workspaceId, token, expectedOwner);
                        if (expectedPayloadSha256 is not null)
                        {
                            RequirePayloadDigest(candidate, expectedPayloadSha256);
                        }
                        return candidate;
                    },
                    linked.Token);
            if (!execution.CanPublish
                || !execution.HasValue
                || execution.Value is not { } authority)
            {
                ClearWorkspaceAuthority();
                return null;
            }

            // Do not acquire the owner's lock while holding the native publication lock.
            if (expectedOwner is { } retained
                && (_client is not IOwnerBoundWorkspaceMutationClient bound
                    || bound.CaptureOwnerContext() != retained))
            {
                ClearWorkspaceAuthority();
                return null;
            }
            lock (_workspaceAuthoritySync)
            {
                if (_disposed
                    || authorityEpoch != _workspaceAuthorityEpoch
                    || expectedOwner is { } owner && State.DisplayOwnerContext != owner
                    || !authority.Matches(State))
                {
                    _workspaceAuthority = null;
                    _workspaceAuthorityOptInGeneration = 0;
                    return null;
                }
                if (AndroidE2EAuthority.Enabled
                    && optInGeneration == AndroidE2EAuthority.Generation)
                {
                    _workspaceAuthority = authority;
                    _workspaceAuthorityOptInGeneration = optInGeneration;
                }
                else
                {
                    _workspaceAuthority = null;
                    _workspaceAuthorityOptInGeneration = 0;
                }
            }
            if (AndroidE2EAuthority.Enabled
                && optInGeneration == AndroidE2EAuthority.Generation)
            {
                NotifyChanged();
            }
            return authority;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            ClearWorkspaceAuthority();
            return null;
        }
    }

    private void InvalidateWorkspaceObservation()
    {
        lock (_workspaceAuthoritySync)
        {
            unchecked
            {
                _workspaceAuthorityEpoch++;
            }
            _workspaceAuthority = null;
            _workspaceAuthorityOptInGeneration = 0;
        }
    }

    private void ClearWorkspaceAuthority()
    {
        lock (_workspaceAuthoritySync)
        {
            _workspaceAuthority = null;
            _workspaceAuthorityOptInGeneration = 0;
        }
    }

    private async Task<NativeWorkspaceAuthoritySnapshot> ReadWorkspaceAuthorityAsync(
        CharacterWorkspaceId workspaceId,
        CancellationToken cancellationToken,
        OwnerContextStamp? expectedOwner = null)
    {
        if (expectedOwner is not null && _client is not IOwnerBoundWorkspaceMutationClient)
            throw new InvalidOperationException("Owner-bound Android proof capture is unavailable.");
        WorkspaceDocumentSnapshot first = RequireWorkspaceSnapshot(
            await ReadAsync(),
            workspaceId);
        WorkspaceDocumentSnapshot verified = RequireWorkspaceSnapshot(
            await ReadAsync(),
            workspaceId);
        if (!AuthoritySnapshotsMatch(first, verified))
        {
            throw new InvalidOperationException(
                $"Dossier '{workspaceId.Value}' changed while Android was capturing its authority proof.");
        }
        return new NativeWorkspaceAuthoritySnapshot(
            workspaceId.Value,
            verified.ContentRevision,
            verified.SavedRevision,
            Sha256Hex(verified.Document.Content),
            ComputeDocumentAuthoritySha256(verified.Document));

        Task<CommandResult<WorkspaceDocumentSnapshot>> ReadAsync()
            => expectedOwner is { } owner
                ? ((IOwnerBoundWorkspaceMutationClient)_client).GetWorkspaceAsync(owner, workspaceId, cancellationToken)
                : _client.GetWorkspaceAsync(workspaceId, cancellationToken);
    }

    private static WorkspaceDocumentSnapshot RequireWorkspaceSnapshot(
        CommandResult<WorkspaceDocumentSnapshot> result,
        CharacterWorkspaceId expectedWorkspaceId)
    {
        WorkspaceDocumentSnapshot snapshot = result.Success && result.Value is not null
            ? result.Value
            : throw new InvalidOperationException(
                result.Error ?? $"Dossier '{expectedWorkspaceId.Value}' could not be read for Android authority proof.");
        if (!string.Equals(snapshot.Id.Value, expectedWorkspaceId.Value, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Android authority read returned '{snapshot.Id.Value}' while '{expectedWorkspaceId.Value}' was requested.");
        }

        return snapshot;
    }

    private static bool AuthoritySnapshotsMatch(
        WorkspaceDocumentSnapshot first,
        WorkspaceDocumentSnapshot verified)
        => string.Equals(first.Id.Value, verified.Id.Value, StringComparison.Ordinal)
           && first.LastUpdatedUtc == verified.LastUpdatedUtc
           && first.ContentRevision == verified.ContentRevision
           && first.SavedRevision == verified.SavedRevision
           && first.Document.Format == verified.Document.Format
           && string.Equals(first.Document.RulesetId, verified.Document.RulesetId, StringComparison.Ordinal)
           && first.Document.SchemaVersion == verified.Document.SchemaVersion
           && string.Equals(first.Document.PayloadKind, verified.Document.PayloadKind, StringComparison.Ordinal)
           && string.Equals(first.Document.Content, verified.Document.Content, StringComparison.Ordinal)
           && string.Equals(
               first.Document.AuxiliaryStateDigest,
               verified.Document.AuxiliaryStateDigest,
               StringComparison.Ordinal);

    internal static string ComputeDocumentAuthoritySha256(WorkspaceDocument document)
    {
        using IncrementalHash digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendAuthorityField(digest, "schema", WorkspaceAuthorityDigestSchema);
        AppendAuthorityField(
            digest,
            "format",
            ((int)document.Format).ToString(System.Globalization.CultureInfo.InvariantCulture));
        AppendAuthorityField(digest, "rulesetId", document.RulesetId);
        AppendAuthorityField(
            digest,
            "schemaVersion",
            document.SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
        AppendAuthorityField(digest, "payloadKind", document.PayloadKind);
        AppendAuthorityField(digest, "content", document.Content);
        AppendAuthorityField(digest, "auxiliaryStateDigest", document.AuxiliaryStateDigest);
        return Convert.ToHexString(digest.GetHashAndReset()).ToLowerInvariant();
    }

    private static void AppendAuthorityField(
        IncrementalHash digest,
        string tag,
        string? value)
    {
        byte[] tagBytes = StrictUtf8.GetBytes(tag);
        byte[]? valueBytes = value is null ? null : StrictUtf8.GetBytes(value);
        try
        {
            Span<byte> length = stackalloc byte[sizeof(long)];
            BinaryPrimitives.WriteInt64BigEndian(length, tagBytes.LongLength);
            digest.AppendData(length);
            digest.AppendData(tagBytes);
            Span<byte> nullMarker = stackalloc byte[1];
            nullMarker[0] = value is null ? (byte)0 : (byte)1;
            digest.AppendData(nullMarker);
            if (valueBytes is not null)
            {
                BinaryPrimitives.WriteInt64BigEndian(length, valueBytes.LongLength);
                digest.AppendData(length);
                digest.AppendData(valueBytes);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(tagBytes);
            if (valueBytes is not null)
            {
                CryptographicOperations.ZeroMemory(valueBytes);
            }
        }
    }

    private static string Sha256Hex(byte[] bytes)
        => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static string Sha256Hex(string value)
    {
        byte[] bytes = StrictUtf8.GetBytes(value);
        try
        {
            return Sha256Hex(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static void RequirePayloadDigest(
        NativeWorkspaceAuthoritySnapshot authority,
        string expectedPayloadSha256)
    {
        byte[] actual = Convert.FromHexString(authority.PayloadSha256);
        byte[] expected = Convert.FromHexString(expectedPayloadSha256);
        try
        {
            if (!CryptographicOperations.FixedTimeEquals(actual, expected))
            {
                throw new InvalidOperationException(
                    $"Dossier '{authority.WorkspaceId}' did not activate the exact selected character text.");
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(actual);
            CryptographicOperations.ZeroMemory(expected);
        }
    }

    private Task SyncShellAsync(CancellationToken cancellationToken)
        => FinalizeShellAsync(syncPresenterContext: true, cancellationToken);

    private Task RefreshShellAfterPresenterSyncAsync(CancellationToken cancellationToken)
        => FinalizeShellAsync(syncPresenterContext: false, cancellationToken);

    private Task RefreshShellAfterCareerNonstructuralSaveAsync(
        CharacterOverviewState original,
        CancellationToken cancellationToken)
        => FinalizeShellAsync(syncPresenterContext: true, cancellationToken,
            careerNonstructuralOrigin: original);

    private bool CanReuseCareerNonstructuralShell(
        CharacterOverviewState original,
        CharacterOverviewState saved)
    {
        // Career economy edits, attribute advancement and verified damage
        // checkpoints use this path after their operation-specific save/read
        // has completed. Presentation's owner-bound feedback publishes the
        // saved roster; do not fetch the entire roster/inbound sync again.
        // Missing or changed context keeps the ordinary full refresh.
        ShellState shell = _shellPresenter.State;
        if (_disposed || original.Profile?.Created != true || saved.Profile?.Created != true
            || saved.IsBusy || saved.Error is not null || saved.ConflictState is not null
            || saved.IsDirty || original.ContentRevision <= 0
            || original.ContentRevision == long.MaxValue
            || saved.ContentRevision != original.ContentRevision + 1
            || saved.SavedRevision != saved.ContentRevision
            || original.WorkspaceId is not { } workspace
            || original.Session.ActiveWorkspaceId != workspace
            || saved.WorkspaceId != workspace || saved.Session.ActiveWorkspaceId != workspace
            || original.DisplayOwnerContext is not { IsValid: true } owner
            || original.Session.OwnerContext != owner
            || saved.DisplayOwnerContext != owner || saved.Session.OwnerContext != owner
            || !IsNativePersistenceOwnerCurrent(owner)
            || shell.OwnerContext != owner || shell.ActiveWorkspaceId != workspace
            || shell.IsBusy || shell.Error is not null
            || shell.Commands.Count == 0 || shell.NavigationTabs.Count == 0
            || shell.WorkflowDefinitions is not { Count: > 0 }
            || shell.WorkflowSurfaces is not { Count: > 0 }
            || saved.ActiveWorkspace is not { } active
            || !string.Equals(active.RulesetId, original.ActiveWorkspace?.RulesetId, StringComparison.Ordinal)
            // Older sessions can omit the roster ruleset. The exact owner-bound
            // overview still carries the Core-read edition; require that same
            // SR5 edition before/after, and reject any conflicting roster value.
            || RulesetDefaults.NormalizeOptional(saved.Rules?.GameEdition) is not RulesetDefaults.Sr5
            || RulesetDefaults.NormalizeOptional(original.Rules?.GameEdition) is not RulesetDefaults.Sr5
            || RulesetDefaults.NormalizeOptional(active.RulesetId) is { } rosterRuleset
                && rosterRuleset != RulesetDefaults.Sr5
            || !string.Equals(RulesetDefaults.Sr5, shell.ActiveRulesetId, StringComparison.Ordinal)
            || !saved.OpenWorkspaces.SequenceEqual(saved.Session.OpenWorkspaces))
            return false;

        return shell.OpenWorkspaces.SequenceEqual(saved.OpenWorkspaces
            .Select(workspace => new ShellWorkspaceState(
                workspace.Id, workspace.Name, workspace.Alias, workspace.LastOpenedUtc,
                workspace.RulesetId, workspace.HasSavedWorkspace))
            .OrderByDescending(workspace => workspace.LastOpenedUtc));
    }

    private async Task FinalizeShellAsync(
        bool syncPresenterContext,
        CancellationToken cancellationToken,
        CharacterOverviewState? expectedState = null,
        CharacterOverviewState? careerNonstructuralOrigin = null)
    {
        CharacterOverviewState requested = expectedState ?? State;
        await _shellSyncGate.WaitAsync(cancellationToken);
        try
        {
            if (!ReferenceEquals(State, requested)) return;
            CharacterWorkspaceId? active = requested.Session.ActiveWorkspaceId ?? requested.WorkspaceId;
            OwnerContextStamp? original = requested.Session.ActiveWorkspaceId is not null || active is null
                ? requested.Session.OwnerContext : requested.DisplayOwnerContext;
            if (_client is IOwnerBoundShellStateClient beforeSync
                && original is { } beforeStamp && beforeSync.CaptureOwnerContext() != beforeStamp) return;
            // Recheck after taking the gate: the state/owner may have changed
            // while a previous shell operation was finishing.
            if (syncPresenterContext
                && !(careerNonstructuralOrigin is not null
                    && CanReuseCareerNonstructuralShell(careerNonstructuralOrigin, requested)))
            {
                try
                {
                    await ShellWorkspaceContextSynchronization.SynchronizeAsync(
                        _shellPresenter, _client, requested, cancellationToken);
                }
                catch (InvalidOperationException) when (_client is IOwnerBoundShellStateClient changed
                    && original is { } previous && changed.CaptureOwnerContext() != previous)
                {
                    return;
                }
            }
            if (!ReferenceEquals(State, requested)) return;
            if (_client is IOwnerBoundShellStateClient bound)
            {
                if (original is not { IsValid: true } stamp || bound.CaptureOwnerContext() != stamp) return;
            }
            if (active is not null)
            {
                Preferences.Default.Set(SelectedWorkspacePreferenceKey, active.Value.Value);
            }
            else if (_initialized && State.OpenWorkspaces.Count == 0)
            {
                Preferences.Default.Remove(SelectedWorkspacePreferenceKey);
            }
            RefreshSurface();
        }
        finally
        {
            _shellSyncGate.Release();
        }
    }

    // Temporary local startup diagnostic, scoped to this invocation's ancestry.
    // 96 initialization + 192 restore details, plus one truncation marker each.
    // The extra allowance covers the newly subdivided opens; it never resets.
    // Never emit Activity tags, trace IDs or character data.
    private sealed class StartupShellTiming8910 : IDisposable
    {
        private static readonly System.Diagnostics.ActivitySource Activities = new("Chummer.Startup.Shell8910");
        private readonly System.Diagnostics.Activity root = new("startup-restore9222");
        private readonly System.Diagnostics.ActivityListener listener;
        private const int InitializeDetails = 96;
        private const int RestoreDetails = 192;
        private sealed record Detail(string Stage, long Elapsed);
        private readonly Detail?[] details = new Detail?[InitializeDetails + RestoreDetails + 2];
        private int initializeEvents, restoreEvents, detailCount, restorePhase, callbacks;
        private int admissionSampled9887;
        private System.Diagnostics.Activity? admissionRoot9887;
        private int collecting = 1;
        private int disposed;
#if !ANDROID
        private readonly System.IO.TextWriter output = Console.Out;
#endif
        internal Task FlushTask { get; private set; } = Task.CompletedTask;

        internal StartupShellTiming8910()
        {
            root.Start();
            listener = new System.Diagnostics.ActivityListener
            {
                ShouldListenTo = source => source.Name is "Chummer.Startup.Shell8910"
                    or "Chummer.Application.CharacterCreation.Completion",
                Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> options) =>
                    Sample9887(options.Name),
                SampleUsingParentId = (ref System.Diagnostics.ActivityCreationOptions<string> options) =>
                    Sample9887(options.Name),
                ActivityStarted = activity =>
                {
                    if (activity.OperationName == "admission-evaluate" && InScope(activity.Parent)
                        && HasAncestor9887(activity.Parent, "record-current-environment")
                        && Volatile.Read(ref admissionSampled9887) != 0)
                        Interlocked.CompareExchange(ref admissionRoot9887, activity, null);
                    Emit(activity, false);
                },
                ActivityStopped = activity => Emit(activity, true)
            };
            System.Diagnostics.ActivitySource.AddActivityListener(listener);
        }

        internal System.Diagnostics.Activity? BeginSelectedRestore()
        {
            Interlocked.Exchange(ref restorePhase, 1);
            return Activities.StartActivity("restore-selected");
        }

        private bool InScope(System.Diagnostics.Activity? current)
        {
            for (; current is not null; current = current.Parent)
                if (ReferenceEquals(current, root)) return true;
            return false;
        }

        private System.Diagnostics.ActivitySamplingResult Sample9887(string name)
        {
            var current = System.Diagnostics.Activity.Current;
            if (!InScope(current) || !Known(name))
                return System.Diagnostics.ActivitySamplingResult.None;
            if (name == "admission-evaluate")
                return HasAncestor9887(current, "record-current-environment")
                    && Interlocked.CompareExchange(ref admissionSampled9887, 1, 0) == 0
                        ? System.Diagnostics.ActivitySamplingResult.PropagationData
                        : System.Diagnostics.ActivitySamplingResult.None;
            if (name.StartsWith("admission-", StringComparison.Ordinal)
                && !InAdmissionScope9887(current))
                return System.Diagnostics.ActivitySamplingResult.None;
            return System.Diagnostics.ActivitySamplingResult.PropagationData;
        }

        private bool InAdmissionScope9887(System.Diagnostics.Activity? current)
        {
            for (; current is not null; current = current.Parent)
                if (ReferenceEquals(current, Volatile.Read(ref admissionRoot9887))) return true;
            return false;
        }

        private static bool HasAncestor9887(System.Diagnostics.Activity? current, string name)
        {
            for (; current is not null; current = current.Parent)
                if (current.OperationName == name && current.Source.Name == "Chummer.Startup.Shell8910")
                    return true;
            return false;
        }

        private static bool Known(string name) => name is
            "admission-evaluate" or
            "admission-context" or "admission-scope-open" or "admission-catalog-profile" or
            "admission-execute-profile" or "admission-catalog-metatypes" or "admission-execute-metatypes" or
            "admission-catalog-priorities" or "admission-execute-priorities" or "admission-catalog-skills" or
            "admission-execute-skills" or "admission-catalog-qualities" or "admission-execute-qualities" or
            "admission-catalog-traditions" or "admission-execute-traditions" or "admission-catalog-streams" or
            "admission-execute-streams" or "admission-catalog-powers" or "admission-execute-powers" or
            "admission-catalog-spells" or "admission-execute-spells" or "admission-catalog-complex-forms" or
            "admission-execute-complex-forms" or "admission-catalog-gear" or "admission-execute-gear" or
            "admission-catalog-lifestyles" or "admission-execute-lifestyles" or "admission-catalog-weapons" or
            "admission-execute-weapons" or "admission-catalog-armor" or "admission-execute-armor" or
            "admission-scope-retire" or "admission-final-fences" or "admission-issue" or
            "restore-selected" or "restore-overview-load" or "restore-overview-read" or "restore-overview-prepare"
            or "bootstrap-request" or "bootstrap-dispatched" or "bootstrap-inbound"
            or "bootstrap-projection" or "bootstrap-settings-catalogs" or "shell-roster" or "roster-inventory"
            or "roster-selected-read" or "roster-non-selected-read" or "roster-selection-unknown-read"
            or "display-read-roster" or "display-read-overview" or "display-read-verification" or "display-read-condition"
            or "display-read" or "workspace-lease" or "record-classify"
            or "ordinary-open" or "observed-open" or "display-projection" or "display-fences"
            or "workspace-open" or "auxiliary-validation"
            or "record-read-decode" or "record-materialize" or "record-history-ledger"
            or "record-rule-sources" or "record-current-environment" or "record-augmentation-ledger"
            or "draft-replay-decode" or "DraftHistoryReplay"
            or "overview-foundation" or "overview-contacts" or "overview-lifestyles" or "overview-finalization"
            or "overview-qualities" or "overview-magic"
            or "contacts-composite-load" or "contacts-composite-review"
            or "contacts-input-skills" or "contacts-input-magic" or "contacts-input-lifestyles"
            or "contacts-input-contacts" or "contacts-input-compose";

        private void Emit(System.Diagnostics.Activity activity, bool stopped)
        {
            Interlocked.Increment(ref callbacks);
            try
            {
                if (Volatile.Read(ref collecting) == 0 || !Known(activity.OperationName) || !InScope(activity.Parent)) return;
                // Only the first retained admission is sampled. Stop-only detail events
                // keep its 34 records inside the existing initialization/restore caps.
                if (activity.OperationName.StartsWith("admission-", StringComparison.Ordinal)
                    && (!stopped || !InAdmissionScope9887(activity))) return;
                bool restore = Volatile.Read(ref restorePhase) != 0;
                ref int events = ref (restore ? ref restoreEvents : ref initializeEvents);
                int limit = restore ? RestoreDetails : InitializeDetails;
                if (Volatile.Read(ref events) > limit) return;
                int eventIndex = Interlocked.Increment(ref events) - 1;
                if (eventIndex > limit) return;
                string name = activity.OperationName switch
                {
                    "DraftHistoryReplay" => "draft-history-replay",
                    _ => activity.OperationName
                };
                long elapsed = eventIndex < limit && stopped ? (long)Math.Round(activity.Duration.TotalMilliseconds,
                    MidpointRounding.AwayFromZero) : 0;
                string stage = eventIndex == limit
                    ? restore ? "shell-detail-truncated" : "shell-detail-initialize-truncated"
                    : "shell-detail-" + name + (stopped ? "-end" : "-begin");
                int index = Interlocked.Increment(ref detailCount) - 1;
                // Only fixed-name metadata enters this bounded per-invocation buffer.
                // No lock, I/O, subscriber callback or wait runs on a business path.
                Volatile.Write(ref details[index], new Detail(stage, elapsed));
            }
            catch { } // Diagnostics must not alter admission, cancellation or recovery.
            finally { Interlocked.Decrement(ref callbacks); }
        }

        internal static void WritePostPresenterBegin8991() => Write("post-presenter-owner-restore-begin", 0);

        private static void Write(string stage, long elapsed, System.IO.TextWriter? output = null)
        {
            try
            {
                string payload = FormattableString.Invariant(
                    $"CHUMMER_STARTUP_STAGE {{\"schema\":\"chummer.android.startup-stage-timing/v1\",\"stage\":\"{stage}\",\"elapsedMs\":{elapsed}}}");
#if ANDROID
                global::Android.Util.Log.Info(CreationBootstrapTimingLogTag, payload);
#else
                (output ?? Console.Out).WriteLine(payload);
#endif
            }
            catch { } // Diagnostics must not change reader acceptance or recovery.
        }

        internal void StopCollecting()
        {
            if (Interlocked.Exchange(ref collecting, 0) == 0) return;
            listener.Dispose();
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            StopCollecting();
            root.Dispose();
            // Preserve recorded order/durations, but keep log writers off the
            // measured path. A process killed before disposal may lose this trace.
            // Tests can await FlushTask; production never waits for the sink.
            try
            {
                FlushTask = Task.Run(async () =>
                {
                    while (Volatile.Read(ref callbacks) != 0) await Task.Yield();
                    foreach (Detail? detail in details)
                    {
                        if (detail is null) continue;
#if ANDROID
                        Write(detail.Stage, detail.Elapsed);
#else
                        Write(detail.Stage, detail.Elapsed, output);
#endif
                    }
                });
            }
            catch { }
        }
    }

    private static long TraceStartupStageTiming(string stage, long started)
    {
        long completed = System.Diagnostics.Stopwatch.GetTimestamp();
        long elapsed = checked((long)Math.Round(
            System.Diagnostics.Stopwatch.GetElapsedTime(started, completed).TotalMilliseconds,
            MidpointRounding.AwayFromZero));
        // Fixed stage names and durations only: no account, runner, path, token
        // or character content. These observations grant no readiness authority.
        string payload = FormattableString.Invariant(
            $"CHUMMER_STARTUP_STAGE {{\"schema\":\"chummer.android.startup-stage-timing/v1\",\"stage\":\"{stage}\",\"elapsedMs\":{elapsed}}}");
#if ANDROID
        global::Android.Util.Log.Info(CreationBootstrapTimingLogTag, payload);
#else
        Console.WriteLine(payload);
#endif
        return System.Diagnostics.Stopwatch.GetTimestamp();
    }

    private static void TraceCreationBootstrapTiming(
        NativeCreationBootstrapTimingSnapshot timing,
        long presenterCompletedTimestamp,
        long activeSectionCompletedTimestamp,
        long androidShellCompletedTimestamp,
        long pendingOutputsCompletedTimestamp,
        bool reusedPresenterShellSync,
        CharacterOverviewState finalState)
    {
        static long ElapsedMilliseconds(long started, long completed)
            => started > 0 && completed >= started
                ? checked((long)Math.Round(
                    System.Diagnostics.Stopwatch.GetElapsedTime(started, completed).TotalMilliseconds,
                    MidpointRounding.AwayFromZero))
                : -1;

        long coreCreateMilliseconds = ElapsedMilliseconds(
            timing.StartedTimestamp,
            timing.LoadStartedTimestamp);
        long presenterLoadMilliseconds = ElapsedMilliseconds(
            timing.LoadStartedTimestamp,
            timing.WorkspaceStatePublishedTimestamp);
        long presenterNavigationAndShellMilliseconds = ElapsedMilliseconds(
            timing.WorkspaceStatePublishedTimestamp,
            presenterCompletedTimestamp);
        long activeSectionMilliseconds = ElapsedMilliseconds(
            presenterCompletedTimestamp,
            activeSectionCompletedTimestamp);
        long androidShellMilliseconds = ElapsedMilliseconds(
            activeSectionCompletedTimestamp,
            androidShellCompletedTimestamp);
        long pendingOutputsMilliseconds = ElapsedMilliseconds(
            androidShellCompletedTimestamp,
            pendingOutputsCompletedTimestamp);
        long totalMilliseconds = ElapsedMilliseconds(
            timing.StartedTimestamp,
            pendingOutputsCompletedTimestamp);
        bool exactPublishedWorkspace = finalState.WorkspaceId is { } workspaceId
            && string.Equals(
                timing.PublishedWorkspaceId,
                workspaceId.Value,
                StringComparison.Ordinal);
        string payload = "{"
                         + "\"schema\":\"chummer.android.creation-bootstrap-timing/v1\","
                         + "\"actionId\":\"create_character\","
                         + $"\"loadStartObserved\":{timing.LoadStartObserved.ToString().ToLowerInvariant()},"
                         + $"\"workspaceStatePublished\":{timing.WorkspaceStatePublished.ToString().ToLowerInvariant()},"
                         + $"\"exactPublishedWorkspace\":{exactPublishedWorkspace.ToString().ToLowerInvariant()},"
                         + $"\"reusedPresenterShellSync\":{reusedPresenterShellSync.ToString().ToLowerInvariant()},"
                         + $"\"coreCreateMs\":{coreCreateMilliseconds},"
                         + $"\"presenterLoadMs\":{presenterLoadMilliseconds},"
                         + $"\"presenterNavigationAndShellMs\":{presenterNavigationAndShellMilliseconds},"
                         + $"\"activeSectionMs\":{activeSectionMilliseconds},"
                         + $"\"androidRetainedRefreshMs\":{(reusedPresenterShellSync ? androidShellMilliseconds : -1)},"
                         + $"\"androidFullShellSyncMs\":{(reusedPresenterShellSync ? -1 : androidShellMilliseconds)},"
                         + $"\"processPendingOutputsMs\":{pendingOutputsMilliseconds},"
                         + $"\"totalMs\":{totalMilliseconds}"
                         + "}";
#if ANDROID
        global::Android.Util.Log.Info(
            CreationBootstrapTimingLogTag,
            CreationBootstrapTimingLogPrefix + payload);
#else
        Console.WriteLine(CreationBootstrapTimingLogPrefix + payload);
#endif
    }

    private async Task<CharacterOverviewState?> RestoreSelectedWorkspaceAsync(CancellationToken cancellationToken,
        TaskCompletionSource<NativeStartupRunner?>? restoring)
    {
        if (State.Profile is not null && State.WorkspaceId is not null)
        {
            return null;
        }

        OwnerContextStamp? originalOwner = State.Session.OwnerContext;
        string selectedId = Preferences.Default.Get(SelectedWorkspacePreferenceKey, string.Empty);
        // The device-wide preference can name a runner from a previous owner.
        // It is only a selection hint, never authority to open that runner in
        // a newly initialized account (including an empty account roster).
        bool selectedBelongsToRoster = _client is not IOwnerBoundShellStateClient
            || State.OpenWorkspaces.Any(workspace =>
                string.Equals(workspace.Id.Value, selectedId, StringComparison.Ordinal));
        CharacterWorkspaceId? workspaceId = State.Session.ActiveWorkspaceId;
        workspaceId ??= State.OpenWorkspaces.FirstOrDefault(workspace =>
            string.Equals(workspace.Id.Value, selectedId, StringComparison.Ordinal))?.Id;
        if (workspaceId is null && selectedBelongsToRoster && !string.IsNullOrWhiteSpace(selectedId))
        {
            workspaceId = new CharacterWorkspaceId(selectedId);
        }
        workspaceId ??= State.OpenWorkspaces.Count == 1 ? State.OpenWorkspaces[0].Id : null;
        if (workspaceId is null)
        {
            return null;
        }

        Task LoadSelectedAsync(CharacterWorkspaceId id) => _presenter is CharacterOverviewPresenter concrete
            ? concrete.LoadAsync(id, cancellationToken,
                (stage, started) => { _ = TraceStartupStageTiming(stage, started); })
            : _presenter.LoadAsync(id, cancellationToken);

        // The roster has already passed its ordinary owner/current-rule admission.
        // Publish only this selected row and its exact owner/revisions as progress;
        // keep the original load, finalization and live fences running unchanged.
        if (restoring is not null && originalOwner is { IsValid: true } owner
            && State.OpenWorkspaces.FirstOrDefault(workspace => workspace.Id == workspaceId.Value) is { } row)
        {
            var pending = new NativeStartupRunner(owner, row);
            if (IsStartupRunnerCurrent(pending)) restoring.TrySetResult(pending);
        }

        await LoadSelectedAsync(workspaceId.Value);
        if (State.Profile is null
            && selectedBelongsToRoster
            && !string.IsNullOrWhiteSpace(selectedId)
            && !string.Equals(workspaceId.Value.Value, selectedId, StringComparison.Ordinal))
        {
            workspaceId = new CharacterWorkspaceId(selectedId);
            await LoadSelectedAsync(workspaceId.Value);
        }

        // LoadAsync reports faults in its raw state and retires display authority.
        // State deliberately hides that projection; treating the hidden empty state
        // as a completed restore would latch _initialized and make explicit retry
        // a no-op. Report only this attempt's still-current owner/workspace fault.
        CharacterOverviewState attempted = _presenter.State;
        if (attempted.Error is not null && attempted.WorkspaceId == workspaceId.Value
            && originalOwner is { IsValid: true } failedOwner
            && attempted.Session.OwnerContext == failedOwner
            && TryCaptureWorkspaceOwner(out OwnerContextStamp? currentOwner) && currentOwner == failedOwner)
        {
            var failure = new InvalidOperationException("The selected runner could not be restored.");
            InitialPhoneRouteFailureDiagnostic.Write(InitialPhoneRouteFailureStage.SelectedRestoreRejected, failure);
            throw failure;
        }

        // The concrete presenter's awaited LoadAsync already synchronizes Shell
        // through the exact owner-bound client. Keep that completed state rather
        // than rereading the same roster. Other presenters, failed/incomplete
        // loads and changed owner generations retain the full-sync fallback.
        // FinalizeShellAsync rechecks this exact state after its gate and writes
        // the selected-runner preference only under the current owner stamp.
        CharacterOverviewState restored = State;
        return _presenter is CharacterOverviewPresenter && _shellPresenter is ShellPresenter
            && CanReuseRestoredShellContext(originalOwner, workspaceId.Value, restored, _shellPresenter.State)
            ? restored : null;
    }

    internal static bool CanReuseRestoredShellContext(
        OwnerContextStamp? originalOwner,
        CharacterWorkspaceId requestedWorkspace,
        CharacterOverviewState restored,
        ShellState shell)
        => originalOwner is { IsValid: true } owner
           && restored is { IsBusy: false, Error: null, Profile: not null }
           && restored.WorkspaceId == requestedWorkspace
           && restored.DisplayOwnerContext == owner
           && restored.Session.OwnerContext == owner
           && restored.Session.ActiveWorkspaceId == requestedWorkspace
           && shell is { IsBusy: false, Error: null }
           && shell.OwnerContext == owner
           && shell.ActiveWorkspaceId == requestedWorkspace
           && shell.OpenWorkspaces.Any(workspace => workspace.Id == requestedWorkspace);

    private void RefreshSurface()
    {
        CharacterOverviewState state = State;
        ShellState shell = _shellPresenter.State;
        if (!TryCaptureNativeDisplayOwner(out OwnerContextStamp? owner)
            || (owner is not null && (state.Session.OwnerContext != owner || shell.OwnerContext != owner)))
        {
            Volatile.Write(ref _surface, new NativeSurfaceProjection(ShellSurfaceState.Empty, null));
            return;
        }
        // Keep provenance and value atomic. A late old-owner refresh can never
        // make its cached Shell roster visible under a newer authority stamp.
        Volatile.Write(ref _surface, new NativeSurfaceProjection(_surfaceResolver.Resolve(state, shell), owner));
    }

    private async Task PrepareOutputRequestAsync(Func<Task> prepare, CancellationToken cancellationToken)
    {
        OutputRequest? previous = _outputRequest.Value;
        _outputRequest.Value = new OutputRequest(State.PendingOutputBinding, cancellationToken);
        try
        {
            await prepare();
            CaptureOutputCancellation();
        }
        finally { _outputRequest.Value = previous; }
    }

    private void CaptureOutputCancellation()
    {
        WorkspaceOutputBinding? binding = State.PendingOutputBinding;
        if (binding is null) return;
        OutputRequest? request = _outputRequest.Value;
        // StateChanged runs in the preparing call's execution context, before
        // its explicit drain. Retain that call's token on this exact binding;
        // another call or notification retaining an older receipt cannot replace it.
        CancellationToken token = request is not null && !ReferenceEquals(binding, request.PreviousBinding)
            ? request.CancellationToken : default;
        _outputCancellations.GetValue(binding, _ => new OutputCancellation(token));
    }

    private async Task ProcessPendingOutputsAsync(CancellationToken cancellationToken = default)
    {
        // Every publication queues a drain. Explicit callers also wait for an
        // event-owned delivery instead of reporting completion at a busy gate.
        // Cancellation of a waiter never cancels another request's delivery.
        await _outputGate.WaitAsync(cancellationToken);
        try
        {
            CharacterOverviewState state = State;
            WorkspaceOutputBinding? binding = state.PendingOutputBinding;
            object? receipt = (object?)state.PendingDownload ?? (object?)state.PendingExport ?? state.PendingPrint;
            if (binding is null || receipt is null || _handledOutputs.TryGetValue(binding, out _)
                || !IsOutputCurrent(binding, receipt)
                // A concurrent publication may be visible before its event has
                // captured the caller. That event will enqueue its own drain.
                || !_outputCancellations.TryGetValue(binding, out OutputCancellation? request)) return;
            // A picker/print attempt can already have external effects. Never
            // replay it, including when cancellation preceded native selection.
            _handledOutputs.Add(binding, new object());
            using var deliveryCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                request.CancellationToken, binding.CancellationToken, _lifetime.Token);
            CancellationToken deliveryToken = deliveryCancellation.Token;
            bool IsCurrent() => !deliveryToken.IsCancellationRequested && IsOutputCurrent(binding, receipt);
            try
            {
                deliveryToken.ThrowIfCancellationRequested();
                if (!IsCurrent()) return;
                string? notice = receipt switch
                {
                    WorkspaceDownloadReceipt download => await SaveBoundOutputAsync(download.FileName,
                        MimeType(download.Format), download.ContentBase64, IsCurrent, deliveryToken),
                    WorkspaceExportReceipt export => await SaveBoundOutputAsync(export.FileName,
                        MimeType(export.Format), export.ContentBase64, IsCurrent, deliveryToken,
                        characterJson: export.Format == WorkspaceDocumentFormat.Json),
                    WorkspacePrintReceipt print => await _system.PrintPdfAsync(print.FileName,
                        print.ContentBase64, print.Title, IsCurrent, deliveryToken)
                        ? "Print dialog opened." : "Printing is not available on this device.",
                    _ => null
                };
                if (notice is not null && IsCurrent())
                {
                    _notice = notice;
                    _outputNotice = (binding, receipt, notice);
                }
            }
            catch (Exception error) when (error is not OutOfMemoryException
                and not StackOverflowException and not AccessViolationException)
            {
                if (IsCurrent())
                {
                    _notice = "Output stopped. Reopen the runner before trying again.";
                    _outputNotice = (binding, receipt, _notice);
                }
            }
        }
        finally
        {
            _outputGate.Release();
            // The presenter also drains an empty output queue on a save. Its
            // completion does not by itself change the selected runner.
            NotifySaveFeedbackProgress();
        }
    }

    private bool IsOutputCurrent(WorkspaceOutputBinding binding, object receipt)
        => !_disposed && binding.Matches(State, receipt) && IsNativePersistenceOwnerCurrent(binding.OriginalOwner);

    private async Task<string> SaveBoundOutputAsync(string fileName, string mediaType, string contentBase64,
        Func<bool> isCurrent, CancellationToken ct, bool characterJson = false)
    {
        ct.ThrowIfCancellationRequested();
        if (!isCurrent()) throw new OperationCanceledException("The original output context changed.");
        byte[] bytes = Convert.FromBase64String(contentBase64);
        try
        {
            await using MemoryStream stream = new(bytes, writable: false);
            bool saved = await _documents.SaveAsAsync(fileName, mediaType, stream, isCurrent, ct);
            ct.ThrowIfCancellationRequested();
            if (!isCurrent()) throw new OperationCanceledException("The original output context changed.");
            if (!saved) return "Save cancelled.";
            string notice = $"Saved {Path.GetFileName(fileName)}.";
            if (characterJson && bytes.Length > AndroidCharacterDocumentReader.MaxDocumentBytes)
                notice += " This JSON exceeds the 8 MiB phone import limit. For a phone round trip, use Download original file on the original native character (the native XML export option) and an XML file no larger than 8 MiB. Keep this JSON export.";
            return notice;
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private async Task SaveBase64Async(
        string fileName,
        string mediaType,
        string contentBase64,
        CancellationToken cancellationToken)
    {
        byte[] bytes = Convert.FromBase64String(contentBase64);
        try
        {
            await using MemoryStream stream = new(bytes, writable: false);
            bool saved = await _documents.SaveAsAsync(fileName, mediaType, stream, cancellationToken);
            _notice = saved ? $"Saved {Path.GetFileName(fileName)}." : "Save cancelled.";
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static string MimeType(WorkspaceDocumentFormat format)
        => format == WorkspaceDocumentFormat.Json ? "application/json" : "application/xml";

    private static WorkspaceDocumentFormat ParseFormat(string? value)
        => Enum.TryParse(value, ignoreCase: true, out WorkspaceDocumentFormat format)
            ? format
            : WorkspaceDocumentFormat.NativeXml;

    private void EnsureSelectedGroup()
    {
        string selectedId = Preferences.Default.Get(SelectedGroupPreferenceKey, string.Empty);
        if (_groups.Count == 0)
        {
            Preferences.Default.Remove(SelectedGroupPreferenceKey);
        }
        else if (!_groups.Any(group => string.Equals(group.GroupId, selectedId, StringComparison.Ordinal)))
        {
            Preferences.Default.Set(SelectedGroupPreferenceKey, _groups[0].GroupId);
        }
    }

    private string PlayPreferenceKey(string suffix)
    {
        string workspace = (State.Session.ActiveWorkspaceId ?? State.WorkspaceId)?.Value ?? "none";
        string group = SelectedGroup?.GroupId ?? "solo";
        return $"chummer.android.play.{workspace}.{group}.{suffix}";
    }

    private void RestorePlayState()
    {
        Interlocked.Increment(ref _quickDiceContext);
        LastSr5QuickDiceRoll = null;
        _play = new NativePlaySnapshot(
            Preferences.Default.Get(PlayPreferenceKey("physical"), 0),
            Preferences.Default.Get(PlayPreferenceKey("stun"), 0),
            Preferences.Default.Get(PlayPreferenceKey("pool"), 6),
            [],
            0,
            false,
            Preferences.Default.Get(PlayPreferenceKey("notes"), string.Empty));
    }

    private void SavePlayState()
    {
        Preferences.Default.Set(PlayPreferenceKey("physical"), _play.PhysicalDamage);
        Preferences.Default.Set(PlayPreferenceKey("stun"), _play.StunDamage);
        Preferences.Default.Set(PlayPreferenceKey("pool"), _play.LastPool);
        Preferences.Default.Set(PlayPreferenceKey("notes"), _play.Notes);
    }

    private static void ClearPlayPreferences(
        IReadOnlyList<OpenWorkspaceState> workspaces,
        IReadOnlyList<AndroidLinkedGroup> groups)
    {
        string[] workspaceIds = workspaces
            .Select(static workspace => workspace.Id.Value)
            .Append("none")
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        string[] groupIds = groups
            .Select(static group => group.GroupId)
            .Append("solo")
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        foreach (string workspaceId in workspaceIds)
        {
            foreach (string groupId in groupIds)
            {
                foreach (string suffix in new[] { "physical", "stun", "pool", "notes" })
                {
                    Preferences.Default.Remove($"chummer.android.play.{workspaceId}.{groupId}.{suffix}");
                }
            }
        }
    }

    private void OnPresenterStateChanged(object? sender, EventArgs e)
    {
        CaptureOutputCancellation();
        ObserveSyncDisplay();
        Interlocked.Increment(ref _pdfShareEpoch);
        if (_outputNotice is { } output && !IsOutputCurrent(output.Binding, output.Receipt))
        {
            if (_notice == output.Notice) _notice = null;
            _outputNotice = null;
        }
        if (_durableSaveNotice is { } saved && !saved.Matches(State))
        {
            _durableSaveNotice = null;
            if (saved.FeedbackText is { } feedback && ReferenceEquals(_notice, feedback)) _notice = null;
        }
        RetireSpecializationAcknowledgementNotice();
        ObserveAfterRunRewardSelection();
        InvalidateWorkspaceObservation();
        if (IsWorkspaceOwnerInitialized()) PersistCharacterSettingsCatalog();
        RefreshSurface();
        NotifySaveFeedbackProgress();
        _ = ProcessPendingOutputsAsync();
    }

    private void RestoreCharacterSettingsCatalog()
    {
        _persistedCharacterSettingsCatalogJson = Preferences.Default.Get(
            CharacterSettingsCatalogPreferenceKey,
            string.Empty);
        if (!string.IsNullOrWhiteSpace(_persistedCharacterSettingsCatalogJson))
        {
            DesktopPreferenceStateRuntime.SetCurrent(
                DesktopPreferenceStateRuntime.Current with
                {
                    CharacterSettingsCatalogJson = _persistedCharacterSettingsCatalogJson
                });
        }
    }

    private void PersistCharacterSettingsCatalog()
    {
        string catalogJson = State.Preferences.CharacterSettingsCatalogJson ?? string.Empty;
        if (string.Equals(catalogJson, _persistedCharacterSettingsCatalogJson, StringComparison.Ordinal))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(catalogJson))
        {
            Preferences.Default.Remove(CharacterSettingsCatalogPreferenceKey);
        }
        else
        {
            Preferences.Default.Set(CharacterSettingsCatalogPreferenceKey, catalogJson);
        }
        _persistedCharacterSettingsCatalogJson = catalogJson;
        DesktopPreferenceStateRuntime.SetCurrent(State.Preferences);
    }

    private void OnShellStateChanged(object? sender, EventArgs e)
    {
        RefreshSurface();
        NotifySaveFeedbackProgress();
    }

    private void OnAccountChanged(object? sender, EventArgs e)
    {
        Interlocked.Increment(ref _saveFeedbackContextGeneration);
        ObserveSyncDisplay();
        Interlocked.Increment(ref _pdfShareEpoch);
        RetireCreationCompletionAdvice();
        RetireContinuationCatalogOnAccountChange();
        RequestPendingWorkspaceOwnerInitialization();
        NotifyChanged();
    }

    private void OnE2EAuthorityChanged(object? sender, EventArgs e)
    {
        Interlocked.Increment(ref _saveFeedbackContextGeneration);
        ClearWorkspaceAuthority();
        NotifyChanged();
        if (AndroidE2EAuthority.Enabled && !_disposed)
        {
            _ = RefreshWorkspaceAuthorityForOptInAsync();
        }
    }

    private async Task RefreshWorkspaceAuthorityForOptInAsync()
    {
        try
        {
            _ = await TryRefreshWorkspaceAuthorityAsync(
                expectedWorkspaceId: State.WorkspaceId,
                expectedPayloadSha256: null,
                _lifetime.Token);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            ClearWorkspaceAuthority();
        }
    }

    private void NotifyChanged()
    {
        // Unknown notifications remain conservative. Only the ordinary
        // presenter/shell and verified checkpoint paths opt into progress.
        Interlocked.Increment(ref _saveFeedbackContextGeneration);
        NotifySaveFeedbackProgress();
    }

    private void NotifySaveFeedbackProgress()
    {
        // Use the already-published immutable projections, not the owner-aware
        // State getter. Revisions/busy/roster updates within this context do not
        // retire generic waiting feedback before the durable journal joins.
        CharacterOverviewState overview = _presenter.State;
        ShellState shell = _shellPresenter.State;
        var context = new SaveFeedbackDisplayContext(overview.DisplayOwnerContext,
            overview.Session.OwnerContext, overview.WorkspaceId, overview.Session.ActiveWorkspaceId,
            shell.OwnerContext, shell.ActiveWorkspaceId);
        if (Interlocked.Exchange(ref _saveFeedbackDisplayContext, context) != context)
            Interlocked.Increment(ref _saveFeedbackContextGeneration);
        if (!_disposed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private static string DisplayName(string name, string alias)
        => !string.IsNullOrWhiteSpace(alias) ? alias : !string.IsNullOrWhiteSpace(name) ? name : "runner";

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        RetireCreationCompletionAdvice();
        TabletInspectorDrafts.Clear();
        AdvanceAfterRunRewardSelection();
        _lifetime.Cancel();
        InvalidateWorkspaceObservation();
        _presenter.StateChanged -= OnPresenterStateChanged;
        _shellPresenter.StateChanged -= OnShellStateChanged;
        if (_continuationRoaming is not null) _continuationRoaming.ProgressChanged -= OnContinuationSyncProgressChanged;
        _account.Changed -= OnAccountChanged;
        AndroidE2EAuthority.Changed -= OnE2EAuthorityChanged;
        // Await continuations may still release these process-scoped gates or read
        // the canceled lifetime token. Disposing them synchronously here would
        // turn an otherwise safe shutdown race into ObjectDisposedException.
    }
}
