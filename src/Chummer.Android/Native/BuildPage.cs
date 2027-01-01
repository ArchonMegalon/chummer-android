using System.Globalization;
using System.Text.Json;
using Chummer.Android.Platform;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Layouts;

namespace Chummer.Android.Native;

public sealed record BuildPageRouteMarker(string AutomationId, string Label);

public sealed record CreationIdentityRouteState(bool IsEnabled, string Blocker);

internal sealed record CreationBudgetRoute(string Title, string Detail, bool CanOpen, Func<Task> Open,
    IReadOnlyList<string> Blockers, Func<string, Task>? OpenForBudget = null,
    CreationSkillsDashboardRecovery? SkillsRecovery = null)
{
    internal Task OpenBudgetAsync(string budgetId) => !CanOpen ? Task.CompletedTask
        : OpenForBudget?.Invoke(budgetId) ?? Open();
}

/// <summary>
/// One synchronous dashboard render only. Full packet checks are shared by its
/// budget cards, stage cards and Continue links, never retained across refreshes
/// or used to admit a mutation. Page/action boundaries still revalidate Core state.
/// </summary>
internal sealed class CreationDashboardRenderReadiness(
    Func<bool> attributes, Func<bool> skills, Func<bool> qualities,
    Func<bool> magicResonance, Func<bool> contacts, Func<bool> resources)
{
    private readonly Lazy<bool> _attributes = new(attributes);
    private readonly Lazy<bool> _skills = new(skills);
    private readonly Lazy<bool> _qualities = new(qualities);
    private readonly Lazy<bool> _magicResonance = new(magicResonance);
    private readonly Lazy<bool> _contacts = new(contacts);
    private readonly Lazy<bool> _resources = new(resources);
    public bool Attributes => _attributes.Value;
    public bool Skills => _skills.Value;
    public bool Qualities => _qualities.Value;
    public bool MagicResonance => _magicResonance.Value;
    public bool Contacts => _contacts.Value;
    public bool Resources => _resources.Value;
}

// Finalization has its own owner-bound queue key; other creation phases retain
// their existing contracts. A same-ID account switch must retire this request.
internal sealed record CreationFinalizationProjectionBinding(
    CreationDashboardProjectionBinding Dashboard,
    OwnerContextStamp? Owner,
    string? Tab,
    string? Action,
    string? Section)
{
    public bool Matches(CharacterOverviewState state, CharacterCreationWizardSnapshot snapshot)
        => Dashboard.Matches(state, snapshot) && state.DisplayOwnerContext == Owner
           && state.Session.OwnerContext == Owner && state.ActiveTabId == Tab
           && state.ActiveActionId == Action && state.ActiveSectionId == Section;
}

public sealed record CreationDashboardRouteReadyMarker(
    string Schema,
    string RouteAutomationId,
    string DashboardAutomationId,
    string WorkspaceId,
    long ContentRevision,
    long SavedRevision,
    string ContentDigest,
    string SourceDigest,
    string RuntimeFingerprint,
    string BuildMethod,
    string SnapshotDigest,
    bool CharacterCreated,
    bool AuthorityReady);

public sealed record CreationDashboardProjectionBinding(
    string WorkspaceId,
    long ContentRevision,
    long SavedRevision,
    string ContentDigest,
    string SourceDigest,
    string RuntimeFingerprint,
    string BuildMethod,
    string SnapshotDigest)
{
    public static bool TryCreate(
        CharacterOverviewState state,
        CharacterCreationWizardSnapshot snapshot,
        out CreationDashboardProjectionBinding? binding)
    {
        binding = null;
        if (state.Profile?.Created != false
            || state.WorkspaceId is not { } workspaceId
            || state.ContentRevision <= 0
            || snapshot.WorkspaceRevision != state.ContentRevision
            || !string.Equals(snapshot.WorkspaceId, workspaceId.Value, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(snapshot.ContentDigest)
            || !IsBootstrapAuthorityBindingValue(snapshot.SourceDigest)
            || !IsBootstrapAuthorityBindingValue(snapshot.RuntimeFingerprint)
            || string.IsNullOrWhiteSpace(snapshot.BuildMethod)
            || string.IsNullOrWhiteSpace(snapshot.SnapshotDigest))
        {
            return false;
        }

        // Source/runtime authority is intentionally absent from the initial presentation snapshot.
        // This binding only schedules the Core prerequisite load that obtains and validates that
        // authority; downstream acceptance remains revision-, content-, and digest-bound.
        binding = new CreationDashboardProjectionBinding(
            workspaceId.Value,
            state.ContentRevision,
            state.SavedRevision,
            snapshot.ContentDigest,
            snapshot.SourceDigest,
            snapshot.RuntimeFingerprint,
            snapshot.BuildMethod,
            snapshot.SnapshotDigest);
        return true;
    }

    private static bool IsBootstrapAuthorityBindingValue(string? value)
        => value is not null
           && (value.Length == 0 || !string.IsNullOrWhiteSpace(value));

    public bool Matches(
        CharacterOverviewState state,
        CharacterCreationWizardSnapshot snapshot)
        => TryCreate(state, snapshot, out CreationDashboardProjectionBinding? current)
           && Equals(current);
}

public enum CreationDashboardAuthorityPhaseState
{
    NotApplicable,
    Loading,
    Ready,
    Failed
}

public enum CreationDashboardAuthorityPhase
{
    Prerequisite,
    Attributes,
    Skills,
    Contacts,
    Resources
}

public static class CreationDashboardProjectionScheduler
{
    // Loading includes both queued and running work. Keeping the first two
    // pending phases in a fixed order retains every running request (the
    // per-domain queues share it) and fills a vacated slot immediately. A
    // whole-batch barrier needlessly delayed Resources behind slower Skills
    // even after Attributes had completed. This never admits a third loader
    // or weakens the all-domain, revision-bound route-ready check.
    public static IReadOnlyList<CreationDashboardAuthorityPhase> NextBatch(
        CreationDashboardAuthorityPhaseProgress progress)
    {
        if (progress.Prerequisite == CreationDashboardAuthorityPhaseState.Loading)
        {
            return [CreationDashboardAuthorityPhase.Prerequisite];
        }

        if (progress.Prerequisite == CreationDashboardAuthorityPhaseState.Ready)
        {
            CreationDashboardAuthorityPhase[] pending =
            [
                .. PhaseWhenLoading(progress.Attributes, CreationDashboardAuthorityPhase.Attributes),
                .. PhaseWhenLoading(progress.Skills, CreationDashboardAuthorityPhase.Skills),
                .. PhaseWhenLoading(progress.Contacts, CreationDashboardAuthorityPhase.Contacts),
                .. PhaseWhenLoading(progress.Resources, CreationDashboardAuthorityPhase.Resources)
            ];
            return pending.Take(2).ToArray();
        }

        return
        [
            .. PhaseWhenLoading(progress.Contacts, CreationDashboardAuthorityPhase.Contacts),
            .. PhaseWhenLoading(progress.Resources, CreationDashboardAuthorityPhase.Resources)
        ];
    }

    public static bool ShouldRenderAfterCompletion(
        CreationDashboardAuthorityPhase phase,
        CreationDashboardAuthorityPhaseProgress progress)
        => phase switch
        {
            CreationDashboardAuthorityPhase.Prerequisite => true,
            CreationDashboardAuthorityPhase.Attributes or CreationDashboardAuthorityPhase.Skills
                or CreationDashboardAuthorityPhase.Contacts or CreationDashboardAuthorityPhase.Resources
                => NextBatch(progress).Count == 0,
            _ => throw new ArgumentOutOfRangeException(nameof(phase), phase, null)
        };

    public static bool ShouldAdvanceWithoutRenderAfterCompletion(
        CreationDashboardAuthorityPhase phase,
        CreationDashboardAuthorityPhaseProgress progress)
        => phase switch
        {
            CreationDashboardAuthorityPhase.Prerequisite => false,
            CreationDashboardAuthorityPhase.Attributes or CreationDashboardAuthorityPhase.Skills
                or CreationDashboardAuthorityPhase.Contacts or CreationDashboardAuthorityPhase.Resources
                => NextBatch(progress).Count > 0,
            _ => throw new ArgumentOutOfRangeException(nameof(phase), phase, null)
        };

    private static IEnumerable<CreationDashboardAuthorityPhase> PhaseWhenLoading(
        CreationDashboardAuthorityPhaseState state,
        CreationDashboardAuthorityPhase phase)
    {
        if (state == CreationDashboardAuthorityPhaseState.Loading)
        {
            yield return phase;
        }
    }
}

public sealed record CreationDashboardAuthorityPhaseProgress(
    CreationDashboardAuthorityPhaseState Prerequisite,
    CreationDashboardAuthorityPhaseState Attributes,
    CreationDashboardAuthorityPhaseState Skills,
    CreationDashboardAuthorityPhaseState Contacts,
    CreationDashboardAuthorityPhaseState Resources)
{
    public bool HasLoading
        => Prerequisite == CreationDashboardAuthorityPhaseState.Loading
           || Attributes == CreationDashboardAuthorityPhaseState.Loading
           || Skills == CreationDashboardAuthorityPhaseState.Loading
           || Contacts == CreationDashboardAuthorityPhaseState.Loading
           || Resources == CreationDashboardAuthorityPhaseState.Loading;

    public int LoadingCount
        => (Prerequisite == CreationDashboardAuthorityPhaseState.Loading ? 1 : 0)
           + (Attributes == CreationDashboardAuthorityPhaseState.Loading ? 1 : 0)
           + (Skills == CreationDashboardAuthorityPhaseState.Loading ? 1 : 0)
           + (Contacts == CreationDashboardAuthorityPhaseState.Loading ? 1 : 0)
           + (Resources == CreationDashboardAuthorityPhaseState.Loading ? 1 : 0);

    public bool IsTerminalReady
        => IsReadyOrNotApplicable(Prerequisite)
           && IsReadyOrNotApplicable(Attributes)
           && IsReadyOrNotApplicable(Skills)
           && IsReadyOrNotApplicable(Contacts)
           && IsReadyOrNotApplicable(Resources);

    public static CreationDashboardAuthorityPhaseProgress ForBuildMethod(string buildMethod)
    {
        bool priorityOrSumToTen = buildMethod is (CharacterCreationBuildMethods.Priority
            or CharacterCreationBuildMethods.SumToTen);
        return new(
            priorityOrSumToTen
                ? CreationDashboardAuthorityPhaseState.Loading
                : CreationDashboardAuthorityPhaseState.NotApplicable,
            priorityOrSumToTen
                ? CreationDashboardAuthorityPhaseState.Loading
                : CreationDashboardAuthorityPhaseState.NotApplicable,
            priorityOrSumToTen
                ? CreationDashboardAuthorityPhaseState.Loading
                : CreationDashboardAuthorityPhaseState.NotApplicable,
            CreationDashboardAuthorityPhaseState.Loading,
            priorityOrSumToTen
                ? CreationDashboardAuthorityPhaseState.Loading
                : CreationDashboardAuthorityPhaseState.NotApplicable);
    }

    public CreationDashboardAuthorityPhaseProgress WithTerminal(
        CreationDashboardAuthorityPhase phase,
        bool failed)
    {
        CreationDashboardAuthorityPhaseState terminal = failed
            ? CreationDashboardAuthorityPhaseState.Failed
            : CreationDashboardAuthorityPhaseState.Ready;
        return phase switch
        {
            // A failed prerequisite prevents these dependent reads from starting.
            // Settle pending dependencies as failures so Retry can finish too.
            CreationDashboardAuthorityPhase.Prerequisite => this with
            {
                Prerequisite = terminal,
                Attributes = failed && Attributes == CreationDashboardAuthorityPhaseState.Loading
                    ? CreationDashboardAuthorityPhaseState.Failed
                    : Attributes,
                Skills = failed && Skills == CreationDashboardAuthorityPhaseState.Loading
                    ? CreationDashboardAuthorityPhaseState.Failed
                    : Skills
            },
            CreationDashboardAuthorityPhase.Attributes => this with { Attributes = terminal },
            CreationDashboardAuthorityPhase.Skills => this with { Skills = terminal },
            CreationDashboardAuthorityPhase.Contacts => this with { Contacts = terminal },
            CreationDashboardAuthorityPhase.Resources => this with { Resources = terminal },
            _ => throw new ArgumentOutOfRangeException(nameof(phase), phase, null)
        };
    }

    private static bool IsReadyOrNotApplicable(CreationDashboardAuthorityPhaseState state)
        => state is CreationDashboardAuthorityPhaseState.Ready
            or CreationDashboardAuthorityPhaseState.NotApplicable;
}

public sealed record CreationDashboardAuthorityProjection(
    CreationDashboardProjectionBinding Binding,
    CreationDashboardAuthorityPhaseProgress Progress,
    CharacterCreationFoundationResult<CharacterCreationPrerequisiteState>? Prerequisite,
    CharacterCreationFoundationResult<CharacterCreationAttributesState>? Attributes,
    CharacterCreationFoundationResult<CharacterCreationSkillsState>? Skills,
    CharacterCreationContactsInteractionLoadResult? Contacts,
    CharacterCreationResourcesInteractionLoadResult? Resources,
    string? PrerequisiteFailureReason = null,
    string? AttributesFailureReason = null,
    string? SkillsFailureReason = null,
    string? ContactsFailureReason = null,
    string? ResourcesFailureReason = null)
{
    public static CreationDashboardAuthorityProjection Loading(
        CreationDashboardProjectionBinding binding)
        => new(
            binding,
            CreationDashboardAuthorityPhaseProgress.ForBuildMethod(binding.BuildMethod),
            Prerequisite: null,
            Attributes: null,
            Skills: null,
            Contacts: null,
            Resources: null);

    public bool HasFailure
        => Progress.Prerequisite == CreationDashboardAuthorityPhaseState.Failed
           || Progress.Attributes == CreationDashboardAuthorityPhaseState.Failed
           || Progress.Skills == CreationDashboardAuthorityPhaseState.Failed
           || Progress.Contacts == CreationDashboardAuthorityPhaseState.Failed
           || Progress.Resources == CreationDashboardAuthorityPhaseState.Failed;
}

public static class BuildPageUiProjection
{
    internal static CreationSkillsDashboardRecovery SkillsRecovery(
        CharacterCreationFoundationResult<CharacterCreationSkillsState>? skills)
        => new(skills is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } state }
            ? state.PendingDraft is not null
            : null);

    internal static string SkillsRecoveryLabel(CreationSkillsDashboardRecovery recovery)
        => CreationAllocationStrings.Get(recovery.CheckResourceKey, recovery.HasSavedDraft == true
            ? "Review saved Skills choices against current rules"
            : "Check Skills availability");

    public const string CreationIdentityDraftContractUnavailable =
        "creation-identity-draft-contract-unavailable";
    public const string CreationKarmaAuthorityRequired =
        "creation-karma-authority-required";

    public static BuildPageRouteMarker RouteMarker(CharacterProfileSection? profile)
        => profile switch
        {
            null => new("phone-runner-empty", PhoneStrings.Get("RunnerEmpty", "No runner loaded")),
            { Created: false } => new("phone-runner-create", PhoneStrings.Get("RunnerCreation", "Creation runner")),
            _ => new("phone-runner-sheet", PhoneStrings.Get("RunnerCareer", "Career runner"))
        };

    public static string SaveToolbarText(bool hasDurableSaveNotice)
        => hasDurableSaveNotice ? PhoneStrings.Get("RunnerSaved", "Saved.") : PhoneStrings.Get("Save", "Save");

    // Display only: localize canonical identifiers, never rewrite the retained
    // projection, labels supplied by the user, or the IDs used by navigation/admission.
    public static string StageLabel(string stepId, string fallback)
        => PhoneStrings.Get("CreationStep." + stepId, fallback);

    public static string MethodLabel(string method)
        => PhoneStrings.Get("CreationMethod." + method, RunnerSessionCoordinator.HumanizeId(method));

    // The projected Mundane step is an empty placeholder. A stale editor or
    // a previous Magic draft still needs its existing review route.
    internal static bool IsEmptyMundaneStage(CharacterCreationWizardStageState stage,
        CharacterCreationMagicResonanceEditorState? currentEditor)
        => stage is { StepId: CharacterCreationWizardStepIds.MagicResonance,
                IsRequired: false, IsComplete: false, BudgetIds.Count: 0,
                Blockers.Count: 0, Warnings.Count: 0, LegalNextStepIds.Count: 0 }
            && currentEditor is { Talent.Kind: CharacterCreationMagicResonanceKinds.Mundane,
                HasPendingDraft: false, CanEdit: true, Blockers.Count: 0 };

    public static bool ShowCreationStage(CharacterCreationWizardSnapshot snapshot, CharacterCreationWizardStageState stage)
    {
        // Rules & sources is a read-only summary, not a decision or a wizard step.
        // It stays available in the overflow menu; Core's snapshot is unchanged.
        if (stage.StepId == CharacterCreationWizardStepIds.Basics) return false;
        // Priority chooses metatype in the typed method editor. The shared
        // inventory's Foundation/Life Modules cards belong to the other journey,
        // not to unfinished Priority work. This only filters navigation: retain
        // the snapshot, blockers, budgets and finalization authority unchanged.
        return snapshot.RulesetId != "sr5"
            || snapshot.BuildMethod is not (CharacterCreationBuildMethods.Priority
                or CharacterCreationBuildMethods.SumToTen)
            || stage.StepId is not (CharacterCreationWizardStepIds.Foundation
                or CharacterCreationWizardStepIds.LifeModules)
            || stage.IsRequired || stage.IsAvailable || stage.IsComplete
            || stage.Blockers.Count != 0 || stage.Warnings.Count != 0
            || stage.Status != CharacterCreationWizardStepStatuses.NotStarted;
    }

    public static string BudgetLabel(CharacterCreationBudgetState budget, string? canonicalBudgetId = null)
        => (canonicalBudgetId ?? budget.BudgetId) switch
        {
            CharacterCreationMagicResonancePresentationBudgetIds.Tradition => CreationKarmaCopy.Tradition,
            CharacterCreationMagicResonancePresentationBudgetIds.Stream => CreationKarmaCopy.Stream,
            CharacterCreationMagicResonancePresentationBudgetIds.AdeptPowerPoints => PhoneStrings.Get("CreationPowerPoints", "Power points"),
            CharacterCreationMagicResonancePresentationBudgetIds.Spells => CreationKarmaCopy.Spells,
            CharacterCreationMagicResonancePresentationBudgetIds.ComplexForms => CreationKarmaCopy.ComplexForms,
            _ => PhoneStrings.Get("CreationBudget." + (canonicalBudgetId ?? budget.BudgetId), budget.Label)
        };

    public static string BudgetUnit(string unit)
        => PhoneStrings.Get("CreationUnit." + (string.IsNullOrWhiteSpace(unit) ? "points" : unit),
            string.IsNullOrWhiteSpace(unit) ? "points" : unit);

    public static string BudgetRemaining(decimal remaining)
        => PhoneStrings.Format("CreationRemaining", "{0:0.##} left", remaining);

    // Filter the effective ledger only, after typed projections have replaced
    // placeholders. Stage navigation remains available to revise allocations.
    public static bool ShowCreationBudget(CharacterCreationBudgetState budget)
        => !budget.IsExact || budget.Blockers.Count != 0 || budget.Remaining != 0
            || budget.Total < 0 || budget.Used != budget.Total;

    /// <summary>
    /// Lets an exact, revision-bound typed domain projection rehydrate a Creation route whose
    /// generic wizard snapshot still carries the conservative legal-options placeholder.  The
    /// placeholder is not a competing domain authority: Attributes, Skills, Qualities, Magic, Contacts, and
    /// Resources are opened only by their dedicated typed projections, whose domain
    /// must match the destination step. A finalization
    /// requirement for this same stage's not-yet-authored draft is likewise not an editor
    /// entry prerequisite. The finalization snapshot remains unchanged and still blocks
    /// finishing the character. A consistently completed, blocker-free stage can be
    /// revisited even when the generic projection retains its unavailable flag.
    /// No stage opens from the generic snapshot alone.
    /// </summary>
    public static bool CanOpenExactTypedCreationStage(
        CharacterCreationWizardStageState stage,
        string authorityStepId,
        bool exactTypedAuthorityReady)
    {
        ArgumentNullException.ThrowIfNull(stage);
        if (!exactTypedAuthorityReady
            || !string.Equals(stage.StepId, authorityStepId, StringComparison.Ordinal)
            || stage.StepId is not (CharacterCreationWizardStepIds.Attributes
                or CharacterCreationWizardStepIds.Skills
                or CharacterCreationWizardStepIds.Qualities
                or CharacterCreationWizardStepIds.MagicResonance
                or CharacterCreationWizardStepIds.ContactsLifestyles
                or CharacterCreationWizardStepIds.Resources))
        {
            return false;
        }

        bool hasCompleteStatus = string.Equals(
            stage.Status, CharacterCreationWizardStepStatuses.Complete, StringComparison.Ordinal);
        if (stage.IsComplete || hasCompleteStatus)
            return stage.IsComplete && hasCompleteStatus && stage.Blockers.Count == 0;

        // A saved composite allocation can need revalidation for finalization
        // while the current, exact Resources authority still permits editing.
        // Keep those completion blockers; opening the editor must not strand
        // the player outside the page needed to review the saved allocation.
        if (stage.StepId == CharacterCreationWizardStepIds.Resources
            && stage.Blockers.Count == 2
            && stage.Blockers.Contains("creation-composite-stage-rebase-required", StringComparer.Ordinal)
            && stage.Blockers.Contains(CharacterCreationFinalizationBlockers.ResourcesDraftRequired, StringComparer.Ordinal))
            return true;

        // Core can expose an editor as available while finalization
        // still requires its first draft. This is not an editor prerequisite.
        if (stage.Blockers.Count == 1
            && (stage.StepId == CharacterCreationWizardStepIds.Qualities
                && stage.Blockers[0] == CharacterCreationFinalizationBlockers.QualitiesDraftRequired
                || stage.StepId == CharacterCreationWizardStepIds.MagicResonance
                && stage.Blockers[0] == CharacterCreationFinalizationBlockers.MagicResonanceDraftRequired))
            return true;

        // The shared stage also reports Lifestyle readiness. It must not prevent
        // entering the separately validated Contacts editor. This opens Contacts
        // only; it does not clear the stage's blocker or complete finalization.
        if (stage.StepId == CharacterCreationWizardStepIds.ContactsLifestyles
            && stage.IsAvailable
            && stage.Blockers.Count == 1
            && stage.Blockers[0] == CharacterCreationWizardProjector.LifestylesAuthorityUnavailable)
            return true;

        if (stage.IsAvailable)
            return stage.Blockers.Count == 0;
        if (stage.Blockers.Count != 1)
            return false;
        if (string.Equals(
                stage.Blockers[0],
                "creation-wizard-legal-options-authority-unavailable",
                StringComparison.Ordinal))
        {
            return true;
        }

        string? ownMissingDraftBlocker = stage.StepId switch
        {
            CharacterCreationWizardStepIds.Attributes => CharacterCreationFinalizationBlockers.AttributesDraftRequired,
            CharacterCreationWizardStepIds.Skills => CharacterCreationFinalizationBlockers.SkillsDraftRequired,
            CharacterCreationWizardStepIds.Qualities => CharacterCreationFinalizationBlockers.QualitiesDraftRequired,
            CharacterCreationWizardStepIds.MagicResonance => CharacterCreationFinalizationBlockers.MagicResonanceDraftRequired,
            CharacterCreationWizardStepIds.Resources => CharacterCreationFinalizationBlockers.ResourcesDraftRequired,
            _ => null
        };
        return ownMissingDraftBlocker is not null
               && string.Equals(stage.Blockers[0], ownMissingDraftBlocker, StringComparison.Ordinal);
    }

    // Completion describes the saved draft; only the current typed packet admits
    // editing. A terminal refusal must still offer the existing read-only reload.
    public static bool CompletedCreationStageNeedsReload(
        CharacterCreationWizardStageState stage, bool exactTypedAuthorityReady)
        => !exactTypedAuthorityReady
           && stage.StepId is (CharacterCreationWizardStepIds.Attributes or CharacterCreationWizardStepIds.Skills)
           && stage.IsComplete
           && stage.Status == CharacterCreationWizardStepStatuses.Complete
           && stage.Blockers.Count == 0;

    public static bool CanReloadCreationAuthority(
        CharacterOverviewState state, bool displayCurrent, bool loading, bool retryInProgress)
        => displayCurrent && !state.IsBusy && state.ConflictState is null
           && !loading && !retryInProgress;

    public static bool HasExactTypedResourcesAuthority(
        CharacterCreationResourcesInteractionLoadResult? result,
        CharacterOverviewState overview)
    {
        ArgumentNullException.ThrowIfNull(overview);
        return result is
               {
                   Outcome: CharacterCreationResourcesOutcomes.Available,
                   State: { } state
               }
               && CreationResourcesPhoneAuthority.IsReady(state, overview);
    }

    public static string CreationResourcesStageBlocker(
        CreationDashboardAuthorityProjection projection)
    {
        ArgumentNullException.ThrowIfNull(projection);
        return projection.Progress.Resources switch
        {
            CreationDashboardAuthorityPhaseState.Loading => "creation-authority-loading",
            CreationDashboardAuthorityPhaseState.Failed => projection.ResourcesFailureReason
                ?? "creation-resources-authority-load-failed",
            _ => FirstBlocker(
                     projection.Resources?.Blockers,
                     projection.Resources?.State?.Blockers,
                     projection.Resources?.State?.Budget.Blockers)
                 ?? "creation-resources-authority-unavailable"
        };
    }

    private static string? FirstBlocker(params IEnumerable<string>?[] candidates)
        => candidates
            .Where(static candidate => candidate is not null)
            .SelectMany(static candidate => candidate!)
            .FirstOrDefault(static blocker => !string.IsNullOrWhiteSpace(blocker));

    public static CreationDashboardRouteReadyMarker? CreationDashboardRouteReady(
        CharacterOverviewState state,
        CharacterCreationWizardSnapshot snapshot,
        CreationDashboardAuthorityProjection? projection)
    {
        if (state.Profile?.Created != false
            || projection is null
            || projection.HasFailure
            || !projection.Progress.IsTerminalReady
            || !projection.Binding.Matches(state, snapshot))
        {
            return null;
        }

        CreationDashboardProjectionBinding binding = projection.Binding;
        return new CreationDashboardRouteReadyMarker(
            "chummer.android.creation-dashboard-route-ready/v1",
            "phone-runner-create",
            "creation-wizard-dashboard",
            binding.WorkspaceId,
            binding.ContentRevision,
            binding.SavedRevision,
            binding.ContentDigest,
            binding.SourceDigest,
            binding.RuntimeFingerprint,
            binding.BuildMethod,
            binding.SnapshotDigest,
            CharacterCreated: false,
            AuthorityReady: true);
    }

    public static CreationIdentityRouteState CreationIdentityRoute(
        IReadOnlyList<string> coreBlockers)
        => new(
            IsEnabled: false,
            Blocker: coreBlockers.FirstOrDefault(static blocker => !string.IsNullOrWhiteSpace(blocker))
                     ?? CreationIdentityDraftContractUnavailable);

    /// <summary>
    /// Consumes a terminal outcome that can no longer be applied to the page's
    /// current binding.  Returning true tells the UI boundary to refresh so it
    /// can cancel the stale projection and request authority for the current
    /// workspace revision.  Without that refresh, a completed stale outcome
    /// can leave the page displaying its fail-closed loading state forever.
    /// </summary>
    public static bool ConsumeRejectedCreationPhaseForRefresh<TResult>(
        LatestBackgroundProjectionQueue<CreationDashboardProjectionBinding, TResult> queue,
        BackgroundProjectionRequest<CreationDashboardProjectionBinding> request)
        => queue.TryAccept(request);
}

/// <summary>
/// Protects Creation navigation and Save operations from dashboard rebuilds, including
/// updates between a hidden button's Pressed and Clicked events. Background completions are still
/// accepted immediately; only their destructive visual refresh is coalesced.
/// </summary>
public sealed class CreationNavigationRefreshLease
{
    private enum LeaseState
    {
        Idle,
        Pressed,
        Navigating
    }

    private readonly object _sync = new();
    private LeaseState _state;
    private bool _refreshPending;
    private long _generation;

    public bool IsActive
    {
        get
        {
            lock (_sync)
                return _state != LeaseState.Idle;
        }
    }

    public bool HasPendingRefresh
    {
        get
        {
            lock (_sync)
                return _refreshPending;
        }
    }

    public long ActiveGeneration
    {
        get
        {
            lock (_sync)
                return _state == LeaseState.Idle ? 0 : _generation;
        }
    }

    public long BeginPress()
    {
        lock (_sync)
        {
            if (_state == LeaseState.Navigating)
                return 0;

            _generation = NextGeneration(_generation);
            _state = LeaseState.Pressed;
            return _generation;
        }
    }

    public bool TryBeginNavigation(long pressGeneration, out long navigationGeneration)
    {
        lock (_sync)
        {
            navigationGeneration = 0;
            if (_state == LeaseState.Navigating)
                return false;

            if (_state == LeaseState.Pressed)
            {
                if (pressGeneration == 0 || pressGeneration != _generation)
                    return false;
            }
            else
            {
                // Accessibility activation can publish Clicked without Pressed.
                // A non-zero generation from an old rendered button is stale.
                if (pressGeneration != 0)
                    return false;
                _generation = NextGeneration(_generation);
            }

            _state = LeaseState.Navigating;
            navigationGeneration = _generation;
            return true;
        }
    }

    public bool TryDeferRefresh()
    {
        lock (_sync)
        {
            if (_state == LeaseState.Idle)
                return false;

            _refreshPending = true;
            return true;
        }
    }

    public bool CancelPress(long pressGeneration)
        => TryCancelPress(pressGeneration, out bool refresh) && refresh;

    public bool TryCancelPress(long pressGeneration, out bool refreshRequired)
    {
        lock (_sync)
        {
            refreshRequired = false;
            if (_state != LeaseState.Pressed || pressGeneration != _generation)
                return false;

            refreshRequired = Release(discardPending: false);
            return true;
        }
    }

    public bool TryPrepareExplicitRefresh()
    {
        lock (_sync)
        {
            // An explicit retry supersedes an abandoned press (for example when
            // Released could not post its settlement and no Clicked followed).
            // Never release a Clicked action that has already claimed navigation.
            if (_state == LeaseState.Navigating)
                return false;

            // The caller refreshes immediately. Late callbacks carrying the old
            // non-zero press generation remain rejected while this lease is idle.
            Release(discardPending: true);
            return true;
        }
    }

    public bool CompleteNavigation(long navigationGeneration, bool departed)
    {
        lock (_sync)
        {
            if (_state != LeaseState.Navigating || navigationGeneration != _generation)
                return false;

            return Release(discardPending: departed);
        }
    }

    public void DiscardForDeparture()
    {
        lock (_sync)
            Release(discardPending: true);
    }

    private bool Release(bool discardPending)
    {
        bool refresh = _refreshPending && !discardPending;
        _refreshPending = false;
        _state = LeaseState.Idle;
        return refresh;
    }

    private static long NextGeneration(long generation)
    {
        long next = unchecked(generation + 1);
        return next == 0 ? 1 : next;
    }
}

/// <summary>
/// Settles Released cleanup through a positive delayed post. Android queues its
/// PerformClick after the Released listener returns, so a same-turn dispatcher
/// post can still run before MAUI publishes Clicked.
/// </summary>
public sealed class CreationNavigationReleaseScheduler
{
    private readonly Func<TimeSpan, Action, bool> _postDelayed;

    public CreationNavigationReleaseScheduler(Func<TimeSpan, Action, bool> postDelayed)
        => _postDelayed = postDelayed ?? throw new ArgumentNullException(nameof(postDelayed));

    public bool TrySchedule(TimeSpan delay, Action callback)
    {
        if (delay <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(delay), "Release settlement must use a positive delay.");
        ArgumentNullException.ThrowIfNull(callback);
        return _postDelayed(delay, callback);
    }
}

public sealed record CreationNavigationActionResult(
    bool Claimed,
    long Generation,
    bool Departed,
    bool Canceled,
    bool RefreshRequired,
    Exception? Error);

/// <summary>
/// Owns one Clicked navigation and converts cancellation/failure into a result.
/// Exceptions from an async-void MAUI event must never escape to Android.
/// </summary>
public sealed class CreationNavigationActionRunner
{
    private readonly CreationNavigationRefreshLease _lease;

    public CreationNavigationActionRunner(CreationNavigationRefreshLease lease)
        => _lease = lease ?? throw new ArgumentNullException(nameof(lease));

    public async Task<CreationNavigationActionResult> RunAsync(
        long pressGeneration,
        Func<Task> selected,
        Func<bool> hasDeparted,
        Action<bool, long>? claimObserved = null)
    {
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(hasDeparted);
        if (!_lease.TryBeginNavigation(pressGeneration, out long navigationGeneration))
        {
            claimObserved?.Invoke(false, pressGeneration);
            return new CreationNavigationActionResult(
                Claimed: false,
                Generation: pressGeneration,
                Departed: false,
                Canceled: false,
                RefreshRequired: false,
                Error: null);
        }
        claimObserved?.Invoke(true, navigationGeneration);

        bool canceled = false;
        Exception? error = null;
        try
        {
            await selected();
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            error = ex;
        }

        bool departed = false;
        try
        {
            departed = hasDeparted();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Route observation is part of the contained async-void boundary too.
            // Complete the claim as a stayed-page failure so the lease cannot strand.
            error ??= ex;
        }
        bool refresh = _lease.CompleteNavigation(navigationGeneration, departed);
        return new CreationNavigationActionResult(
            Claimed: true,
            Generation: navigationGeneration,
            Departed: departed,
            Canceled: canceled,
            RefreshRequired: refresh,
            Error: error);
    }
}

public sealed class BuildPage : NativePageBase
{
    private ActivityIndicator? _partialProjectionSpinner;
    private Label? _partialProjectionStatus;

    private void StopPartialProjectionFeedback()
    {
        if (_partialProjectionSpinner is not null)
            _partialProjectionSpinner.IsRunning = _partialProjectionSpinner.IsVisible = false;
        if (_partialProjectionStatus is not null) _partialProjectionStatus.IsVisible = false;
        _partialProjectionSpinner = null;
        _partialProjectionStatus = null;
    }

    private const string CreationDashboardRouteReadyLogTag = "ChummerRoute";
    private const string CreationNavigationTraceLogTag = "ChummerCreation";
    private const int CreationNavigationTraceMaximumPerAppearance = 64;
    private const string CreationDashboardRouteReadyLogPrefix =
        "CHUMMER_CREATION_DASHBOARD_READY ";
    private static readonly JsonSerializerOptions CreationDashboardRouteReadyJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
    private static readonly TimeSpan CreationDashboardRouteReadySettleDelay =
        TimeSpan.FromMilliseconds(750);
    private static readonly TimeSpan CreationDashboardRouteReadyPollDelay =
        TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan CreationDashboardRouteReadyMaximumWait =
        TimeSpan.FromSeconds(25);
    private static readonly TimeSpan CreationNavigationReleaseSettlementDelay =
        TimeSpan.FromMilliseconds(100);
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 16
    };
    private readonly ScrollView _bodyScroll;
    private readonly ToolbarItem _save;
    private readonly LatestBackgroundProjectionQueue<
        CreationDashboardProjectionBinding,
        CreationPrerequisitePhoneLoad> _creationPrerequisiteQueue = new();
    private readonly LatestBackgroundProjectionQueue<
        CreationDashboardProjectionBinding,
        CharacterCreationFoundationResult<CharacterCreationAttributesState>> _creationAttributesQueue = new();
    private readonly LatestBackgroundProjectionQueue<
        CreationDashboardProjectionBinding,
        CharacterCreationFoundationResult<CharacterCreationSkillsState>> _creationSkillsQueue = new();
    private readonly LatestBackgroundProjectionQueue<
        CreationDashboardProjectionBinding,
        CharacterCreationContactsInteractionLoadResult> _creationContactsQueue = new();
    private readonly LatestBackgroundProjectionQueue<
        CreationDashboardProjectionBinding,
        CharacterCreationResourcesInteractionLoadResult> _creationResourcesQueue = new();
    private readonly LatestBackgroundProjectionQueue<
        CreationFinalizationProjectionBinding,
        CharacterCreationFinalizationResult<CharacterCreationFinalizationState>> _creationFinalizationQueue = new();
    private readonly ICharacterCreationResourcesInteractionPresenter? _resourcesPresenter;
    private readonly ICharacterCreationGearInteractionPresenter? _gearPresenter;
    private readonly ICharacterOverviewPresenter? _overviewPresenter;
    private CreationDashboardAuthorityProjection? _creationProjection;
    private CreationFinalizationProjectionBinding? _creationFinalizationBinding;
    private CharacterCreationFinalizationResult<CharacterCreationFinalizationState>?
        _creationFinalizationAuthority;
    private string? _creationFinalizationFailureReason;
    private CancellationTokenSource? _creationDashboardRouteReadyLifetime;
    private long _creationDashboardAppearanceGeneration;
    private long _dossierRenderGeneration;
    private long _creationDashboardRouteReadyEmittedGeneration = -1;
    private readonly CreationNavigationRefreshLease _creationNavigationRefreshLease = new();
    private readonly CreationNavigationReleaseScheduler _creationNavigationReleaseScheduler;
    private readonly CreationNavigationActionRunner _creationNavigationActionRunner;
    private int _creationNavigationTraceCount;
    private CancellationTokenSource? _creationRetryLifetime;
    private CharacterOverviewState? _creationRetryDisplay;
    private bool _creationRetrySlow;
    private bool _resetScrollOnNextRefresh;
    private CharacterOverviewState? _persistedReceiptDisplay;
    private CharacterCreationFinalizationReceipt? _persistedCreationReceipt;
    private CreationKarmaPhoneSession? _karmaDashboardSession;
    private ToolbarItem? _creationRules;
    private CancellationTokenSource? _pdfShareCancellation;
    private Picker? _workspacePicker;
    private Button? _emptyRosterCreate;

    protected override void OnPageActionAvailabilityChanged()
    {
        if (_workspacePicker is { } picker)
            picker.IsEnabled = !IsPageActionRunning;
        if (_emptyRosterCreate is { } create)
            create.IsEnabled = !IsPageActionRunning && !Coordinator.State.IsBusy;
    }

    public BuildPage(
        RunnerSessionCoordinator coordinator,
        ICharacterCreationResourcesInteractionPresenter? resourcesPresenter = null,
        ICharacterOverviewPresenter? overviewPresenter = null,
        ICharacterCreationGearInteractionPresenter? gearPresenter = null) : base(coordinator)
    {
        _resourcesPresenter = resourcesPresenter;
        _overviewPresenter = overviewPresenter;
        _gearPresenter = gearPresenter;
        _creationNavigationReleaseScheduler = new(
            (delay, action) => Dispatcher.DispatchDelayed(delay, action));
        _creationNavigationActionRunner = new(_creationNavigationRefreshLease);
        Title = "Runner";
        AutomationId = "phone-runner-page";
        _save = new ToolbarItem
        {
            Text = PhoneStrings.Get("Save", "Save"),
            AutomationId = "build-save-runner",
            Command = new Command(async () => await RunAsync(SaveRunnerAsync))
        };
        ToolbarItems.Add(_save);
        _creationPrerequisiteQueue.Completed += completion => ScheduleCreationPhaseAcceptance(
            _creationPrerequisiteQueue,
            completion.Request,
            CreationDashboardAuthorityPhase.Prerequisite,
            AcceptCreationPrerequisite);
        _creationPrerequisiteQueue.Failed += failure => ScheduleCreationPhaseAcceptance(
            _creationPrerequisiteQueue,
            failure.Request,
            CreationDashboardAuthorityPhase.Prerequisite,
            AcceptCreationPrerequisite);
        _creationAttributesQueue.Completed += completion => ScheduleCreationPhaseAcceptance(
            _creationAttributesQueue,
            completion.Request,
            CreationDashboardAuthorityPhase.Attributes,
            AcceptCreationAttributes);
        _creationAttributesQueue.Failed += failure => ScheduleCreationPhaseAcceptance(
            _creationAttributesQueue,
            failure.Request,
            CreationDashboardAuthorityPhase.Attributes,
            AcceptCreationAttributes);
        _creationSkillsQueue.Completed += completion => ScheduleCreationPhaseAcceptance(
            _creationSkillsQueue,
            completion.Request,
            CreationDashboardAuthorityPhase.Skills,
            AcceptCreationSkills);
        _creationSkillsQueue.Failed += failure => ScheduleCreationPhaseAcceptance(
            _creationSkillsQueue,
            failure.Request,
            CreationDashboardAuthorityPhase.Skills,
            AcceptCreationSkills);
        _creationContactsQueue.Completed += completion => ScheduleCreationPhaseAcceptance(
            _creationContactsQueue,
            completion.Request,
            CreationDashboardAuthorityPhase.Contacts,
            AcceptCreationContacts);
        _creationContactsQueue.Failed += failure => ScheduleCreationPhaseAcceptance(
            _creationContactsQueue,
            failure.Request,
            CreationDashboardAuthorityPhase.Contacts,
            AcceptCreationContacts);
        _creationResourcesQueue.Completed += completion => ScheduleCreationPhaseAcceptance(
            _creationResourcesQueue,
            completion.Request,
            CreationDashboardAuthorityPhase.Resources,
            AcceptCreationResources);
        _creationResourcesQueue.Failed += failure => ScheduleCreationPhaseAcceptance(
            _creationResourcesQueue,
            failure.Request,
            CreationDashboardAuthorityPhase.Resources,
            AcceptCreationResources);
        _creationFinalizationQueue.Completed += completion =>
            ScheduleCreationFinalizationAcceptance(completion.Request);
        _creationFinalizationQueue.Failed += failure =>
            ScheduleCreationFinalizationAcceptance(failure.Request);
        _bodyScroll = new ScrollView { Content = _body };
        Content = _bodyScroll;
    }

    protected override string GetOperationFailureText(Exception error)
        => CreationFlowStrings.Get("Dashboard.Unavailable",
            "Your creation choices could not be loaded. Reopen this runner to try again.");

    protected override void OnAppearing()
    {
        BeginRunnerLoad();
        Coordinator.AccountAiPreferenceChanged -= OnAccountAiPreferenceChanged;
        Coordinator.AccountAiPreferenceChanged += OnAccountAiPreferenceChanged;
        base.OnAppearing();
    }

    private async Task SaveRunnerAsync()
    {
        var original = Coordinator.State;
        long appearance = CaptureAppearanceGeneration();
        if (!IsCurrentAppearanceGeneration(appearance) || !Coordinator.CanSaveToolbarRunner) return;
        // The same dashboard refresh lease that protects navigation also
        // prevents queued read completions from starting new readers while
        // Save joins the old readers and obtains mutation admission.
        long saveGeneration = 0;
        IDisposable? scheduledReadPause = null;
        if (original.Profile?.Created == false
            && !_creationNavigationRefreshLease.TryBeginNavigation(0, out saveGeneration)) return;
        try
        {
            bool refreshKarma = Coordinator.CanOpenCreationKarma();
            if (original.Profile?.Created == false)
            {
                // Background Creation reads use the same Android owner lease as
                // Save. Cancellation alone does not mean a synchronous Core read
                // has returned that lease. Join those readers without blocking the
                // UI, then recheck this gesture's exact owner, runner and appearance.
                if (_creationDashboardRouteReadyLifetime is not { } lifetime) return;
                CancellationToken token = lifetime.Token;
                _save.Text = PhoneStrings.Get("SavingRunnerSync", "Saving runner…");
                _save.IsEnabled = false;
                CancelCreationRetry();
                CancelCreationProjectionQueues();
                _creationProjection = null;
                await JoinCreationProjectionQueuesAsync(token);
                // Child pages can still own a scheduled synchronous read after
                // departure. Join that shared read lane and hold new readers
                // until this one Save returns; Core owner admission is unchanged.
                scheduledReadPause = await Coordinator.PauseCreationReadsForSaveAsync(token);
                token.ThrowIfCancellationRequested();
                if (!IsCurrentAppearanceGeneration(appearance)) return;
                if (!Coordinator.IsCreationFinalizationDisplayCurrent(original))
                {
                    Coordinator.RefuseToolbarSaveBeforeDispatch(original);
                    return;
                }
            }
            await Coordinator.SaveAsync();
            scheduledReadPause?.Dispose();
            scheduledReadPause = null;
            // Save changes the saved-revision binding even when no choices changed.
            // This dashboard retains no editable draft: reopen the persisted Core
            // authority, without rebasing a child editor or dispatching another save.
            if (refreshKarma && IsCurrentAppearanceGeneration(appearance)
                && Coordinator.State.WorkspaceId == original.WorkspaceId
                && Coordinator.State.DisplayOwnerContext == original.DisplayOwnerContext
                && Coordinator.State.Session.OwnerContext == original.DisplayOwnerContext
                && Coordinator.CanOpenCreationKarma())
            {
                try { await PrepareForAppearanceRefreshAsync(_creationDashboardRouteReadyLifetime!.Token); }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    Coordinator.ReportToolbarSaveRefreshFailure(original);
                }
            }
        }
        finally
        {
            scheduledReadPause?.Dispose();
            if (saveGeneration != 0)
            {
                bool departed = !IsCurrentAppearanceGeneration(appearance)
                    || !IsCurrentCreationDashboardPage();
                bool refresh = _creationNavigationRefreshLease.CompleteNavigation(saveGeneration, departed);
                if (refresh && !departed)
                {
                    try { await RefreshAfterBackgroundReadAsync(appearance); }
                    catch (Exception error) when (error is not OutOfMemoryException)
                    {
                        Coordinator.ReportToolbarSaveRefreshFailure(original);
                    }
                }
            }
        }
    }

    private void BeginRunnerLoad()
    {
        CancelCreationRetry();
        Interlocked.Exchange(ref _creationNavigationTraceCount, 0);
        _resetScrollOnNextRefresh = true;
        ForgetStarterAccount();
        _creationDashboardRouteReadyLifetime?.Cancel();
        _creationDashboardRouteReadyLifetime?.Dispose();
        _creationDashboardRouteReadyLifetime = new CancellationTokenSource();
        _creationDashboardAppearanceGeneration++;
        _body.IsEnabled = true;
        // This page survives child navigation and workspace selection. Neither
        // path may expose old controls while the current quote/receipt loads.
        _dossierRenderGeneration++;
        _workspacePicker = null;
        RetireEmptyRosterCreate();
        _body.Clear();
        Title = "Runner";
        // Retained toolbar actions belong to the previous rendered runner too.
        // Refresh re-enables Save and creates the current rules menu after load.
        foreach (ToolbarItem item in ToolbarItems) item.IsEnabled = false;
        _body.Add(new ActivityIndicator { IsRunning = true, AutomationId = "phone-runner-loading" });
        var loading = NativeTheme.Body(AndroidSurfaceStrings.Resolve()["Runner.Loading"], NativeTheme.Muted);
        loading.AutomationId = "phone-runner-loading-message";
        _body.Add(loading);
    }

    private OriginStoryReadiness? _lifeStoryLoad;

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        long appearance = CaptureAppearanceGeneration();
        _persistedReceiptDisplay = null;
        _persistedCreationReceipt = null;
        _karmaDashboardSession = null;
        _lifeStoryLoad = null;
        var original = Coordinator.State;
        if (Coordinator.CanReadRetainedOriginBook(original))
        {
            try
            {
                var loaded = await Coordinator.LoadOriginStoryReadinessAsync(cancellationToken,
                    () => IsCurrentAppearanceGeneration(appearance));
                if (IsCurrentAppearanceGeneration(appearance)
                    && Coordinator.IsOriginStoryReadinessCurrent(loaded))
                {
                    _lifeStoryLoad = loaded;
                }
            }
            catch (Exception error) when (error is IOException or InvalidOperationException
                or OperationCanceledException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        }
        if (Coordinator.CanOpenCreationKarma())
        {
            // Requote the saved auxiliary draft on appearance or runner switch.
            // The generic Priority projection and a historical decision's quote
            // cannot establish the current Karma budget.
            var karma = new CreationKarmaPhoneSession(Coordinator);
            await karma.ReloadAsync(false, cancellationToken,
                () => IsCurrentAppearanceGeneration(appearance));
            if (IsCurrentAppearanceGeneration(appearance) && karma.FrameCurrent)
                _karmaDashboardSession = karma;
            return;
        }
        if (original.Profile?.Created != true) return;
        var receipt = await Coordinator.LoadPersistedPriorityTableCreationReceiptAsync(original, cancellationToken);
        if (!IsCurrentAppearanceGeneration(appearance)
            || !Coordinator.IsPersistedCreationReceiptDisplayCurrent(original)) return;
        _persistedReceiptDisplay = original;
        _persistedCreationReceipt = receipt;
    }

    protected override void OnDisappearing()
    {
        Coordinator.AccountAiPreferenceChanged -= OnAccountAiPreferenceChanged;
        RetireEmptyRosterCreate();
        StopPartialProjectionFeedback();
        CancelCreationRetry();
        _pdfShareCancellation?.Cancel();
        _lifeStoryLoad = null;
        _persistedReceiptDisplay = null;
        _persistedCreationReceipt = null;
        _karmaDashboardSession = null;
        _creationNavigationRefreshLease.DiscardForDeparture();
        ForgetStarterAccount();
        _creationDashboardRouteReadyLifetime?.Cancel();
        _creationDashboardRouteReadyLifetime?.Dispose();
        _creationDashboardRouteReadyLifetime = null;
        _creationDashboardAppearanceGeneration++;
        CancelCreationProjectionQueues();
        // Child creation pages persist auxiliary drafts without necessarily changing the
        // character XML revision represented by CharacterOverviewState.  A completed typed
        // projection can therefore be revision-current yet auxiliary-state-stale when this
        // page reappears.  Never retain those terminal results across a route boundary: the
        // next appearance must reload every typed authority from Core's current auxiliary
        // state.  The individual presenters keep the strict revision and digest checks.
        _creationProjection = null;
        base.OnDisappearing();
    }

    protected override void Refresh()
    {
        StopPartialProjectionFeedback();
        _dossierRenderGeneration++;
        _workspacePicker = null;
        RetireEmptyRosterCreate();
        _body.Clear();
        _save.Text = Coordinator.ToolbarSaveText
            ?? BuildPageUiProjection.SaveToolbarText(Coordinator.HasDurableSaveNotice);
        _save.IsEnabled = Coordinator.CanSaveToolbarRunner;
        UpdateCreationRulesMenu();
        BuildPageRouteMarker routeMarker = BuildPageUiProjection.RouteMarker(Coordinator.State.Profile);
        AddRouteMarker(routeMarker.AutomationId, routeMarker.Label);
        ResetScrollForCurrentAppearance();
        // A refused action must be visible before the long creation dashboard,
        // not several screens below it. Keep the exact existing state/notice.
        AddFeedback();
        // A live save is excluded from cold recovery. Keep its exact status
        // reachable even when this device cannot start new suggestions.
        if (Coordinator.State.Profile is not null
            && Coordinator.TryGetPendingCreationCompletion(out var draft, out var career, out var key))
        {
            long saveGeneration = _dossierRenderGeneration;
            var recovery = NativeTheme.PrimaryButton(CreationCompletionPage.Copy("CheckResult", "Check save status"));
            recovery.AutomationId = "creation-completion-pending-open";
            recovery.Clicked += async (_, _) =>
            {
                if (saveGeneration != _dossierRenderGeneration || !ReferenceEquals(Shell.Current?.CurrentPage, this)
                    || !Coordinator.TryGetPendingCreationCompletion(out var currentDraft, out var currentCareer, out var currentKey)
                    || !ReferenceEquals(currentDraft, draft) || !ReferenceEquals(currentCareer, career) || currentKey != key) return;
                await Navigation.PushAsync(new CreationCompletionPage(Coordinator)
                    { Title = CreationCompletionPage.Copy("SaveStatus.Title", "Save status") });
            };
            _body.Add(recovery);
        }
        else if (Coordinator.State.Profile is not null)
        {
            var coldCustody = Coordinator.ReadColdCompletionCustodyState();
            if (coldCustody == RunnerSessionCoordinator.CompletionColdCustodyState.Retained)
            {
                _body.Add(NativeTheme.Body(CreationCompletionPage.Copy("SaveStatus.Help",
                    "Check whether your last changes were saved, then reopen your saved runner or draft."), NativeTheme.Muted));
                long saveGeneration = _dossierRenderGeneration;
                var recovery = NativeTheme.PrimaryButton(CreationCompletionPage.Copy("CheckResult", "Check save status"));
                recovery.AutomationId = "creation-completion-cold-open";
                recovery.Clicked += async (_, _) =>
                {
                    if (saveGeneration != _dossierRenderGeneration || !ReferenceEquals(Shell.Current?.CurrentPage, this)) return;
                    if (Coordinator.ReadColdCompletionCustodyState() == RunnerSessionCoordinator.CompletionColdCustodyState.Retained)
                        await Navigation.PushAsync(new CreationCompletionRecoveryPage(Coordinator));
                    else Refresh();
                };
                _body.Add(recovery);
            }
            else if (coldCustody == RunnerSessionCoordinator.CompletionColdCustodyState.Unavailable)
            {
                var status = NativeTheme.Body(CreationCompletionPage.LocalHistoryUnavailableText, NativeTheme.Muted);
                status.AutomationId = "creation-completion-local-history-unavailable";
                _body.Add(status);
            }
        }
        if (Coordinator.State.Profile is null)
        {
            Title = "Runner";
            _body.Add(NativeTheme.Title(PhoneStrings.Get("RunnerOpenFirst", "Open a runner first")));
            _body.Add(NativeTheme.Body(PhoneStrings.Get("RunnerLocalFile", "Your file stays on this device unless you choose to link it."), NativeTheme.Muted));
            Button open = NativeTheme.PrimaryButton(PhoneStrings.Get("OpenFile", "Open file"));
            open.Clicked += async (_, _) => await RunAsync(() => Coordinator.OpenLocalAsync());
            _body.Add(open);
            AddEmptyRosterCreate();
            return;
        }

        if (Coordinator.State.Profile.Created == false)
        {
            Title = PhoneStrings.Get("RunnerCreate", "Create");
            if (string.Equals(Coordinator.State.Rules?.GameEdition, "SR6", StringComparison.OrdinalIgnoreCase))
            {
                AddWorkspacePicker();
                if (Coordinator.IsCurrentSr6LifePathDraft())
                {
                    var displayed = Coordinator.State;
                    bool saved = Coordinator.CanOpenSr6LifePathStory(displayed);
                    long appearance = CaptureAppearanceGeneration();
                    long render = _dossierRenderGeneration;
                    _body.Add(NativeTheme.Title(PhoneStrings.Get("NewRunnerMethodLifePath", "Life Path")));
                    _body.Add(NativeTheme.Body(saved
                        ? PhoneStrings.Get("LifePathStoryScope", "Read the story details saved with this runner.")
                        : PhoneStrings.Get("LifePathStorySaveFirst", "Save this runner to read its story."), NativeTheme.Muted));
                    var read = NativeTheme.ReadingButton(PhoneStrings.Get("LifePathStoryOpen", "Read saved story"));
                    read.AutomationId = "sr6-life-path-story-open";
                    read.IsEnabled = saved;
                    read.Clicked += async (_, _) => await RunAsync(async () =>
                    {
                        if (render != _dossierRenderGeneration || !IsCurrentAppearanceGeneration(appearance)
                            || !Coordinator.CanOpenSr6LifePathStory(displayed)) return;
                        await Navigation.PushAsync(new Sr6LifePathStoryPage(Coordinator, displayed));
                    });
                    _body.Add(read);
                    return;
                }
                _body.Add(NativeTheme.Title(Sr6CreationCopy.Text("Title")));
                _body.Add(NativeTheme.Body(Sr6CreationCopy.Text("Scope"), NativeTheme.Muted));
                if (Coordinator.CanOpenSr6Foundation())
                {
                    var displayed = Coordinator.State;
                    long appearance = CaptureAppearanceGeneration();
                    long render = _dossierRenderGeneration;
                    var open = NativeTheme.PrimaryButton(Sr6CreationCopy.Text("Open"));
                    open.AutomationId = "sr6-foundation-open";
                    open.Clicked += async (_, _) => await RunAsync(async () =>
                    {
                        if (render != _dossierRenderGeneration || !IsCurrentAppearanceGeneration(appearance)
                            || !ReferenceEquals(displayed.Profile, Coordinator.State.Profile)
                            || displayed.DisplayOwnerContext != Coordinator.State.DisplayOwnerContext
                            || !Coordinator.CanOpenSr6Foundation()) return;
                        await Navigation.PushAsync(new Sr6CreationFoundationPage(Coordinator));
                    });
                    _body.Add(open);
                }
                else _body.Add(NativeTheme.Body(Sr6CreationCopy.Text("OtherMethods"), NativeTheme.Muted));
                return;
            }
            AddRetainedOriginBookRoute();
            AddCreationWizardDashboard();
            return;
        }

        Title = PhoneStrings.Get("RunnerSheet", "Sheet");
        if (!AddWorkspacePicker())
        {
            Label runnerName = NativeTheme.Title(
                PhoneStrings.RunnerName(Coordinator.State.Profile.Name, Coordinator.State.Profile.Alias), 24);
            runnerName.AutomationId = "build-career-runner-name";
            _body.Add(runnerName);
        }
        AddCharacterPdfShare();
        bool isSr5CareerRunner = Sr5CareerWizardCatalog.IsSr5CareerRunner(
            Coordinator.State.Profile.Created,
            Coordinator.State.Rules?.GameEdition);
        if (isSr5CareerRunner)
        {
            // The phone Career landing surface is deliberately wizard-first. Eagerly
            // materializing the legacy dossier and every generic build tab creates dozens
            // of native controls while Android is returning focus from the document picker.
            // Their implementations remain available for later, separately composed parity
            // work; the current phone beta does not instantiate them on this critical route.
            AddRetainedOriginBookRoute();
            AddSr5CareerWizardRoute();
            AddSummary();
            return;
        }

        if (RunnerSessionCoordinator.IsSr6Career(Coordinator.State))
        {
            CharacterOverviewState display = Coordinator.State;
            long appearance = CaptureAppearanceGeneration(), render = _dossierRenderGeneration;
            var advance = NativeTheme.PrimaryButton(Sr6CareerAttributePage.Copy("Title"));
            advance.AutomationId = "build-sr6-career-attributes";
            advance.IsEnabled = Coordinator.CanOpenSr6CareerAttributes(display);
            advance.Clicked += async (_, _) => await RunAsync(async () =>
            {
                if (!IsCurrentAppearanceGeneration(appearance) || render != _dossierRenderGeneration
                    || !Coordinator.CanOpenSr6CareerAttributes(display)) return;
                await Navigation.PushAsync(new Sr6CareerAttributePage(Coordinator));
            });
            _body.Add(advance);
            AddSummary();
            return;
        }

        AddSummary();
        Label unavailable = NativeTheme.Body(
            PhoneStrings.Get("RunnerCareerUnavailable", "Career editing on this phone is available for SR5 runners only."),
            NativeTheme.Danger);
        unavailable.AutomationId = "build-career-wizard-unavailable";
        _body.Add(NativeTheme.Card(unavailable));
    }

    private void AddCharacterPdfShare()
    {
        CharacterOverviewState display = Coordinator.State;
        long appearance = CaptureAppearanceGeneration();
        long render = _dossierRenderGeneration;
        bool PageCurrent() => IsCurrentAppearanceGeneration(appearance)
            && render == _dossierRenderGeneration;
        string shareAction = PhoneStrings.Get("CharacterPdfShareAction", "Share character sheet PDF");
        string retryAction = PhoneStrings.Get("CharacterPdfRetryAction", "Try sharing PDF again");
        string preparing = PhoneStrings.Get("CharacterPdfPreparing", "Preparing PDF on this device…");
        Button share = NativeTheme.PrimaryButton(shareAction);
        share.AutomationId = "character-sheet-share-pdf";
        var spinner = new ActivityIndicator { IsRunning = false, IsVisible = false,
            AutomationId = "character-sheet-pdf-progress" };
        Label status = NativeTheme.Body("", NativeTheme.Muted);
        status.AutomationId = "character-sheet-pdf-status";
        Label retention = NativeTheme.Body(PhoneStrings.Get(
            "CharacterPdfRetention", CharacterPdfSharePolicy.RetentionNotice), NativeTheme.Muted);
        retention.AutomationId = "character-sheet-pdf-retention";
        SemanticProperties.SetDescription(spinner, preparing);
        void SetStatus(string message)
        {
            status.Text = message;
            SemanticProperties.SetDescription(status, message);
            Microsoft.Maui.Accessibility.SemanticScreenReader.Default.Announce(message);
        }
        share.Clicked += async (_, _) =>
        {
            if (!PageCurrent()) return;
            // Cancellation bypasses the page gate; a repeated tap cannot enqueue a render.
            if (_pdfShareCancellation is { } pending) { pending.Cancel(); return; }
            await RunWithConditionalRefreshAsync(async () =>
            {
                if (!PageCurrent()) return false;
                var request = Coordinator.CaptureCharacterPdfShare(display);
                using var cancellation = new CancellationTokenSource();
                _pdfShareCancellation = cancellation;
                bool retry = true;
                share.Text = PhoneStrings.Get("CharacterPdfCancelAction", "Cancel PDF preparation");
                spinner.IsVisible = spinner.IsRunning = true;
                try
                {
                    SetStatus(preparing);
                    bool opened = await Coordinator.ShareCharacterPdfAsync(request, PageCurrent, cancellation.Token);
                    if (PageCurrent() && Coordinator.IsCharacterPdfShareCurrent(request))
                    {
                        retry = !opened;
                        SetStatus(opened
                            ? PhoneStrings.Get("CharacterPdfChooserOpened", "Share chooser opened.")
                            : PhoneStrings.Get("CharacterPdfChooserFailed", "The share chooser could not be opened. Return to the sheet and try again."));
                    }
                }
                catch (OperationCanceledException)
                {
                    if (PageCurrent()) SetStatus(PhoneStrings.Get(
                        "CharacterPdfCancelled", "PDF preparation cancelled. You can try again."));
                }
                catch (Exception error)
                {
                    if (PageCurrent() && Coordinator.IsCharacterPdfShareCurrent(request))
                    {
                        string message = PhoneStrings.CharacterPdfFailure(
                            CharacterPdfSharePolicy.ClassifyFailure(error).ToString());
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                        if (error is CharacterPdfShareException { PreparationRefusalProofMarker: { } proof })
                            message += " " + proof;
#endif
                        SetStatus(message);
                    }
                }
                finally
                {
                    if (ReferenceEquals(_pdfShareCancellation, cancellation)) _pdfShareCancellation = null;
                    if (PageCurrent())
                    {
                        spinner.IsVisible = spinner.IsRunning = false;
                        share.Text = retry ? retryAction : shareAction;
                    }
                }
                return false;
            });
        };
        var actions = new VerticalStackLayout { Spacing = 8 };
        actions.Add(share);
        actions.Add(retention);
        actions.Add(spinner);
        actions.Add(status);
        _body.Add(NativeTheme.Card(actions));
    }

    private void AddRouteMarker(string automationId, string label)
    {
        Label marker = NativeTheme.Eyebrow(label);
        marker.AutomationId = automationId;
        CharacterCreationFinalizationReceipt? persistedReceipt =
            _persistedReceiptDisplay is { } original
            && Coordinator.IsPersistedCreationReceiptDisplayCurrent(original)
                ? _persistedCreationReceipt : null;
        _body.Add(persistedReceipt is null
            ? marker
            : NativeAuthoritySemantics.Overlay(
                marker,
                NativeAuthoritySemantics.Digest(
                    "phone-workspace-creation-receipt-digest",
                    persistedReceipt.ReceiptDigest)));
    }

    private void RetireEmptyRosterCreate()
    {
        if (_emptyRosterCreate is { } create) create.IsEnabled = false;
        _emptyRosterCreate = null;
    }

    private bool TryCaptureEmptyRosterOwner(out OwnerContextStamp owner)
    {
        owner = default;
        var readiness = Coordinator.CaptureInitialPhoneRouteReadiness();
        var state = Coordinator.State;
        // A missing profile alone also describes an unread or foreign roster.
        // Require the completed, owner-bound local read before offering creation.
        if (readiness.Kind != PhoneInitialRouteReadinessKind.Ready
            || readiness.Owner is not { IsValid: true } current
            || readiness.WorkspaceId is not null || readiness.HasProfile
            || state.Profile is not null || state.WorkspaceId is not null
            || state.Session.OwnerContext != current
            || (state.DisplayOwnerContext is { } displayed && displayed != current)
            || state.Session.ActiveWorkspaceId is not null || state.OpenWorkspaces.Count != 0
            || state.ActiveDialog is not null || state.IsBusy || Coordinator.IsBusy)
            return false;
        owner = current;
        return true;
    }

    private void AddEmptyRosterCreate()
    {
        if (!TryCaptureEmptyRosterOwner(out var owner)) return;
        long appearance = CaptureAppearanceGeneration();
        long render = _dossierRenderGeneration;
        Button create = NativeTheme.SecondaryButton(PhoneStrings.Get("NewRunner", "New runner"));
        create.AutomationId = "build-new-runner";
        create.IsEnabled = !IsPageActionRunning;
        _emptyRosterCreate = create;
        bool Current() => ReferenceEquals(_emptyRosterCreate, create)
            && render == _dossierRenderGeneration && IsCurrentAppearanceGeneration(appearance)
            && TryCaptureEmptyRosterOwner(out var current) && current == owner;
        create.Clicked += async (_, _) =>
        {
            if (!Current()) return;
            await RunAsync(async () =>
            {
                if (!Current()) return;
                // Reuse Home's canonical dialog and its owner/edition admission.
                await Coordinator.CreateRunnerAsync();
            });
        };
        _body.Add(create);
    }

    private void ResetScrollForCurrentAppearance()
    {
        if (!_resetScrollOnNextRefresh)
            return;

        _resetScrollOnNextRefresh = false;
        long appearance = CaptureAppearanceGeneration();
        Dispatcher.Dispatch(async () =>
        {
            await Task.Yield();
            if (!IsCurrentAppearanceGeneration(appearance))
                return;
            await _bodyScroll.ScrollToAsync(0, 0, animated: false);
        });
    }

    private void AddRetainedOriginBookRoute()
    {
        var original = Coordinator.State;
        if (!Coordinator.CanReadRetainedOriginBook(original)) return;
        long appearance = CaptureAppearanceGeneration();
        long render = _dossierRenderGeneration;
        var copy = AndroidSurfaceStrings.Resolve(CultureInfo.CurrentUICulture.Name);
        var open = NativeTheme.SecondaryButton(copy["Origin.ReadBook"]);
        open.AutomationId = "build-retained-origin-book";
        open.Clicked += async (_, _) => await RunAsync(async () =>
        {
            if (render != _dossierRenderGeneration || !IsCurrentAppearanceGeneration(appearance)
                || !Coordinator.CanReadRetainedOriginBook(original)) return;
            // Direct read-only route: do not revive the deferred generic editors.
            await Navigation.PushAsync(new RetainedOriginBookPage(Coordinator));
        });
        _body.Add(open);
    }

    private void AddSr5CareerWizardRoute()
    {
        VerticalStackLayout card = new() { Spacing = 8 };
        card.Add(NativeTheme.Eyebrow(WizardStrings.Get("Career.Eyebrow", "Shadowrun Fifth Edition")));
        card.Add(NativeTheme.Title(WizardStrings.Get("Career.Heading", "Career"), 23));
        card.Add(NativeTheme.Body(
            WizardStrings.Get("Career.Introduction", "Develop your runner and prepare for the next run."),
            NativeTheme.Muted));
        card.Add(NativeTheme.NavigationRow(
            WizardStrings.Get("Career.Open", "Open Career"),
            WizardStrings.Get(
                "CurrentPhoneWizard.CareerHubDetail",
                "Choose your next action. Experimental features are marked."),
            () => Navigation.PushAsync(new Sr5CareerWizardPage(Coordinator)),
            automationId: "build-sr5-career-wizard"));
        card.Add(NativeTheme.NavigationRow(
            WizardStrings.Get("Career.ChangeQuality", "Change a quality"),
            CurrentPhoneWizardScope.MarkExperimental(
                WizardStrings.Get("Career.ChangeQualityDetail", "Review a quality change and its Karma cost.")),
            () => RunAsync(OpenSr5CareerQualityWizardAsync),
            automationId: "build-career-quality"));
        card.Add(NativeTheme.NavigationRow(
            WizardStrings.Get("Career.AdvanceGroup", "Advance a skill group"),
            CurrentPhoneWizardScope.MarkExperimental(
                WizardStrings.Get("Career.AdvanceGroupDetail", "Improve a skill group and check the Karma cost.")),
            () => RunAsync(OpenSr5CareerSkillGroupWizardAsync),
            automationId: "build-career-skill-group"));
        card.Add(NativeTheme.NavigationRow(
            WizardStrings.Get("Career.AddSpecialization", "Add a specialization"),
            CurrentPhoneWizardScope.MarkExperimental(
                WizardStrings.Get("Career.AddSpecializationDetail", "Choose a skill and a field to specialize in.")),
            () => RunAsync(OpenSr5CareerSpecializationWizardAsync),
            automationId: "build-career-specialization"));
        card.Add(NativeTheme.NavigationRow(
            Sr5CareerFlowStrings.Text("Cyberware purchase"),
            CurrentPhoneWizardScope.MarkExperimental(
                WizardStrings.Get("Career.ImplantDetail", "Choose an implant and review its price and effects.")),
            () => Navigation.PushAsync(new Sr5CareerCommerceHubPage(Coordinator)),
            automationId: "build-career-commerce"));
        card.Add(NativeTheme.NavigationRow(
            Sr5CareerFlowStrings.Text("Vehicle and drone workshop"),
            CurrentPhoneWizardScope.MarkExperimental(
                WizardStrings.Get("Career.VehicleDetail", "Choose a vehicle or drone, then review upgrades and costs.")),
            () => Navigation.PushAsync(new Sr5CareerVehicleWorkshopPage(Coordinator)),
            automationId: "build-career-vehicle-workshop"));
        Border route = NativeTheme.Card(card);
        route.AutomationId = Sr5CareerWizardRoutes.Hub;
        _body.Add(route);
    }

    private async Task OpenSr5CareerQualityWizardAsync()
    {
        RunnerSessionSr5CareerQualityPresenter quality = new(Coordinator);
        Sr5CareerQualityCoordinator authority = new(quality, quality);
        CareerQualityEditorState? editor;
        try
        {
            editor = await authority.PrepareAsync();
        }
        catch (InvalidOperationException)
        {
            // Missing or invalid quality authority is a denied entry. The
            // presenter throws for a missing snapshot instead of returning null.
            editor = null;
        }
        if (editor is not null)
        {
            await Navigation.PushAsync(new Sr5CareerQualityWizardPage(Coordinator, editor));
        }
        else
        {
            await DisplayAlertAsync(
                PhoneStrings.Get("CreationQualitiesUnavailableTitle", "Qualities unavailable"),
                PhoneStrings.Get("CreationQualitiesUnavailable", "Your runner's qualities could not be loaded safely. Nothing was changed. Reopen the runner and try again."),
                "OK");
        }
    }

    private async Task OpenSr5CareerSkillGroupWizardAsync()
    {
        Sr5CareerSkillGroupCoordinator authority = new(
            new RunnerSessionSr5CareerSkillGroupPresenter(Coordinator),
            new PreferencesSr5CareerCheckpointOwnerAuthority());
        CareerSkillGroupAdvanceEditorState? editor = await authority.PrepareAsync();
        if (editor is not null)
        {
            await Navigation.PushAsync(new Sr5CareerSkillGroupWizardPage(Coordinator, editor));
        }
    }

    private async Task OpenSr5CareerSpecializationWizardAsync()
    {
        Sr5CareerSpecializationCoordinator authority = new(
            new RunnerSessionSr5CareerSpecializationPresenter(Coordinator),
            new PreferencesSr5CareerCheckpointOwnerAuthority());
        CareerSkillSpecializationEditorState? editor = await authority.PrepareAsync();
        if (editor is not null)
        {
            await Navigation.PushAsync(new Sr5CareerSpecializationWizardPage(Coordinator, editor));
        }
    }

    private void AddFeedback()
    {
        if (Coordinator.ToolbarSaveMessage is { } saveMessage)
        {
            _body.Add(NativeTheme.Body(saveMessage, NativeTheme.Muted));
            if (Coordinator.CanCheckToolbarSave)
            {
                var check = NativeTheme.SecondaryButton(PhoneStrings.Get("CheckLocalSave", "Check local save"));
                check.AutomationId = "runner-toolbar-check-local-save";
                var original = Coordinator.State;
                long appearance = CaptureAppearanceGeneration();
                check.Clicked += async (_, _) =>
                {
                    if (IsCurrentAppearanceGeneration(appearance))
                        await RunAsync(() => Coordinator.CheckToolbarSaveAsync(original));
                };
                _body.Add(check);
            }
            // A completed Save notice must not hide an unrelated later error.
            if (Coordinator.HasToolbarSaveIssue
                || string.IsNullOrWhiteSpace(Coordinator.State.Error ?? Coordinator.Surface.Error)) return;
        }
        if (!string.IsNullOrWhiteSpace(Coordinator.State.Error ?? Coordinator.Surface.Error))
        {
            string message = Coordinator.State.Profile?.Created != true
                ? CreationFlowStrings.Get("Dashboard.Unavailable",
                    "Your creation choices could not be loaded. Reopen this runner to try again.")
                : Coordinator.State.Error ?? Coordinator.Surface.Error!;
            _body.Add(NativeTheme.Body(message, NativeTheme.Danger));
        }
        else if (!string.IsNullOrWhiteSpace(Coordinator.Notice)
            && !PhoneStrings.IsRedundantRosterNotice(Coordinator.Notice, Coordinator.State.OpenWorkspaces.Count))
        {
            _body.Add(NativeTheme.Body(ReadableNotice!, NativeTheme.Muted));
        }
    }

    private void AddCreationWizardDashboard()
    {
        CharacterCreationWizardSnapshot? snapshot = Coordinator.State.CreationWizard;
        VerticalStackLayout header = new()
        {
            AutomationId = "creation-wizard-dashboard",
            Spacing = 8
        };
        // The selected runner is already named by the picker. Keep it inside
        // the measured dashboard header so route readiness retains a real,
        // visible native anchor rather than an empty or hidden placeholder.
        if (!AddWorkspacePicker(header))
            header.Add(NativeTheme.Title(
                PhoneStrings.RunnerName(Coordinator.State.Profile?.Name, Coordinator.State.Profile?.Alias)));
        long appearanceGeneration = _creationDashboardAppearanceGeneration;
        if (snapshot is not null)
        {
            header.Loaded += (_, _) => ScheduleCreationDashboardRouteReady(
                header,
                snapshot,
                appearanceGeneration);
        }
        _body.Add(header);
        if (snapshot is not null)
        {
            ScheduleCreationDashboardRouteReady(
                header,
                snapshot,
                appearanceGeneration);
        }

        if (snapshot is null)
        {
            Label unavailable = NativeTheme.Body(
                CreationFlowStrings.Get("Dashboard.Unavailable", "Your creation choices could not be loaded. Reopen this runner to try again."),
                NativeTheme.Danger);
            unavailable.AutomationId = "creation-wizard-snapshot-unavailable";
            _body.Add(NativeTheme.Card(unavailable));
            return;
        }

        Label binding = NativeTheme.Body(
            $"Revision {snapshot.WorkspaceRevision} · snapshot {ShortDigest(snapshot.SnapshotDigest)}",
            NativeTheme.Muted);
        binding.AutomationId = "creation-wizard-binding";
        var diagnosticValues = new VerticalStackLayout { Spacing = 6, Children = { binding } };
        var diagnostics = NativeTheme.TechnicalDetails(diagnosticValues, "creation-wizard-details");
        foreach (string code in snapshot.Steps.SelectMany(step => step.Blockers)
                     .Concat(snapshot.CompletionBlockers).Distinct(StringComparer.Ordinal))
            diagnosticValues.Add(NativeTheme.Body(code, NativeTheme.Muted));

        if (snapshot.RulesetId == "sr5" && snapshot.BuildMethod == CharacterCreationBuildMethods.Karma)
        {
            CancelCreationProjectionQueues();
            _creationProjection = null;
            AddKarmaCreationDashboard(snapshot);
            AddCreationCompletionEntry();
            _body.Add(diagnostics);
            return;
        }

        if (snapshot.RulesetId == "sr5" && snapshot.BuildMethod == CharacterCreationBuildMethods.LifeModules)
        {
            // Life Modules has its own cumulative completion authority. Generic
            // Priority ledgers and finalization placeholders do not describe it.
            // Leave that snapshot unchanged; the destination still revalidates Core.
            CancelCreationProjectionQueues();
            _creationProjection = null;
            AddLifeModuleCreationDashboard();
            AddCreationCompletionEntry();
            _body.Add(diagnostics);
            return;
        }

        CharacterCreationWizardStageState? lifeModuleStage = snapshot.Steps.FirstOrDefault(candidate =>
            string.Equals(
                candidate.StepId,
                CharacterCreationWizardStepIds.LifeModules,
                StringComparison.Ordinal));
        if (string.Equals(snapshot.BuildMethod, CharacterCreationBuildMethods.LifeModules, StringComparison.Ordinal)
            && (lifeModuleStage is null
                || !lifeModuleStage.IsAvailable
                || lifeModuleStage.Blockers.Count > 0))
        {
            Label blocked = NativeTheme.Body(
                "Life Modules are blocked by the current authoritative projection. Chummer will not substitute or claim "
                + "the Karma workflow. "
                + (lifeModuleStage?.Blockers.FirstOrDefault() ?? "No typed Life Module authority is available."),
                NativeTheme.Danger);
            blocked.AutomationId = "creation-wizard-life-modules-blocked";
            _body.Add(NativeTheme.Card(blocked));
        }

        CreationDashboardAuthorityProjection? projection = ResolveCreationProjection(snapshot);
        bool retryLoading = IsCreationRetryCurrent();
        if (retryLoading)
        {
            var loading = NativeTheme.Body(CreationRetryLoadingText(), NativeTheme.Muted);
            loading.AutomationId = "creation-dashboard-retry-status";
            SemanticProperties.SetDescription(loading, loading.Text);
            var feedback = new VerticalStackLayout { Spacing = 8 };
            feedback.Add(new ActivityIndicator
                { IsRunning = true, AutomationId = "creation-dashboard-retry-busy" });
            feedback.Add(loading);
            _body.Add(NativeTheme.Card(feedback));
        }
        foreach (string? code in new[] { projection?.PrerequisiteFailureReason, projection?.AttributesFailureReason,
                     projection?.SkillsFailureReason, projection?.ContactsFailureReason, projection?.ResourcesFailureReason }
                 .Concat(projection?.Prerequisite?.Blockers ?? [])
                 .Concat(projection?.Prerequisite?.Value?.Blockers ?? [])
                 .Concat(projection?.Attributes?.Blockers ?? [])
                 .Concat(projection?.Attributes?.Value?.Blockers ?? [])
                 .Concat(projection?.Skills?.Blockers ?? [])
                 .Concat(projection?.Skills?.Value?.Blockers ?? [])
                 .Concat(projection?.Contacts?.Blockers ?? [])
                 .Concat(projection?.Resources?.Blockers ?? [])
                 .Concat(projection?.Resources?.State?.Blockers ?? [])
                 .Concat(projection?.Resources?.State?.Budget.Blockers ?? [])
                 .Where(code => !string.IsNullOrWhiteSpace(code)).Distinct(StringComparer.Ordinal))
            diagnosticValues.Add(NativeTheme.Body(code!, NativeTheme.Muted));
        PrepareCreationFinalizationProjection(snapshot, projection);
        CharacterCreationFoundationResult<CharacterCreationPrerequisiteState>? prerequisite =
            projection?.Prerequisite;
        CharacterCreationFoundationResult<CharacterCreationAttributesState>? attributes =
            projection?.Attributes;
        CharacterCreationFoundationResult<CharacterCreationSkillsState>? skills =
            projection?.Skills;
        CharacterCreationContactsInteractionLoadResult? creationContacts =
            projection?.Contacts;
        CharacterCreationResourcesInteractionLoadResult? creationResources =
            projection?.Resources;
        var methodRoute = AddCreationMethodRoute(snapshot, projection, prerequisite);
        foreach (string code in methodRoute.Blockers)
            diagnosticValues.Add(NativeTheme.Body(code, NativeTheme.Muted));
        if (projection is null
            || projection.Progress.Prerequisite == CreationDashboardAuthorityPhaseState.Loading)
        {
            Label loading = NativeTheme.Body(
                CreationFlowStrings.Get("Dashboard.Loading", "Loading your creation choices…"),
                NativeTheme.Muted);
            loading.AutomationId = "creation-dashboard-authority-loading";
            if (!retryLoading) _body.Add(NativeTheme.Card(loading));
            AddCreationCompletionEntry();
            _body.Add(diagnostics);
            return;
        }
        // Local to this render: no authority survives a changed revision, owner,
        // asynchronous phase completion, or route departure through this object.
        var readiness = new CreationDashboardRenderReadiness(
            () => HasAuthoritativeAttributes(attributes), () => HasAuthoritativeSkills(skills),
            HasAuthoritativeQualities, HasAuthoritativeMagicResonance,
            () => HasAuthoritativeCreationContacts(creationContacts),
            () => HasAuthoritativeResources(creationResources));
        bool completedStageNeedsReload = snapshot.Steps.Any(stage =>
            (stage.StepId == CharacterCreationWizardStepIds.Attributes
                ? projection.Progress.Attributes != CreationDashboardAuthorityPhaseState.Loading
                : projection.Progress.Skills != CreationDashboardAuthorityPhaseState.Loading)
            && BuildPageUiProjection.CompletedCreationStageNeedsReload(stage,
                stage.StepId == CharacterCreationWizardStepIds.Attributes ? readiness.Attributes : readiness.Skills));
        if (projection.HasFailure || completedStageNeedsReload)
        {
            VerticalStackLayout failure = new() { Spacing = 8 };
            Label failed = NativeTheme.Body(
                completedStageNeedsReload && !projection.HasFailure
                    ? CreationFlowStrings.DashboardBlocker("creation-authority-refresh-required")
                    : projection.Progress.Prerequisite == CreationDashboardAuthorityPhaseState.Failed
                    ? CreationFlowStrings.Get("Dashboard.LoadFailed", "Some choices could not be loaded. Try loading them again or reopen this runner.")
                    : CreationFlowStrings.Get("Dashboard.PartialFailed", "Some steps could not be loaded. You can use the ready steps or try loading the others again."),
                NativeTheme.Danger);
            failed.AutomationId = projection.Progress.Prerequisite == CreationDashboardAuthorityPhaseState.Failed
                ? "creation-dashboard-authority-failed"
                : "creation-dashboard-authority-partial-failed";
            failure.Add(failed);
            string fixDetail = WizardStrings.Get("Creation.Dashboard.FixItDetail",
                "Reload choices. Your saved choices stay as they are.");
            failure.Add(NativeTheme.Body(fixDetail, NativeTheme.Muted));
            Button retry = NativeTheme.SecondaryButton(WizardStrings.Get("Creation.Dashboard.FixIt", "Fix it"));
            SemanticProperties.SetDescription(retry, fixDetail);
            retry.AutomationId = "creation-dashboard-authority-retry";
            retry.IsEnabled = BuildPageUiProjection.CanReloadCreationAuthority(Coordinator.State,
                Coordinator.IsCreationFinalizationDisplayCurrent(Coordinator.State),
                projection.Progress.HasLoading, _creationRetryLifetime is not null);
            var retryBusy = new ActivityIndicator
            {
                IsRunning = false, IsVisible = false,
                AutomationId = "creation-dashboard-retry-starting"
            };
            long retryRender = _dossierRenderGeneration;
            long retryAppearance = CaptureAppearanceGeneration();
            var retryDisplay = Coordinator.State;
            if (!Coordinator.IsCreationFinalizationDisplayCurrent(retryDisplay))
            {
                retry.IsEnabled = false;
                failed.Text = CreationFlowStrings.Get("Dashboard.Unavailable",
                    "Your creation choices could not be loaded. Reopen this runner to try again.");
            }
            retry.Clicked += async (_, _) =>
            {
                if (!BuildPageUiProjection.CanReloadCreationAuthority(Coordinator.State,
                        Coordinator.IsCreationFinalizationDisplayCurrent(retryDisplay),
                        _creationProjection?.Progress.HasLoading == true, _creationRetryLifetime is not null)
                    || retryRender != _dossierRenderGeneration
                    || !IsCurrentAppearanceGeneration(retryAppearance)
                    || !IsCurrentCreationDashboardPage())
                    return;
                if (!Coordinator.IsCreationFinalizationDisplayCurrent(retryDisplay))
                {
                    retry.IsEnabled = false;
                    failed.Text = CreationFlowStrings.Get("Dashboard.Unavailable",
                        "Your creation choices could not be loaded. Reopen this runner to try again.");
                    return;
                }
                if (!_creationNavigationRefreshLease.TryPrepareExplicitRefresh()) return;
                await RetryCreationProjectionAsync(retry, failed, retryBusy, retryDisplay, retryAppearance);
            };
            failure.Add(retryBusy);
            failure.Add(retry);
            _body.Add(NativeTheme.Card(failure));
        }
        if (projection.Progress.HasLoading)
        {
            Label loading = NativeTheme.Body(
                WizardStrings.Format(
                    "Creation.Dashboard.PartialLoading",
                    "Loading choices ({0} left). You can open any available step.",
                    projection.Progress.LoadingCount),
                NativeTheme.Muted);
            loading.AutomationId = "creation-dashboard-authority-partial-loading";
            SemanticProperties.SetDescription(loading, loading.Text);
            var feedback = new VerticalStackLayout { Spacing = 8 };
            _partialProjectionSpinner = NativeTheme.LoadingIndicator("creation-dashboard-authority-partial-busy", loading.Text);
            _partialProjectionStatus = loading;
            feedback.Add(_partialProjectionSpinner);
            feedback.Add(loading);
            _body.Add(NativeTheme.Card(feedback));
        }
        var budgetRoutes = AddWizardStages(
            snapshot,
            projection,
            prerequisite,
            attributes,
            skills,
            creationContacts,
            creationResources, readiness);
        AddBudgetRibbon(snapshot, attributes, skills, readiness, budgetRoutes, projection);
        // Keep ordinary actions ahead of asynchronous guidance. Finalization
        // can finish while a stage is being tapped; adding Continue above that
        // stage would move its target between the user's observation and tap.
        AddLegalNextSteps(snapshot, readiness, budgetRoutes, methodRoute);
        var shownCompletionWarnings = new HashSet<string>(StringComparer.Ordinal);
        AddFinalizationReviewAction(shownCompletionWarnings);
        AddCreationCompletionEntry();
        AddCompletionBlockers(snapshot, shownCompletionWarnings);
        _body.Add(diagnostics);
    }

    private void AddKarmaCreationDashboard(CharacterCreationWizardSnapshot snapshot)
    {
        var session = _karmaDashboardSession;
        var quote = session is { QuoteCurrent: true } ? session.Quote : null;
        var budget = quote?.KarmaBudget;
        bool exact = budget is { IsExact: true };
        var values = NativeTheme.Body(exact
            ? CreationKarmaCopy.Budget(budget!.Used, budget.Total, budget.Remaining)
            : session is { Ready: true, Selection: null } ? CreationKarmaCopy.ChooseStepFirst(CreationKarmaCopy.Metatype) : CreationKarmaCopy.Stale,
            exact || session is { Ready: true, Selection: null } ? NativeTheme.Text : NativeTheme.Danger);
        values.AutomationId = "creation-karma-dashboard-budget";
        _body.Add(NativeTheme.Card(values));
        _body.Add(NativeTheme.Body(CreationKarmaCopy.Scope, NativeTheme.Muted));

        long render = _dossierRenderGeneration;
        long appearance = CaptureAppearanceGeneration();
        bool canOpen = session is { FrameCurrent: true };
        bool Current() => canOpen && render == _dossierRenderGeneration && IsCurrentAppearanceGeneration(appearance)
            && ReferenceEquals(session, _karmaDashboardSession) && session!.FrameCurrent;
        _body.Add(CreationNavigationRow(CreationKarmaCopy.Title, CreationKarmaCopy.Review,
            async () =>
            {
                if (!Current()) return;
                // Opening remains available after a failed read, but the child
                // creates its own fresh Core authority before enabling edits.
                await Navigation.PushAsync(new CreationKarmaPage(Coordinator));
            }, canOpen, "creation-stage-method"));
    }

    private void AddLifeModuleCreationDashboard()
    {
        var displayed = Coordinator.State;
        bool current = Coordinator.IsLifeModuleDashboardCurrent(displayed);
        var foundation = current ? displayed.CreationFoundation : null;
        bool finished = foundation?.PendingDraft?.ModuleSelectionFinished == true;
        var budget = foundation?.LifeModuleBudget;

        var story = _lifeStoryLoad is { SeedDigest: not null } retained && Coordinator.IsOriginStoryReadinessCurrent(retained)
            ? retained : null;
        bool storyRead = story?.HasReadCurrentStory == true;
        bool openingNotStarted = _lifeStoryLoad is { OpeningNotStarted: true } loaded
            && Coordinator.IsOriginStoryReadinessCurrent(loaded);
        var copy = AndroidSurfaceStrings.Resolve();
        // Only Core's exact missing-ledger result means a new story. A failed
        // read must not invent either opening decisions or completed chapters.
        string guidance = !current ? copy["Origin.BookUnavailable"]
            : openingNotStarted || story is { OpeningSetupComplete: false } ? copy["Origin.OpeningSetupRequired"]
            : story is null ? copy["Origin.BookUnavailable"]
            : storyRead ? finished
                ? CreationAllocationStrings.Get("LifeDashboard.FinishHelp", "Module selection is saved. Review cumulative grants and additional allocations in the Life Modules wizard before confirming Career entry.")
                : CreationAllocationStrings.Get("LifeDashboard.StoryHelp", "Continue your background one decision at a time. These costs cover confirmed modules and metatype only; additional allocations and Career entry still require final review.")
            : story.HasUnacknowledgedChapter
                ? copy["Origin.MechanicsAfterReading"]
            : story.ReadingEdition is { HasExportableChapters: true }
                ? copy["Origin.ReaderNextChapterPending"] : copy["Origin.ReaderFullTextPending"];
        var card = new VerticalStackLayout { Spacing = 8 };
        card.Add(NativeTheme.Eyebrow(CreationAllocationStrings.Get("LifeDashboard.BudgetTitle", "Confirmed module budget")));
        bool exact = budget is { BudgetId: CharacterCreationBudgetIds.LifeModules, IsExact: true, Blockers.Count: 0 };
        var values = NativeTheme.Body(exact
            ? CreationAllocationStrings.Format("LifeDashboard.Budget",
                "Confirmed modules and metatype: {0} / {1} Karma · remaining before final allocations: {2}",
                budget!.Used, budget.Total, budget.Remaining)
            : CreationAllocationStrings.Get("LifeDashboard.Unavailable", "Reopen your runner to load Life Modules."),
            exact ? NativeTheme.Muted : NativeTheme.Danger);
        values.AutomationId = "creation-life-module-budget-values";
        card.Add(values);
        foreach (string blocker in (foundation?.AuthorityBlockers ?? []).Concat(budget?.Blockers ?? []).Distinct(StringComparer.Ordinal))
            card.Add(NativeTheme.Body(blocker, NativeTheme.Danger));
        var budgetCard = NativeTheme.Card(card);
        budgetCard.AutomationId = "creation-life-module-budget";
        if (storyRead) _body.Add(budgetCard);

        bool canOpen = current && Coordinator.CanOpenSr5LifeModuleOrigin()
            && (!finished || Coordinator.CanOpenLifeModuleCompletion());
        long render = _dossierRenderGeneration;
        long appearance = CaptureAppearanceGeneration();
        // Keep the next-step explanation inside its tappable row rather than
        // repeating the same paragraph above it. The exact authority is unchanged.
        _body.Add(CreationNavigationRow(
            finished ? CreationAllocationStrings.Get("LifeDashboard.Complete", "Complete your runner")
                : openingNotStarted || story is { OpeningSetupComplete: false }
                    ? CreationAllocationStrings.Get("LifeDashboard.Start", "Start your story")
                    : CreationAllocationStrings.Get("LifeDashboard.Continue", "Continue your story"),
            CurrentPhoneWizardScope.MarkExperimental(guidance),
            async () =>
            {
                if (!canOpen || render != _dossierRenderGeneration || !IsCurrentAppearanceGeneration(appearance)
                    || !Coordinator.IsLifeModuleDashboardCurrent(displayed)) return;
                await OpenSr5LifeModuleOriginAsync();
            }, canOpen, "creation-life-module-continue"));
    }

    private void ScheduleCreationDashboardRouteReady(
        VisualElement header,
        CharacterCreationWizardSnapshot capturedSnapshot,
        long appearanceGeneration)
    {
        CancellationTokenSource? lifetime = _creationDashboardRouteReadyLifetime;
        if (lifetime is null)
            return;

        TrackPageWork(EmitCreationDashboardRouteReadyAsync(
            header,
            capturedSnapshot,
            appearanceGeneration,
            lifetime.Token));
    }

    private async Task EmitCreationDashboardRouteReadyAsync(
        VisualElement header,
        CharacterCreationWizardSnapshot capturedSnapshot,
        long appearanceGeneration,
        CancellationToken cancellationToken)
    {
        try
        {
            long waitStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            await Task.Delay(CreationDashboardRouteReadySettleDelay, cancellationToken);
            while (System.Diagnostics.Stopwatch.GetElapsedTime(waitStarted)
                   < CreationDashboardRouteReadyMaximumWait)
            {
                bool terminal = false;
                bool emitted = false;
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    if (cancellationToken.IsCancellationRequested
                        || appearanceGeneration != _creationDashboardAppearanceGeneration
                        || _creationDashboardRouteReadyEmittedGeneration == appearanceGeneration
                        || !_body.Children.Contains(header)
                        || Coordinator.State.CreationWizard is not { } currentSnapshot
                        || !string.Equals(
                            currentSnapshot.SnapshotDigest,
                            capturedSnapshot.SnapshotDigest,
                            StringComparison.Ordinal))
                    {
                        terminal = true;
                        return;
                    }

                    if (header.Handler is null
                        || !header.IsVisible
                        || header.Width <= 0
                        || header.Height <= 0
                        || !ReferenceEquals(Shell.Current?.CurrentPage, this))
                    {
                        return;
                    }

                    CreationDashboardRouteReadyMarker? marker =
                        BuildPageUiProjection.CreationDashboardRouteReady(
                            Coordinator.State,
                            currentSnapshot,
                            _creationProjection);
                    if (marker is null)
                        return;

                    _creationDashboardRouteReadyEmittedGeneration = appearanceGeneration;
                    string payload = JsonSerializer.Serialize(
                        marker,
                        CreationDashboardRouteReadyJson);
#if ANDROID
                    global::Android.Util.Log.Info(
                        CreationDashboardRouteReadyLogTag,
                        CreationDashboardRouteReadyLogPrefix + payload);
#else
                    Console.WriteLine(CreationDashboardRouteReadyLogPrefix + payload);
#endif
                    emitted = true;
                });
                if (terminal || emitted)
                    return;

                TimeSpan remaining = CreationDashboardRouteReadyMaximumWait
                                     - System.Diagnostics.Stopwatch.GetElapsedTime(waitStarted);
                if (remaining <= TimeSpan.Zero)
                    return;
                await Task.Delay(
                    remaining < CreationDashboardRouteReadyPollDelay
                        ? remaining
                        : CreationDashboardRouteReadyPollDelay,
                    cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The page left or a newer appearance superseded this layout marker.
        }
        catch (Exception error)
        {
            // This proof-only marker must never destabilize the runner UI. Its
            // absence keeps the hosted journey fail-closed.
#if ANDROID
            global::Android.Util.Log.Warn(
                CreationDashboardRouteReadyLogTag,
                $"Creation dashboard route-ready marker suppressed: {error.GetType().Name}");
#else
            Console.Error.WriteLine(
                $"Creation dashboard route-ready marker suppressed: {error.GetType().Name}");
#endif
        }
    }

    private CreationBudgetRoute AddCreationMethodRoute(
        CharacterCreationWizardSnapshot snapshot,
        CreationDashboardAuthorityProjection? projection,
        CharacterCreationFoundationResult<CharacterCreationPrerequisiteState>? prerequisite)
    {
        bool prerequisiteMethod = snapshot.BuildMethod is (CharacterCreationBuildMethods.Priority
            or CharacterCreationBuildMethods.SumToTen);
        bool lifeModuleMethod = string.Equals(
            snapshot.BuildMethod,
            CharacterCreationBuildMethods.LifeModules,
            StringComparison.Ordinal);
        bool canOpenPrerequisite = prerequisiteMethod
                                   && HasAuthoritativePrerequisiteOptions(prerequisite);
        bool canOpenLifeModule = lifeModuleMethod && Coordinator.CanOpenSr5LifeModuleOrigin();
        bool canOpenKarma = snapshot.BuildMethod == CharacterCreationBuildMethods.Karma
            && Coordinator.CanOpenCreationKarma();
        bool canOpen = canOpenPrerequisite || canOpenLifeModule || canOpenKarma;
        Func<Task> selected = canOpenPrerequisite
            ? () => OpenCreationPrerequisiteAsync(prerequisite!.Value!)
            : canOpenLifeModule
                ? OpenSr5LifeModuleOriginAsync
                : canOpenKarma
                    ? () => Navigation.PushAsync(new CreationKarmaPage(Coordinator))
                    : static () => Task.CompletedTask;

        string blocker = prerequisiteMethod
                    ? (ProjectionStageBlocker(
                             projection,
                             prerequisiteStage: true,
                             attributeStage: false,
                             skillStage: false,
                             contactsStage: false,
                             resourcesStage: false)
                         ?? prerequisite?.Blockers.FirstOrDefault()
                         ?? prerequisite?.Value?.Blockers.FirstOrDefault()
                         ?? "creation-prerequisite-authority-unavailable")
                    : lifeModuleMethod
                        ? snapshot.Steps.FirstOrDefault(candidate => string.Equals(
                                candidate.StepId,
                                CharacterCreationWizardStepIds.LifeModules,
                                StringComparison.Ordinal))?.Blockers.FirstOrDefault()
                          ?? "sr5-life-module-origin-authority-unavailable"
                        : "creation-build-method-editor-unavailable";
        string method = BuildPageUiProjection.MethodLabel(snapshot.BuildMethod);
        // Describe this destination, not the unrelated currently active step.
        string detail = canOpen ? PhoneStrings.Get("CreationMethodDetail", "Priority ranks, metatype and talent")
            : CreationFlowStrings.DashboardBlocker(blocker);
        if (canOpen && !CurrentPhoneWizardScope.CoversCreationMethod(snapshot.BuildMethod))
            detail = CurrentPhoneWizardScope.MarkExperimental(detail);
        bool methodLocked = !canOpen && blocker == "creation-prerequisite-dependent-attributes-draft-exists";
        string title = methodLocked
            ? CreationFlowStrings.Format("Dashboard.MethodReadOnlyTitle", "Build method · {0} · read-only", method)
            : PhoneStrings.Format("CreationMethodTitle", "Build method · {0}", method);
        _body.Add(CreationNavigationRow(
            title,
            detail,
            selected,
            enabled: canOpen,
            automationId: "creation-stage-method",
            missingRequired: IsMissingRequiredCreationChoice(CharacterCreationWizardStepIds.Method)));
        return new(title, detail, canOpen, selected, canOpen ? [] : [blocker]);
    }

    // Typed dashboard projections redraw independently. Share one signed read
    // for this appearance, never across navigation, unlink or an owner switch.
    private NativeAccountAiPreferenceSession? _starterAccount;
    private Task? _starterRead;
    private long _starterSelection;
    private Task<RunnerSessionCoordinator.CompletionAiCustodyState>? _starterCustody;

    private void OnAccountAiPreferenceChanged(NativeAccountAiPreferenceSession source)
    {
        if (_starterAccount is null || ReferenceEquals(source, _starterAccount)) return;
        // Revoke the old click delegate before rebuilding the dashboard.
        ForgetStarterAccount();
        Refresh();
    }

    private void ForgetStarterAccount()
    {
        _starterAccount = null;
        _starterRead = null;
        _starterCustody = null;
    }

    private async Task ReadStarterAccountAsync(
        NativeAccountAiPreferenceSession session, CancellationToken token)
    {
        try
        {
            using var read = await Coordinator.EnterLinkedAccountReadAsync(token);
            await session.ReadAsync(token);
        }
        // A newly created session has no preference until a signed read succeeds.
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or HttpRequestException or UnauthorizedAccessException
            or InvalidOperationException or TimeoutException) { }
    }

    private void AddCreationCompletionEntry()
    {
        // Linking can finish before the selected runner belongs to that account.
        // Match the completion page's recovery scope before reading preferences.
        var displayed = Coordinator.State;
        if (!Coordinator.Account.IsLinked || _creationDashboardRouteReadyLifetime is not { } lifetime
            || !Coordinator.IsCreationCompletionRecoveryOwnerCurrent(displayed))
        {
            ForgetStarterAccount();
            return;
        }
        if (Coordinator.TryGetPendingCreationCompletion(out _, out _, out _)) return;
        var token = lifetime.Token;
        long generation = _dossierRenderGeneration;
        long selection = Coordinator.SaveFeedbackContext.Selection;
        if (_starterSelection != selection || _starterAccount is not { IsCurrent: true })
        {
            ForgetStarterAccount();
            _starterSelection = selection;
            _starterAccount = Coordinator.CreateAiPreferenceSession(() => !token.IsCancellationRequested
                && Coordinator.SaveFeedbackContext.Selection == selection);
        }
        var session = _starterAccount;
        var slot = new VerticalStackLayout { Spacing = 6 };
        _body.Add(slot);
        bool Current() => !token.IsCancellationRequested && generation == _dossierRenderGeneration
            && Coordinator.SaveFeedbackContext.Selection == selection
            && ReferenceEquals(session, _starterAccount) && Coordinator.Account.IsLinked
            && !Coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
            && Coordinator.IsCreationCompletionRecoveryOwnerCurrent(displayed);
        bool CanOpen() => Current() && IsCurrentCreationDashboardPage()
            && Coordinator.IsCreationFinalizationDisplayCurrent(displayed);

        TrackPageWork(RenderEntryAsync());

        async Task RenderEntryAsync()
        {
            if (session is not null)
            {
                _starterRead ??= ReadStarterAccountAsync(session, token);
                if (!_starterRead.IsCompleted && !Coordinator.IsAccountAiDisabled)
                {
                    var loading = NativeTheme.Body(CreationCompletionPage.Copy("Ai.Checking", "Checking whether AI is enabled…"), NativeTheme.Muted);
                    loading.AutomationId = "creation-completion-checking-account";
                    slot.Add(loading);
                }
                await _starterRead;
            }
            if (!Current()) return;
            slot.Clear();
            if (session?.Preference is { Enabled: true } && !Coordinator.IsAccountAiDisabled)
            {
                bool supported = CreationCompletionPage.Supports(displayed);
                slot.Add(CreationNavigationRow(
                    CreationCompletionPage.Copy("Title", "Starter suggestions"),
                    supported ? CreationCompletionPage.Copy("Entry", "Optional help with unused points and starter choices. Review before applying, or continue manually.")
                        : CreationCompletionPage.Copy("Unsupported", "Starter suggestions currently support SR5 Priority and Sum-to-Ten. Continue with this build method’s normal creation steps."),
                    () => supported && CanOpen() && !Coordinator.IsAccountAiDisabled && session.Preference is { Enabled: true }
                        ? Navigation.PushAsync(new CreationCompletionPage(Coordinator)) : Task.CompletedTask,
                    enabled: supported, automationId: "creation-completion-open"));
                return;
            }

            // Keep a known opt-out quiet during refresh and after a failed read.
            // Still check for an existing request that might need recovery.
            if (session?.Preference is null && !Coordinator.IsAccountAiDisabled)
            {
                var retry = NativeTheme.SecondaryButton(CreationCompletionPage.Copy("Ai.CheckAgain", "AI unavailable · Check account again"));
                retry.AutomationId = "creation-completion-check-account";
                retry.Clicked += (_, _) =>
                {
                    if (!CanOpen()) return;
                    ForgetStarterAccount();
                    Refresh();
                };
                slot.Add(retry);
            }
            if (CreationCompletionPage.Supports(displayed))
            {
                RunnerSessionCoordinator.CompletionAiCustodyState custody;
                try
                {
                    _starterCustody ??= Coordinator.ReadCreationCompletionAiCustodyAsync(token);
                    custody = await _starterCustody;
                }
                catch (OperationCanceledException) { return; }
                if (!Current()) return;
                if (custody == RunnerSessionCoordinator.CompletionAiCustodyState.Retained)
                {
                    string title = CreationCompletionPage.Copy("Ai.Status", "Check original AI request");
                    slot.Add(CreationNavigationRow(title, null,
                        () => CanOpen() ? Navigation.PushAsync(new CreationCompletionPage(Coordinator)
                            { OriginalRequestOnly = true, Title = title }) : Task.CompletedTask,
                        enabled: true, automationId: "creation-completion-original-open"));
                }
            }
            slot.IsVisible = slot.Children.Count != 0;
        }
    }

    private Border CreationNavigationRow(
        string title,
        string? detail,
        Func<Task> selected,
        bool enabled,
        string automationId,
        bool missingRequired = false)
    {
        long pressGeneration = 0;
        Border? row = null;
        row = NativeTheme.NavigationRow(
            title,
            detail,
            () => RunCreationNavigationAsync(selected, pressGeneration, row),
            enabled,
            automationId,
            pressed: () => pressGeneration = BeginCreationNavigationPress(),
            released: () => ScheduleCreationNavigationPressCancellation(pressGeneration),
            missingRequired: missingRequired);
        return row;
    }

    private bool IsMissingRequiredCreationChoice(string stepId)
    {
        // Use the current Core readiness result, not unavailable wizard
        // placeholders, remaining budgets, or the review action itself.
        if (stepId == CharacterCreationWizardStepIds.Review
            || _creationFinalizationAuthority is not
                { Outcome: CharacterCreationFinalizationOutcomes.Available, Value: not null }
            || Coordinator.State.CreationWizard is not { } snapshot
            || _creationFinalizationBinding?.Matches(Coordinator.State, snapshot) != true
            || !Coordinator.IsCreationFinalizationDisplayCurrent(Coordinator.State))
            return false;

        return CreationPriorityLegalPathProjection.From(_creationFinalizationAuthority).Steps.Any(step =>
            step.StepId == stepId && step.IsRequired && !step.IsComplete);
    }

    private long BeginCreationNavigationPress()
    {
        long generation = _creationNavigationRefreshLease.BeginPress();
        TraceCreationNavigation("pressed", generation);
        return generation;
    }

    private void ScheduleCreationNavigationPressCancellation(long pressGeneration)
    {
        // Android posts PerformClick after Released. A positive DispatchDelayed
        // settlement lets that native click claim this generation first.
        try
        {
            bool scheduled = _creationNavigationReleaseScheduler.TrySchedule(
                CreationNavigationReleaseSettlementDelay,
                () =>
                {
                    try
                    {
                        if (_creationNavigationRefreshLease.TryCancelPress(
                                pressGeneration,
                                out bool refreshRequired))
                        {
                            TraceCreationNavigation("cancel", pressGeneration);
                            if (refreshRequired && IsCurrentCreationDashboardPage())
                                Refresh();
                        }
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        if (IsCurrentCreationDashboardPage())
                            _ = TryShowCreationNavigationErrorAsync();
                    }
                });
            if (scheduled)
                TraceCreationNavigation("released-scheduled", pressGeneration);
            if (!scheduled && !IsCurrentCreationDashboardPage())
                _creationNavigationRefreshLease.DiscardForDeparture();
            // If a still-visible page dispatcher rejects the post, retain the pressed
            // lease. Refreshing or canceling inline would recreate the Released/Clicked
            // race. Clicked can still promote the same generation; a later press or page
            // departure safely supersedes/discards it.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (IsCurrentCreationDashboardPage())
                _ = TryShowCreationNavigationErrorAsync();
            else
                _creationNavigationRefreshLease.DiscardForDeparture();
        }
    }

    private async Task RunCreationNavigationAsync(
        Func<Task> selected,
        long pressGeneration,
        Border? row = null)
    {
        try
        {
            CreationNavigationActionResult result =
                await _creationNavigationActionRunner.RunAsync(
                    pressGeneration,
                    () => RunCreationNavigationWithFeedbackAsync(selected, row),
                    () => !IsCurrentCreationDashboardPage(),
                    (claimed, generation) => TraceCreationNavigation(
                        claimed ? "click-claimed" : "click-rejected",
                        generation));
            if (!result.Claimed)
                return;

            if (result.Departed)
                TraceCreationNavigation("departed", result.Generation);

            if (result.Error is not null && IsCurrentCreationDashboardPage())
                await TryShowCreationNavigationErrorAsync();
            if (result.RefreshRequired && IsCurrentCreationDashboardPage())
                Refresh();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // This method is awaited by an async-void MAUI Clicked handler. Contain
            // every recoverable UI/dispatcher failure at that boundary.
            if (IsCurrentCreationDashboardPage())
                await TryShowCreationNavigationErrorAsync();
        }
    }

    private async Task RunCreationNavigationWithFeedbackAsync(Func<Task> selected, Border? row)
    {
        long appearance = _creationDashboardAppearanceGeneration;
        long render = _dossierRenderGeneration;
        if (!IsCurrentCreationDashboardPage()) return;
        CancellationToken cancellation = _creationDashboardRouteReadyLifetime!.Token;
        var originalContent = row?.Content;
        bool wasEnabled = _body.IsEnabled;
        var toolbar = ToolbarItems.Select(item => (Item: item, Enabled: item.IsEnabled)).ToArray();
        ActivityIndicator spinner = new()
        {
            AutomationId = "creation-navigation-loading",
            HeightRequest = 24,
            IsRunning = true
        };
        Label status = NativeTheme.Body(CreationFlowStrings.Get("Dashboard.LoadingChoices",
            "Loading choices…"), NativeTheme.Muted);
        status.AutomationId = "creation-navigation-status";
        VerticalStackLayout feedback = new() { Spacing = 4 };
        feedback.Add(spinner);
        feedback.Add(status);
        try
        {
            if (row is not null) row.Content = feedback;
            else _body.Children.Insert(0, feedback);
            _body.IsEnabled = false;
            foreach (var entry in toolbar) entry.Item.IsEnabled = false;
            // Leave a render turn before the selected route performs synchronous
            // authority checks or constructs its next page.
            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellation);
            if (appearance != _creationDashboardAppearanceGeneration
                || render != _dossierRenderGeneration || !IsCurrentCreationDashboardPage()) return;
            await selected();
        }
        finally
        {
            spinner.IsRunning = false;
            if (row is not null) row.Content = originalContent;
            else _body.Children.Remove(feedback);
            if (appearance == _creationDashboardAppearanceGeneration && IsCurrentCreationDashboardPage())
            {
                _body.IsEnabled = wasEnabled;
                if (render == _dossierRenderGeneration)
                    foreach (var entry in toolbar) entry.Item.IsEnabled = entry.Enabled;
            }
        }
    }

    private async Task TryShowCreationNavigationErrorAsync()
    {
        try
        {
            await DisplayAlertAsync("Chummer", CreationFlowStrings.Get("Dashboard.Unavailable",
                "Your creation choices could not be loaded. Reopen this runner to try again."), "OK");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
#if ANDROID
            global::Android.Util.Log.Warn("ChummerNavigation", ex.GetType().Name);
#else
            Console.Error.WriteLine($"Creation navigation alert suppressed: {ex.GetType().Name}");
#endif
        }
    }

    private void RequestCreationAuthorityRefresh()
    {
        if (_creationNavigationRefreshLease.TryDeferRefresh())
        {
            TraceCreationNavigation(
                "refresh-deferred",
                _creationNavigationRefreshLease.ActiveGeneration);
            return;
        }
        if (IsCurrentCreationDashboardPage())
            Refresh();
    }

    protected override bool TryDeferCoordinatorRefresh()
    {
        if (_creationProjection is { } projection
            && (Coordinator.State.CreationWizard is not { } wizard
                || !CreationDashboardProjectionBinding.TryCreate(Coordinator.State, wizard, out var binding)
                || !projection.Binding.Equals(binding)))
            StopPartialProjectionFeedback();
        bool deferred = Coordinator.State.Profile?.Created == false
                        && _creationNavigationRefreshLease.TryDeferRefresh();
        if (deferred)
            TraceCreationNavigation(
                "refresh-deferred",
                _creationNavigationRefreshLease.ActiveGeneration);
        return deferred;
    }

    private void TraceCreationNavigation(string eventName, long generation)
    {
        if (Interlocked.Increment(ref _creationNavigationTraceCount)
            > CreationNavigationTraceMaximumPerAppearance)
        {
            return;
        }

        string message = $"navigation event={eventName} generation={generation}";
        try
        {
#if ANDROID
            global::Android.Util.Log.Info(CreationNavigationTraceLogTag, message);
#else
            Console.WriteLine($"{CreationNavigationTraceLogTag} {message}");
#endif
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Diagnostic traces must never alter navigation behavior.
            _ = ex;
        }
    }

    private bool IsCurrentCreationDashboardPage()
        => _creationDashboardRouteReadyLifetime is not null
           && ReferenceEquals(Shell.Current?.CurrentPage, this);

    private void PrepareCreationFinalizationProjection(
        CharacterCreationWizardSnapshot snapshot,
        CreationDashboardAuthorityProjection? projection)
    {
        if (projection is null || projection.Progress.HasLoading)
            return;
        CharacterOverviewState original = Coordinator.State;
        if (!CreationDashboardProjectionBinding.TryCreate(
                original,
                snapshot,
                out CreationDashboardProjectionBinding? dashboardBinding)
            || dashboardBinding is null || !Coordinator.IsCreationFinalizationDisplayCurrent(original))
            return;
        var binding = new CreationFinalizationProjectionBinding(dashboardBinding,
            original.DisplayOwnerContext, original.ActiveTabId, original.ActiveActionId, original.ActiveSectionId);
        if (_creationFinalizationBinding?.Equals(binding) != true)
        {
            _creationFinalizationQueue.Cancel();
            _creationFinalizationBinding = binding;
            _creationFinalizationAuthority = null;
            _creationFinalizationFailureReason = null;
        }
        if (_creationFinalizationAuthority is null
            && _creationFinalizationFailureReason is null)
        {
            _creationFinalizationQueue.TryRequest(
                binding,
                (_, cancellationToken) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    CharacterCreationFinalizationResult<CharacterCreationFinalizationState> result =
                        Coordinator.LoadCreationFinalizationInBackground(original, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    return result;
                },
                out BackgroundProjectionRequest<CreationFinalizationProjectionBinding> request);
            if (_creationFinalizationQueue.TryTake(
                    request,
                    out CharacterCreationFinalizationResult<CharacterCreationFinalizationState> completed,
                    out Exception? error))
            {
                _creationFinalizationAuthority = error is null ? completed : null;
                _creationFinalizationFailureReason = error is null
                    ? null
                    : "creation-finalization-authority-load-failed";
            }
        }
    }

    private void AddFinalizationReviewAction(HashSet<string> shownWarnings)
    {
        CreationBudgetRoute route = CreationFinalizationReviewRoute();
        AddCreationFinalizationStatus(CreationPriorityLegalPathProjection.From(_creationFinalizationAuthority), shownWarnings);
        if (!route.CanOpen)
            return;

        Button review = NativeTheme.PrimaryButton(
            CurrentPhoneWizardScope.MarkExperimental(PhoneStrings.Get("CreationFinish", "Review and finish creation")));
        review.AutomationId = "creation-finalization-open-review";
        long pressGeneration = 0;
        review.Pressed += (_, _) => pressGeneration = BeginCreationNavigationPress();
        review.Released += (_, _) =>
            ScheduleCreationNavigationPressCancellation(pressGeneration);
        review.Clicked += async (_, _) => await RunCreationNavigationAsync(route.Open, pressGeneration);
        _body.Add(review);
    }

    private CreationBudgetRoute CreationFinalizationReviewRoute()
    {
        var authority = _creationFinalizationAuthority;
        var legalPath = CreationPriorityLegalPathProjection.From(authority);
        long generation = _dossierRenderGeneration;
        bool canOpen = legalPath.CanOpenReview
            && authority is { Outcome: CharacterCreationFinalizationOutcomes.Available, Value.CanReview: true }
            && Coordinator.IsCreationFinalizationStateCurrent(authority.Value);
        string detail = canOpen
            ? CreationFlowStrings.Get("Finalization.Ready", "Your creation choices are ready for review. Nothing changes until you confirm.")
            : authority is null && string.IsNullOrWhiteSpace(_creationFinalizationFailureReason)
                ? CreationFlowStrings.Get("Finalization.Checking", "Checking your saved creation choices…")
                : CreationFlowStrings.Get("Finalization.Blocked", "Finish the required steps and resolve the warnings before reviewing your runner.");
        // All visible Review entries use this exact, already-loaded authority.
        // Generic wizard availability alone never grants finalization access.
        return new(PhoneStrings.Get("CreationFinish", "Review and finish creation"), detail, canOpen,
            () => canOpen && generation == _dossierRenderGeneration
                && IsCurrentCreationDashboardPage()
                && Coordinator.IsCreationFinalizationStateCurrent(authority!.Value!)
                    ? Navigation.PushAsync(new CreationStartingCashPage(Coordinator, authority!.Value!))
                    : Task.CompletedTask,
            legalPath.Blockers);
    }

    private void AddCreationFinalizationStatus(CreationPriorityLegalPathProjection projection, HashSet<string> shownWarnings)
    {
        CharacterOverviewState displayed = Coordinator.State;
        long generation = _dossierRenderGeneration;
        VerticalStackLayout card = new() { Spacing = 6 };
        Border border = NativeTheme.Card(card);
        border.AutomationId = "creation-finalization-readiness";
        card.Add(NativeTheme.Eyebrow(CreationFlowStrings.Get(
            "Finalization.ReadinessTitle", "Ready for Career?")));
        if (projection.Outcome == "loading")
        {
            Label loading = NativeTheme.Body(
                string.IsNullOrWhiteSpace(_creationFinalizationFailureReason)
                    ? CreationFlowStrings.Get("Finalization.Checking", "Checking your saved creation choices…")
                    : _creationFinalizationFailureReason,
                string.IsNullOrWhiteSpace(_creationFinalizationFailureReason)
                    ? NativeTheme.Muted
                    : NativeTheme.Danger);
            loading.AutomationId = string.IsNullOrWhiteSpace(_creationFinalizationFailureReason)
                ? "creation-finalization-authority-loading"
                : "creation-finalization-authority-failed";
            card.Add(loading);
        }
        else
        {
            // These are diagnostics, not additional player requirements. An empty
            // anchor list (for example, no chosen qualities) is not a failed step.
            VerticalStackLayout diagnostics = new()
            {
                Spacing = 6,
                IsVisible = false,
                AutomationId = "creation-finalization-readiness-details"
            };
            diagnostics.Add(NativeTheme.Body($"Authority: {projection.Outcome}", NativeTheme.Muted));
            if (projection.ContentRevision is { } contentRevision)
                diagnostics.Add(NativeTheme.Body($"Revision: {contentRevision.ToString(CultureInfo.InvariantCulture)}", NativeTheme.Muted));
            if (!string.IsNullOrWhiteSpace(projection.SnapshotDigest))
                diagnostics.Add(NativeTheme.Body($"Snapshot: {projection.SnapshotDigest}", NativeTheme.Muted));
            HashSet<string> diagnosticWarnings = new(StringComparer.Ordinal);
            void AddWarning(string blocker)
            {
                string message = CreationFlowStrings.DashboardBlocker(blocker);
                if (shownWarnings.Add(message))
                    card.Add(NativeTheme.Body(message, NativeTheme.Danger));
                if (diagnosticWarnings.Add(blocker))
                    diagnostics.Add(NativeTheme.Body(blocker, NativeTheme.Muted));
            }

            // The clickable stage index already shows every step. Summarize
            // Core's required steps here, without deriving review admission
            // from the count (other blockers can still prevent review).
            int required = projection.Steps.Count(step => step.IsRequired);
            if (required > 0)
            {
                Label progress = NativeTheme.Body(CreationFlowStrings.Format(
                    "Finalization.Progress", "{0} of {1} required steps complete",
                    projection.Steps.Count(step => step.IsRequired && step.IsComplete), required));
                progress.FontAttributes = FontAttributes.Bold;
                progress.AutomationId = "creation-finalization-progress";
                card.Add(progress);
            }

            foreach (CreationPriorityLegalPathStep step in projection.Steps)
            {
                string status = step.IsComplete
                    ? CreationFlowStrings.Get("Finalization.Complete", "complete")
                    : step.IsRequired
                        ? CreationFlowStrings.Get("Finalization.Required", "needs attention")
                        : CreationFlowStrings.Get("Finalization.Optional", "optional");
                Label row = NativeTheme.Body($"{BuildPageUiProjection.StageLabel(step.StepId, RunnerSessionCoordinator.HumanizeId(step.StepId))} · {status}",
                    step.IsRequired && !step.IsComplete ? NativeTheme.Danger : NativeTheme.Muted);
                row.AutomationId = $"creation-finalization-step-{Token(step.StepId)}";
                diagnostics.Add(row);
                foreach (string blocker in step.Blockers)
                    AddWarning(blocker);
                diagnostics.Add(NativeTheme.Body(
                    $"{step.StepId} · {step.SourceAnchorIds.Count.ToString(CultureInfo.InvariantCulture)} source anchor(s)"
                    + (step.SourceAnchorIds.Count > 0 ? "\n" + string.Join("\n", step.SourceAnchorIds) : string.Empty),
                    NativeTheme.Muted));
            }

            IReadOnlyList<string> blockers = projection.Blockers.Count > 0
                ? projection.Blockers
                : string.IsNullOrWhiteSpace(_creationFinalizationFailureReason)
                    ? []
                    : [_creationFinalizationFailureReason];
            foreach (string blocker in blockers)
                AddWarning(blocker);
            Label readiness = NativeTheme.Body(
                projection.CanOpenReview
                    ? CreationFlowStrings.Get("Finalization.Ready", "Your creation choices are ready for review. Nothing changes until you confirm.")
                    : CreationFlowStrings.Get("Finalization.Blocked", "Finish the required steps and resolve the warnings before reviewing your runner."),
                projection.CanOpenReview ? NativeTheme.Success : NativeTheme.Danger);
            readiness.AutomationId = projection.CanOpenReview
                ? "creation-finalization-authority-ready"
                : "creation-finalization-authority-blocked";
            card.Add(readiness);
            Button details = NativeTheme.SecondaryButton(CreationFlowStrings.Get(
                "Qualities.ShowDetails", "Show technical details"));
            details.AutomationId = "creation-finalization-readiness-details-toggle";
            details.Clicked += (_, _) =>
            {
                if (generation != _dossierRenderGeneration || !ReferenceEquals(border.Parent, _body)
                    || !Coordinator.IsCreationFinalizationDisplayCurrent(displayed))
                    return;
                diagnostics.IsVisible = !diagnostics.IsVisible;
                details.Text = diagnostics.IsVisible
                    ? CreationFlowStrings.Get("Qualities.HideDetails", "Hide technical details")
                    : CreationFlowStrings.Get("Qualities.ShowDetails", "Show technical details");
            };
            if (NativeTheme.TechnicalDetailsEnabled)
            {
                card.Add(details);
                card.Add(diagnostics);
            }
        }
        _body.Add(border);
    }

    private void ScheduleCreationFinalizationAcceptance(
        BackgroundProjectionRequest<CreationFinalizationProjectionBinding> request)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_creationFinalizationBinding?.Equals(request.Key) != true
                || Coordinator.State.CreationWizard is not { } snapshot
                || !Coordinator.IsCreationFinalizationDisplayCurrent(Coordinator.State)
                || !request.Key.Matches(Coordinator.State, snapshot))
            {
                _creationFinalizationQueue.TryAccept(request);
                return;
            }
            if (!_creationFinalizationQueue.TryTake(
                    request,
                    out CharacterCreationFinalizationResult<CharacterCreationFinalizationState> completed,
                    out Exception? error))
                return;
            _creationFinalizationAuthority = error is null ? completed : null;
            _creationFinalizationFailureReason = error is null
                ? null
                : "creation-finalization-authority-load-failed";
            RequestCreationAuthorityRefresh();
        });
    }

    private CreationDashboardAuthorityProjection? ResolveCreationProjection(
        CharacterCreationWizardSnapshot snapshot)
    {
        if (!CreationDashboardProjectionBinding.TryCreate(
                Coordinator.State,
                snapshot,
                out CreationDashboardProjectionBinding? binding)
            || binding is null)
        {
            _creationProjection = null;
            CancelCreationProjectionQueues();
            return null;
        }

        if (_creationProjection is not { } current || !current.Binding.Equals(binding))
        {
            CancelCreationProjectionQueues();
            _creationProjection = CreationDashboardAuthorityProjection.Loading(binding);
        }

        CreationDashboardAuthorityPhaseProgress observedProgress;
        do
        {
            CreationDashboardAuthorityProjection projection = _creationProjection!;
            observedProgress = projection.Progress;
            IReadOnlyList<CreationDashboardAuthorityPhase> batch =
                CreationDashboardProjectionScheduler.NextBatch(observedProgress);
            foreach (CreationDashboardAuthorityPhase phase in batch)
            {
                switch (phase)
                {
                    case CreationDashboardAuthorityPhase.Prerequisite:
                        CharacterOverviewState prerequisiteDisplay = Coordinator.State;
                        ResolveCreationPhase(
                            binding,
                            projection.Progress.Prerequisite,
                            phase,
                            _creationPrerequisiteQueue,
                            () => Coordinator.LoadCreationPrerequisiteInBackground(prerequisiteDisplay),
                            AcceptCreationPrerequisite);
                        break;
                    case CreationDashboardAuthorityPhase.Attributes:
                        ResolveCreationPhase(
                            binding,
                            projection.Progress.Attributes,
                            phase,
                            _creationAttributesQueue,
                            Coordinator.LoadCreationAttributes,
                            AcceptCreationAttributes);
                        break;
                    case CreationDashboardAuthorityPhase.Skills:
                        CharacterOverviewState skillsOverview = Coordinator.State;
                        ResolveCreationPhase(
                            binding,
                            projection.Progress.Skills,
                            phase,
                            _creationSkillsQueue,
                            () => Coordinator.LoadCreationSkillsForDashboard(skillsOverview),
                            AcceptCreationSkills);
                        break;
                    case CreationDashboardAuthorityPhase.Contacts:
                        ResolveCreationPhase(
                            binding,
                            projection.Progress.Contacts,
                            phase,
                            _creationContactsQueue,
                            Coordinator.LoadCreationContacts,
                            AcceptCreationContacts);
                        break;
                    case CreationDashboardAuthorityPhase.Resources when _resourcesPresenter is not null:
                        CharacterOverviewState resourcesOverview = Coordinator.State;
                        ResolveCreationPhase(
                            binding,
                            projection.Progress.Resources,
                            phase,
                            _creationResourcesQueue,
                            () => Coordinator.ReadCreationAuthority(resourcesOverview,
                                () => _resourcesPresenter.Load(resourcesOverview), CancellationToken.None),
                            AcceptCreationResources);
                        break;
                    case CreationDashboardAuthorityPhase.Resources:
                        _creationProjection = _creationProjection! with
                        {
                            Progress = _creationProjection!.Progress.WithTerminal(phase, failed: true),
                            ResourcesFailureReason = "creation-resources-presenter-unavailable"
                        };
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(phase), phase, null);
                }
            }
        }
        // A cached/fast completion may be consumed by TryTake before its
        // posted callback runs. Drain those terminal results here, otherwise
        // that callback sees an already-consumed request and no one refills
        // the vacated slot. Progress only moves Loading -> terminal for this
        // binding, so at most five domain completions can advance this loop.
        while (_creationProjection is { } updated
               && !updated.Progress.Equals(observedProgress));
        return _creationProjection;
    }

    private void ResolveCreationPhase<TResult>(
        CreationDashboardProjectionBinding binding,
        CreationDashboardAuthorityPhaseState? state,
        CreationDashboardAuthorityPhase phase,
        LatestBackgroundProjectionQueue<CreationDashboardProjectionBinding, TResult> queue,
        Func<TResult> loader,
        Action<CreationDashboardProjectionBinding, TResult, Exception?> accept)
    {
        if (state != CreationDashboardAuthorityPhaseState.Loading)
            return;

        CharacterOverviewState original = Coordinator.State;
        bool requested = queue.TryRequest(
            binding,
            (request, cancellationToken) =>
            {
                TraceCreationPhase(phase, "loader-enter", request);
                cancellationToken.ThrowIfCancellationRequested();
                TResult result = Coordinator.ReadCreationAuthority(original, loader, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                TraceCreationPhase(phase, "loader-terminal", request);
                return result;
            },
            out BackgroundProjectionRequest<CreationDashboardProjectionBinding> request);
        TraceCreationPhase(phase, requested ? "request-new" : "request-shared", request);
        if (queue.TryTake(request, out TResult completed, out Exception? error))
        {
            TraceCreationPhase(phase, "take-synchronous", request);
            accept(binding, completed, error);
        }
    }

    private void ScheduleCreationPhaseAcceptance<TResult>(
        LatestBackgroundProjectionQueue<CreationDashboardProjectionBinding, TResult> queue,
        BackgroundProjectionRequest<CreationDashboardProjectionBinding> request,
        CreationDashboardAuthorityPhase phase,
        Action<CreationDashboardProjectionBinding, TResult, Exception?> accept)
    {
        TraceCreationPhase(phase, "dispatch-post", request);
        try
        {
            // Keep the terminal outcome in the queue if posting fails. The next
            // UI refresh can take it through ResolveCreationPhase; never consume
            // it or refresh the page on this background completion thread.
            if (!Dispatcher.Dispatch(AcceptOnDispatcher))
                TraceCreationPhase(phase, "dispatch-rejected", request);
        }
        catch (Exception error)
        {
            TraceCreationPhase(phase, $"dispatch-failed-{error.GetType().Name}", request);
            throw;
        }

        void AcceptOnDispatcher()
        {
            TraceCreationPhase(phase, "dispatch-enter", request);
            if (!CanAcceptCreationPhase(request))
            {
                if (BuildPageUiProjection.ConsumeRejectedCreationPhaseForRefresh(queue, request))
                {
                    TraceCreationPhase(phase, "take-rejected-refresh", request);
                    RequestCreationAuthorityRefresh();
                }
                return;
            }

            if (!queue.TryTake(request, out TResult completed, out Exception? error))
            {
                TraceCreationPhase(phase, "take-missed", request);
                return;
            }

            TraceCreationPhase(phase, "take-accepted", request);
            accept(request.Key, completed, error);
            if (_creationProjection is not { } projection)
                return;

            if (CreationDashboardProjectionScheduler.ShouldAdvanceWithoutRenderAfterCompletion(
                    phase,
                    projection.Progress))
            {
                if (Coordinator.State.CreationWizard is { } snapshot)
                    ResolveCreationProjection(snapshot);
            }

            // Resolve can synchronously consume the last pending result.
            // Render from the resulting progress, not the earlier snapshot;
            // the later queued completion callback cannot consume it again.
            if (_creationProjection is { } refreshed
                && CreationDashboardProjectionScheduler.ShouldRenderAfterCompletion(
                    phase,
                    refreshed.Progress))
            {
                RequestCreationAuthorityRefresh();
            }
        }
    }

    private static void TraceCreationPhase(
        CreationDashboardAuthorityPhase phase,
        string activity,
        BackgroundProjectionRequest<CreationDashboardProjectionBinding> request)
    {
        string message = $"phase={phase} activity={activity} "
                         + $"generation={request.Generation.ToString(CultureInfo.InvariantCulture)} "
                         + $"revision={request.Key.ContentRevision.ToString(CultureInfo.InvariantCulture)}";
#if ANDROID
        global::Android.Util.Log.Info("ChummerCreation", message);
#endif
        Console.WriteLine($"CHUMMER_CREATION_AUTHORITY {message}");
    }

    private bool CanAcceptCreationPhase(
        BackgroundProjectionRequest<CreationDashboardProjectionBinding> request)
        => Coordinator.State.CreationWizard is { } snapshot
           && request.Key.Matches(Coordinator.State, snapshot)
           && _creationProjection?.Binding.Equals(request.Key) == true;

    private void AcceptCreationPrerequisite(
        CreationDashboardProjectionBinding binding,
        CreationPrerequisitePhoneLoad loaded,
        Exception? error)
    {
        if (_creationProjection is not { } projection || !projection.Binding.Equals(binding))
            return;
        _creationProjection = projection with
        {
            Progress = projection.Progress.WithTerminal(
                CreationDashboardAuthorityPhase.Prerequisite,
                failed: error is not null),
            Prerequisite = error is null ? Coordinator.AcceptCreationPrerequisiteLoad(loaded) : null,
            PrerequisiteFailureReason = error is null
                ? null
                : "creation-prerequisite-authority-load-failed"
        };
    }

    private void AcceptCreationAttributes(
        CreationDashboardProjectionBinding binding,
        CharacterCreationFoundationResult<CharacterCreationAttributesState> result,
        Exception? error)
    {
        if (_creationProjection is not { } projection || !projection.Binding.Equals(binding))
            return;
        _creationProjection = projection with
        {
            Progress = projection.Progress.WithTerminal(
                CreationDashboardAuthorityPhase.Attributes,
                failed: error is not null),
            Attributes = error is null ? result : null,
            AttributesFailureReason = error is null
                ? null
                : "creation-attributes-authority-load-failed"
        };
    }

    private void AcceptCreationSkills(
        CreationDashboardProjectionBinding binding,
        CharacterCreationFoundationResult<CharacterCreationSkillsState> result,
        Exception? error)
    {
        if (_creationProjection is not { } projection || !projection.Binding.Equals(binding))
            return;
        _creationProjection = projection with
        {
            Progress = projection.Progress.WithTerminal(
                CreationDashboardAuthorityPhase.Skills,
                failed: error is not null),
            Skills = error is null ? result : null,
            SkillsFailureReason = error is null
                ? null
                : "creation-skills-authority-load-failed"
        };
    }

    private void AcceptCreationContacts(
        CreationDashboardProjectionBinding binding,
        CharacterCreationContactsInteractionLoadResult result,
        Exception? error)
    {
        if (_creationProjection is not { } projection || !projection.Binding.Equals(binding))
            return;
        _creationProjection = projection with
        {
            Progress = projection.Progress.WithTerminal(
                CreationDashboardAuthorityPhase.Contacts,
                failed: error is not null),
            Contacts = error is null ? result : null,
            ContactsFailureReason = error is null
                ? null
                : "creation-contacts-authority-load-failed"
        };
    }

    private void AcceptCreationResources(
        CreationDashboardProjectionBinding binding,
        CharacterCreationResourcesInteractionLoadResult result,
        Exception? error)
    {
        if (_creationProjection is not { } projection || !projection.Binding.Equals(binding))
            return;
        _creationProjection = projection with
        {
            Progress = projection.Progress.WithTerminal(
                CreationDashboardAuthorityPhase.Resources,
                failed: error is not null),
            Resources = error is null ? result : null,
            ResourcesFailureReason = error is null
                ? null
                : "creation-resources-authority-load-failed"
        };
    }

    internal Task JoinCreationProjectionQueuesAsync(CancellationToken token) => Task.WhenAll(
        _creationPrerequisiteQueue.CancelAndWaitAsync(token),
        _creationAttributesQueue.CancelAndWaitAsync(token),
        _creationSkillsQueue.CancelAndWaitAsync(token),
        _creationContactsQueue.CancelAndWaitAsync(token),
        _creationResourcesQueue.CancelAndWaitAsync(token),
        _creationFinalizationQueue.CancelAndWaitAsync(token));

    private void CancelCreationProjectionQueues()
    {
        StopPartialProjectionFeedback();
        _creationPrerequisiteQueue.Cancel();
        _creationAttributesQueue.Cancel();
        _creationSkillsQueue.Cancel();
        _creationContactsQueue.Cancel();
        _creationResourcesQueue.Cancel();
        _creationFinalizationQueue.Cancel();
        _creationFinalizationBinding = null;
        _creationFinalizationAuthority = null;
        _creationFinalizationFailureReason = null;
    }

    private bool IsCreationRetryCurrent()
        => _creationRetryLifetime is { IsCancellationRequested: false }
           && _creationRetryDisplay is { } display && IsCurrentCreationDashboardPage()
           && Coordinator.IsCreationFinalizationDisplayCurrent(display);

    private string CreationRetryLoadingText()
        => _creationRetrySlow
            ? CreationFlowStrings.Get("Dashboard.RetrySlow",
                "Still loading your creation choices. You can leave this page; your saved choices are unchanged.")
            : CreationFlowStrings.Get("Dashboard.Loading", "Loading your creation choices…");

    private void CancelCreationRetry()
    {
        // The async handler owns disposal. A later appearance can start its own
        // retry while this canceled handler finishes without clearing new state.
        _creationRetryLifetime?.Cancel();
        _creationRetryLifetime = null;
        _creationRetryDisplay = null;
        _creationRetrySlow = false;
    }

    private async Task RetryCreationProjectionAsync(Button retry, Label feedback,
        ActivityIndicator busy, CharacterOverviewState display, long appearance)
    {
        if (_creationRetryLifetime is not null || _creationDashboardRouteReadyLifetime is null) return;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(
            _creationDashboardRouteReadyLifetime.Token);
        _creationRetryLifetime = lifetime;
        _creationRetryDisplay = display;
        _creationRetrySlow = false;
        string? originalFeedback = feedback.Text;
        bool Current() => ReferenceEquals(_creationRetryLifetime, lifetime)
            && IsCurrentAppearanceGeneration(appearance) && IsCreationRetryCurrent();
        try
        {
            retry.IsEnabled = false;
            retry.Text = CreationRetryLoadingText();
            feedback.Text = retry.Text;
            SemanticProperties.SetDescription(feedback, feedback.Text);
            busy.IsVisible = busy.IsRunning = true;
            // Paint feedback before starting the existing background read queues.
            // No owner refresh or mutation is retried by this UI handler.
            await Task.Yield();
            lifetime.Token.ThrowIfCancellationRequested();
            if (!Current()) return;
            RetryCreationProjection();
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            while (Current() && _creationProjection?.Progress.HasLoading == true)
            {
                await Task.Delay(150, lifetime.Token);
                if (!Current()) return;
                if (!_creationRetrySlow && elapsed.Elapsed >= TimeSpan.FromSeconds(5))
                {
                    _creationRetrySlow = true;
                    RequestCreationAuthorityRefresh();
                }
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            // Departure/selection cancellation never applies results to a new page.
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (Current()) await TryShowCreationNavigationErrorAsync();
        }
        finally
        {
            bool refresh = Current();
            if (ReferenceEquals(_creationRetryLifetime, lifetime))
            {
                _creationRetryLifetime = null;
                _creationRetryDisplay = null;
                _creationRetrySlow = false;
            }
            busy.IsVisible = busy.IsRunning = false;
            retry.Text = WizardStrings.Get("Creation.Dashboard.FixIt", "Fix it");
            feedback.Text = originalFeedback;
            SemanticProperties.SetDescription(feedback, feedback.Text);
            retry.IsEnabled = BuildPageUiProjection.CanReloadCreationAuthority(Coordinator.State,
                refresh, _creationProjection?.Progress.HasLoading == true, _creationRetryLifetime is not null);
            if (refresh)
            {
                try { RequestCreationAuthorityRefresh(); }
                catch (Exception error) when (error is not OutOfMemoryException)
                { await TryShowCreationNavigationErrorAsync(); }
            }
        }
    }

    private void RetryCreationProjection()
    {
        CancelCreationProjectionQueues();
        _creationProjection = null;
        RequestCreationAuthorityRefresh();
    }

    private void AddBudgetRibbon(
        CharacterCreationWizardSnapshot snapshot,
        CharacterCreationFoundationResult<CharacterCreationAttributesState>? attributes,
        CharacterCreationFoundationResult<CharacterCreationSkillsState>? skills,
        CreationDashboardRenderReadiness readiness,
        IReadOnlyDictionary<string, CreationBudgetRoute>? routes = null,
        CreationDashboardAuthorityProjection? projection = null,
        int? insertAt = null)
    {
        int index = insertAt ?? _body.Count;
        var prerequisite = projection?.Prerequisite;
        if (snapshot.Budgets.Count == 0)
        {
            _body.Insert(index, NativeTheme.Body(
                PhoneStrings.Get("CreationBudgetsUnavailable", "Your available points could not be determined. Reopen the runner and try again."),
                NativeTheme.Danger));
            return;
        }

        VerticalStackLayout ribbon = new()
        {
            AutomationId = "creation-budget-list",
            Spacing = 0
        };
        bool hasInexactBudget = false;
        foreach (CharacterCreationBudgetState projectedBudget in snapshot.Budgets)
        {
            // Each typed projection owns only its own budget family. Qualities
            // already supplies cumulative Karma in the wizard snapshot. Once
            // admitted, do not replace it with the earlier Attributes-only
            // budget, even when the cumulative row itself remains inexact.
            CharacterCreationBudgetState budget = projectedBudget.BudgetId switch
            {
                CharacterCreationBudgetIds.ActiveSkills
                    when readiness.Skills && skills!.Value is { } skillState
                    => skillState.ActiveSkillPointBudget,
                CharacterCreationBudgetIds.SkillGroups
                    when readiness.Skills && skills!.Value is { } skillState
                    => skillState.SkillGroupPointBudget,
                CharacterCreationBudgetIds.KnowledgeSkills
                    when readiness.Skills && skills!.Value is { } skillState
                    => skillState.KnowledgeSkillPointBudget,
                CharacterCreationBudgetIds.NormalAttributes
                    when readiness.Attributes && attributes!.Value is { } attributeState
                    => attributeState.NormalPointBudget,
                CharacterCreationBudgetIds.SpecialAttributes
                    when readiness.Attributes && attributes!.Value is { } attributeState
                    => attributeState.SpecialPointBudget,
                CharacterCreationBudgetIds.Karma
                    when !readiness.Qualities && readiness.Attributes && attributes!.Value is { } attributeState
                    => attributeState.CreationKarmaBudget,
                CharacterCreationBudgetIds.Resources
                    when readiness.Resources && projection?.Resources?.State is { } resourceState
                    => projectedBudget with
                    {
                        Total = resourceState.Budget.TotalStartingNuyen,
                        Used = resourceState.Budget.KnownPurchaseCost,
                        Remaining = resourceState.Budget.RemainingNuyen,
                        IsExact = resourceState.Budget.IsExact,
                        Blockers = resourceState.Budget.Blockers
                    },
                _ => projectedBudget
            };
            if (!BuildPageUiProjection.ShowCreationBudget(budget))
                continue;
            hasInexactBudget |= !budget.IsExact;
            // Typed ledgers can use a different ID and an English source label.
            // Keep the snapshot's canonical display identity and the exact typed values.
            string budgetLabel = BuildPageUiProjection.BudgetLabel(budget, projectedBudget.BudgetId);
            string unit = BuildPageUiProjection.BudgetUnit(budget.Unit);
            string amount = budget.IsExact
                ? BuildPageUiProjection.BudgetRemaining(budget.Remaining)
                : CreationAllocationStrings.Get("Common.NotExact", "Not exact");
            string detail = budget.IsExact
                    ? $"{budget.Used.ToString("0.##", CultureInfo.CurrentCulture)} / "
                        + $"{budget.Total.ToString("0.##", CultureInfo.CurrentCulture)} {unit}"
                    : string.Empty;
            // Use the SAME admitted destination as the corresponding wizard step.
            // In particular, the generic snapshot's budget can be inexact while
            // its typed editor is available. Never turn IsExact into edit authority.
            string? stepId = snapshot.Steps.FirstOrDefault(stage =>
                stage.BudgetIds.Contains(projectedBudget.BudgetId, StringComparer.Ordinal))?.StepId;
            if (projectedBudget.BudgetId == CharacterCreationBudgetIds.SpellsFormsPrograms
                || projectedBudget.BudgetId is CharacterCreationMagicResonancePresentationBudgetIds.Tradition
                    or CharacterCreationMagicResonancePresentationBudgetIds.Stream
                    or CharacterCreationMagicResonancePresentationBudgetIds.AdeptPowerPoints
                    or CharacterCreationMagicResonancePresentationBudgetIds.Spells
                    or CharacterCreationMagicResonancePresentationBudgetIds.ComplexForms)
                stepId = CharacterCreationWizardStepIds.MagicResonance;
            CreationBudgetRoute? route = stepId is not null && routes is not null
                && routes.TryGetValue(stepId, out var found) ? found : null;
            var blockers = budget.Blockers.Concat(route?.Blockers ?? [])
                .Concat(stepId == CharacterCreationWizardStepIds.Skills ? projection?.Skills?.Blockers ?? [] : []);
            if (route?.CanOpen != true && blockers.Any(blocker => blocker is
                    CharacterCreationQualitiesBlockers.AttributesDraftRequired
                    or CharacterCreationSkillsBlockers.AttributesDraftRequired
                    or CharacterCreationMagicResonanceBlockers.AttributesDraftRequired)
                && routes is not null && routes.TryGetValue(CharacterCreationWizardStepIds.Attributes, out var attributeRoute)
                && attributeRoute.CanOpen)
                route = attributeRoute;
            if (route?.CanOpen != true && HasAuthoritativePrerequisiteOptions(prerequisite)
                && (!prerequisite!.Value!.CanEnterAttributes || prerequisite.Value.RequiresMetatypeAttributeAdjustment))
                route = new CreationBudgetRoute(
                    CreationAllocationStrings.Get("Budget.Prerequisites", "Priorities and metatype"),
                    string.Empty, true, () => OpenCreationPrerequisiteAsync(prerequisite.Value), []);
            string action = route?.CanOpen == true
                ? CreationAllocationStrings.Format("Budget.Open", "Review {0}", route.Title)
                : CreationAllocationStrings.Get("Budget.Check", "Check what is missing");
            var displayed = Coordinator.State;
            // Keep the action in the accessibility description. Only show a
            // separate status line while opening a step or explaining a refusal.
            VerticalStackLayout? budgetText = null;
            Label? actionHint = null;
            Button? budgetInteraction = null;
            long appearance = _creationDashboardAppearanceGeneration;
            void ShowAction(string message)
            {
                if (budgetText is not null && message != action)
                {
                    if (actionHint is null)
                    {
                        actionHint = NativeTheme.Body(message, NativeTheme.Muted);
                        actionHint.FontSize = 13;
                        actionHint.AutomationId = $"creation-budget-action-{Token(projectedBudget.BudgetId)}";
                        budgetText.Add(actionHint);
                    }
                    else actionHint.Text = message;
                }
                else if (actionHint is not null)
                {
                    budgetText?.Remove(actionHint);
                    actionHint = null;
                }
                if (budgetInteraction is not null)
                    SemanticProperties.SetDescription(budgetInteraction,
                        $"{budgetLabel}. {amount}. " + (budget.IsExact ? $"{detail}. " : string.Empty) + message);
            }
            Border budgetCard = CreationNavigationRow($"{budgetLabel} · {amount}",
                budget.IsExact ? detail : null, async () =>
                {
                    if (displayed.Profile?.Created != false
                        || !Coordinator.IsCreationFinalizationDisplayCurrent(displayed))
                    {
                        var current = Coordinator.State;
                        if (displayed.Profile?.Created == false && current.Profile?.Created == false
                            && displayed.WorkspaceId is not null && current.WorkspaceId == displayed.WorkspaceId
                            && displayed.DisplayOwnerContext is { IsValid: true } owner
                            && displayed.Session.OwnerContext == owner
                            && current.DisplayOwnerContext == owner && current.Session.OwnerContext == owner
                            && current.ActiveTabId == displayed.ActiveTabId
                            && current.ActiveActionId == displayed.ActiveActionId
                            && current.ActiveSectionId == displayed.ActiveSectionId
                            && appearance == _creationDashboardAppearanceGeneration
                            && _creationDashboardRouteReadyLifetime is { IsCancellationRequested: false }
                            && IsCurrentCreationDashboardPage()
                            && Coordinator.IsCreationFinalizationDisplayCurrent(current))
                        {
                            // Re-evaluate only this still-admitted dashboard. Never
                            // invoke or rebind the route captured by the stale row.
                            ShowAction(PhoneStrings.Get("Checking", "Checking"));
                            RequestCreationAuthorityRefresh();
                        }
                        else
                            ShowAction(PhoneStrings.Get("CreationBudgetsUnavailable",
                                "Your available points could not be determined. Reopen the runner and try again."));
                        return;
                    }
                    ShowAction(route?.CanOpen == true
                        ? CreationFlowStrings.Get("Qualities.Review.OpeningNext", "Opening the next step…")
                        : PhoneStrings.Get("Checking", "Checking"));
                    try
                    {
                        if (route?.CanOpen == true)
                            await route.OpenBudgetAsync(projectedBudget.BudgetId);
                        else
                        {
                            // Read-only recovery, not fabricated points or an automatic
                            // allocation. Do not cancel projections already in flight.
                            if (_creationProjection?.Progress.HasLoading == true)
                                RequestCreationAuthorityRefresh();
                            else RetryCreationProjection();
                            await DisplayAlertAsync(budgetLabel,
                                CreationAllocationStrings.Get("Budget.Refreshing",
                                    "Checking this budget again. Finish priorities and metatype first; then review the matching creation step. No points or choices have been changed.")
                                + (route is { Detail.Length: > 0 } ? $"\n\n{route.Detail}" : string.Empty), "OK");
                        }
                    }
                    finally
                    {
                        ShowAction(action);
                    }
                }, enabled: true, automationId: $"creation-budget-open-{Token(projectedBudget.BudgetId)}");
            // One flat list rather than a card and repeated instruction for
            // every ledger. Reuse the same native button and press lease: the
            // entire row remains accessible and follows the admitted route.
            budgetCard.StrokeThickness = 0;
            budgetCard.Padding = new Thickness(14, 8);
            Grid budgetRow = (Grid)budgetCard.Content!;
            budgetRow.MinimumHeightRequest = 48;
            budgetText = budgetRow.Children.OfType<VerticalStackLayout>().Single();
            Button interaction = budgetRow.Children.OfType<Button>().Single();
            budgetInteraction = interaction;
            string accessibleCopy = $"{budgetLabel}. {amount}. "
                + (budget.IsExact ? $"{detail}. " : string.Empty) + action;
            SemanticProperties.SetDescription(budgetCard, accessibleCopy);
            SemanticProperties.SetDescription(interaction, accessibleCopy);
            budgetCard.AutomationId = $"creation-budget-{Token(projectedBudget.BudgetId)}";
            if (ribbon.Count > 0)
                ribbon.Add(NativeTheme.WithColors(new BoxView { Color = NativeTheme.Line, HeightRequest = 1,
                    Margin = new Thickness(14, 0), InputTransparent = true }, global::Microsoft.Maui.Controls.BoxView.ColorProperty));
            ribbon.Add(budgetCard);
        }
        if (ribbon.Count == 0) return;
        _body.Insert(index++, NativeTheme.Eyebrow(PhoneStrings.Get("CreationBudgets", "Budgets")));
        if (hasInexactBudget)
        {
            // Use effective typed values, not conservative overview placeholders.
            Label status = NativeTheme.Body(CreationAllocationStrings.Get("Budget.NeedsChoices",
                "Some budgets need more choices. Tap a budget to continue."));
            status.AutomationId = "creation-budget-status";
            _body.Insert(index++, status);
        }
        _body.Insert(index, NativeTheme.Card(ribbon, new Thickness(0)));
    }

    private IReadOnlyDictionary<string, CreationBudgetRoute> AddWizardStages(
        CharacterCreationWizardSnapshot snapshot,
        CreationDashboardAuthorityProjection? projection,
        CharacterCreationFoundationResult<CharacterCreationPrerequisiteState>? prerequisite,
        CharacterCreationFoundationResult<CharacterCreationAttributesState>? attributes,
        CharacterCreationFoundationResult<CharacterCreationSkillsState>? skills,
        CharacterCreationContactsInteractionLoadResult? creationContacts,
        CharacterCreationResourcesInteractionLoadResult? creationResources,
        CreationDashboardRenderReadiness readiness)
    {
        Dictionary<string, CreationBudgetRoute> routes = new(StringComparer.Ordinal);
        CreationBudgetRoute finalization = CreationFinalizationReviewRoute();
        foreach (CharacterCreationWizardStageState stage in snapshot.Steps)
        {
            if (!BuildPageUiProjection.ShowCreationStage(snapshot, stage))
                continue;

            // The build method has one canonical route above the generated stage list.  Core
            // snapshots may include or omit a method step, but the phone surface must never
            // duplicate its automation identity or present two competing method editors.
            if (string.Equals(
                    stage.StepId,
                    CharacterCreationWizardStepIds.Method,
                    StringComparison.Ordinal))
            {
                continue;
            }

            bool foundation = IsFoundationStage(stage.StepId);
            bool basicsStage = string.Equals(
                stage.StepId,
                CharacterCreationWizardStepIds.Basics,
                StringComparison.Ordinal);
            bool canOpenBasics = basicsStage
                                 && stage.IsAvailable
                                 && Coordinator.State.Profile?.Created == false;
            bool lifeModuleStep = string.Equals(
                stage.StepId,
                CharacterCreationWizardStepIds.LifeModules,
                StringComparison.Ordinal);
            bool lifeModuleOrigin = lifeModuleStep && stage.IsAvailable
                && Coordinator.CanOpenSr5LifeModuleOrigin();
            bool priorityPrerequisite = IsPrerequisiteStage(stage.StepId, snapshot.BuildMethod);
            bool canOpenFoundation = foundation
                                     && !lifeModuleStep
                                     && stage.IsAvailable
                                     && HasAuthoritativeFoundationOptions();
            bool canOpenPrerequisite = priorityPrerequisite
                                       && stage.IsAvailable
                                       && HasAuthoritativePrerequisiteOptions(prerequisite);
            bool attributeStage = string.Equals(
                stage.StepId,
                CharacterCreationWizardStepIds.Attributes,
                StringComparison.Ordinal);
            bool canOpenAttributes = attributeStage && BuildPageUiProjection.CanOpenExactTypedCreationStage(
                stage,
                CharacterCreationWizardStepIds.Attributes,
                readiness.Attributes);
            bool skillStage = string.Equals(stage.StepId, CharacterCreationWizardStepIds.Skills, StringComparison.Ordinal);
            bool canOpenSkills = skillStage && BuildPageUiProjection.CanOpenExactTypedCreationStage(
                stage,
                CharacterCreationWizardStepIds.Skills,
                readiness.Skills);
            // A known fresh snapshot follows its actual dependency blockers.
            // Unknown state can offer a neutral check without claiming history.
            // The owner-bound read on tap still decides recovery eligibility.
            var skillsRecovery = BuildPageUiProjection.SkillsRecovery(skills);
            bool canCheckSkillsReReview = skillStage && readiness.Attributes
                && skillsRecovery.CanCheck(canOpenSkills);
            bool qualitiesStage = string.Equals(
                stage.StepId,
                CharacterCreationWizardStepIds.Qualities,
                StringComparison.Ordinal);
            bool canOpenQualities = qualitiesStage && BuildPageUiProjection.CanOpenExactTypedCreationStage(
                stage, CharacterCreationWizardStepIds.Qualities, readiness.Qualities);
            bool magicResonanceStage = string.Equals(
                stage.StepId,
                CharacterCreationWizardStepIds.MagicResonance,
                StringComparison.Ordinal);
            if (magicResonanceStage && readiness.MagicResonance
                && snapshot.RulesetId == "sr5"
                && snapshot.BuildMethod is CharacterCreationBuildMethods.Priority or CharacterCreationBuildMethods.SumToTen
                && BuildPageUiProjection.IsEmptyMundaneStage(stage, Coordinator.State.CreationMagicResonanceEditor))
                continue;
            bool canOpenMagicResonance = magicResonanceStage && BuildPageUiProjection.CanOpenExactTypedCreationStage(
                stage, CharacterCreationWizardStepIds.MagicResonance, readiness.MagicResonance);
            bool canCheckMagicReReview = magicResonanceStage && !canOpenMagicResonance && readiness.Attributes;
            bool contactsStage = IsContactsStage(stage.StepId);
            bool canOpenContacts = contactsStage && BuildPageUiProjection.CanOpenExactTypedCreationStage(
                stage,
                CharacterCreationWizardStepIds.ContactsLifestyles,
                readiness.Contacts);
            CreationBudgetRoute? contactsPrerequisite = contactsStage && !canOpenContacts
                ? CreationContactsPrerequisiteRoute(snapshot, creationContacts, routes,
                    readiness.Resources && creationResources?.State?.PendingDraft is not null)
                : null;
            bool resourcesStage = IsResourcesStage(stage.StepId);
            bool canOpenResources = resourcesStage && BuildPageUiProjection.CanOpenExactTypedCreationStage(
                stage,
                CharacterCreationWizardStepIds.Resources,
                readiness.Resources);
            bool identityStage = string.Equals(
                stage.StepId,
                CharacterCreationWizardStepIds.IdentityStory,
                StringComparison.Ordinal);
            CreationIdentityRouteState? identityRoute = identityStage
                ? BuildPageUiProjection.CreationIdentityRoute(stage.Blockers)
                : null;
            bool reviewStage = string.Equals(stage.StepId, CharacterCreationWizardStepIds.Review, StringComparison.Ordinal);
            bool canOpenReview = reviewStage && finalization.CanOpen;
            bool canOpen = canOpenBasics || lifeModuleOrigin || canOpenFoundation || canOpenPrerequisite || canOpenAttributes
                           || canOpenSkills || canCheckSkillsReReview || canOpenQualities || canOpenMagicResonance || canCheckMagicReReview
                           || canOpenContacts || contactsPrerequisite is not null || canOpenResources || identityRoute?.IsEnabled == true
                           || canOpenReview;
            bool projectionBoundStage =
                priorityPrerequisite || attributeStage || skillStage || contactsStage || resourcesStage;
            string? projectionBlocker = ProjectionStageBlocker(
                projection,
                priorityPrerequisite,
                attributeStage,
                skillStage,
                contactsStage,
                resourcesStage);
            bool savePrioritiesFirst = !canOpen
                && IsUnsavedPriorityAllocationStage(snapshot, stage, projection);
            Func<Task> selected = canOpenReview
                ? finalization.Open
                : canOpenBasics
                ? OpenCreationBasicsAsync
                : lifeModuleOrigin
                ? OpenSr5LifeModuleOriginAsync
                : canOpenResources
                ? () => OpenCreationResourcesAsync(creationResources!.State!)
                : canOpenPrerequisite
                ? () => OpenCreationPrerequisiteAsync(prerequisite!.Value!)
                : canOpenAttributes
                    ? () => OpenCreationAttributesAsync(attributes!.Value!)
                : canOpenSkills
                    ? () => OpenCreationSkillsAsync(skills!.Value!)
                : canCheckSkillsReReview
                    ? OpenCreationSkillsReReviewAsync
                : canOpenQualities
                    ? OpenCreationQualitiesAsync
                : canOpenMagicResonance
                    ? OpenCreationMagicResonanceAsync
                : canCheckMagicReReview
                    ? OpenCreationMagicReReviewAsync
                : canOpenContacts
                    ? () => OpenCreationContactsAsync(creationContacts!.State!)
                : contactsPrerequisite is not null
                    ? contactsPrerequisite.Open
                : canOpenFoundation
                    ? OpenCreationFoundationAsync
                    : () => Task.CompletedTask;
            string detail = reviewStage
                ? finalization.Detail
                : canOpenBasics
                ? CreationAllocationStrings.BasicsSummary
                : identityStage
                ? CreationFlowStrings.DashboardBlocker(identityRoute!.Blocker)
                : lifeModuleOrigin
                ? PhoneStrings.Get("CreationOriginNext", "Read the chapter, review its effects, then continue.")
                : canOpenResources
                ? CreationResourcesStageDetail(creationResources!.State!)
                : canOpenPrerequisite
                ? PrerequisiteStageDetail(prerequisite!.Value!)
                : canOpenAttributes
                    ? AttributeStageDetail(attributes!.Value!)
                : canOpenSkills
                    ? SkillsStageDetail(skills!.Value!)
                : canCheckSkillsReReview
                    ? BuildPageUiProjection.SkillsRecoveryLabel(skillsRecovery)
                : canOpenQualities
                    ? QualitiesStageDetail(Coordinator.State.CreationQualities!)
                : canOpenMagicResonance
                    ? MagicResonanceStageDetail(
                        Coordinator.State.CreationMagicResonanceEditor!)
                : canCheckMagicReReview
                    ? CreationMagicReReviewPage.Text("Title", "Review saved Magic choices")
                : canOpenContacts
                    ? CreationContactsStageDetail(creationContacts!.State!)
                : contactsPrerequisite is not null
                    ? contactsPrerequisite.Detail
                : canOpenFoundation
                    ? PhoneStrings.Get("CreationFoundationNext", "Choose a metatype and nationality.")
                    : savePrioritiesFirst
                        ? CreationFlowStrings.DashboardSavePrioritiesFirst
                    : projectionBoundStage && !string.IsNullOrWhiteSpace(projectionBlocker)
                        ? CreationFlowStrings.DashboardBlocker(projectionBlocker)
                    : priorityPrerequisite && prerequisite is not null
                        ? CreationFlowStrings.DashboardBlocker(prerequisite.Blockers.FirstOrDefault()
                          ?? prerequisite.Value?.Blockers.FirstOrDefault()
                          ?? "creation-prerequisite-authority-unavailable")
                    : contactsStage
                        ? creationContacts is { Outcome: CharacterCreationContactOutcomes.Available, State: { } pendingContacts }
                            && CreationContactsPhoneAuthority.IsBound(pendingContacts, Coordinator.State)
                            && pendingContacts.Blockers.Contains(CharacterCreationContactsBlockers.BudgetAuthorityRequired)
                            ? CreationFlowStrings.Get("Contacts.NeedsReview",
                                "Contact points are not ready. Review and save the earlier creation steps before adding contacts.")
                            : CreationFlowStrings.DashboardBlocker("creation-contacts-authority-load-failed")
                    : BuildPageUiProjection.CompletedCreationStageNeedsReload(stage,
                        attributeStage ? readiness.Attributes : readiness.Skills)
                        ? CreationFlowStrings.DashboardBlocker("creation-authority-refresh-required")
                        : HumanizeStatus(stage.Status);
            if (stage.Blockers.Count > 0
                && !savePrioritiesFirst
                && !canOpenAttributes
                && !canOpenSkills
                && !canCheckSkillsReReview
                && !canOpenQualities
                && !canOpenMagicResonance
                && !canCheckMagicReReview
                && !canOpenContacts
                && !canOpenResources
                && !canOpenReview)
            {
                // When the row already explains a blocker, add only a distinct, actionable hint.
                string? guidance = projectionBoundStage && !string.IsNullOrWhiteSpace(projectionBlocker)
                    ? CreationFlowStrings.SpecificDashboardBlocker(stage.Blockers[0])
                    : CreationFlowStrings.DashboardBlocker(stage.Blockers[0]);
                if (!string.IsNullOrEmpty(guidance) && !string.Equals(detail, guidance, StringComparison.Ordinal))
                    detail += $" · {guidance}";
            }
            if (canOpen && !CurrentPhoneWizardScope.CoversCreationStage(
                    stage.StepId, snapshot.RulesetId, snapshot.BuildMethod,
                    canOpenAttributes ? attributes!.Value : null))
                detail = CurrentPhoneWizardScope.MarkExperimental(detail);
            // A section hint belongs only to the admitted ordinary editor.
            // Recovery and prerequisite fallbacks keep their own destination.
            routes[stage.StepId] = new(contactsPrerequisite?.Title ?? StageLabel(snapshot, stage.StepId), detail, canOpen, selected,
                contactsStage ? stage.Blockers.Concat(creationContacts?.Blockers ?? [])
                    .Distinct(StringComparer.Ordinal).ToArray() : stage.Blockers,
                canOpenAttributes ? budgetId => OpenCreationAttributesAsync(attributes!.Value!, budgetId)
                : canOpenMagicResonance ? budgetId => OpenCreationMagicResonanceAsync(budgetId) : null,
                SkillsRecovery: skillStage ? skillsRecovery : null);
            Border row = CreationNavigationRow(
                StageLabel(snapshot, stage.StepId),
                detail,
                selected,
                enabled: canOpen,
                automationId: $"creation-stage-{Token(stage.StepId)}",
                missingRequired: IsMissingRequiredCreationChoice(stage.StepId));
            _body.Add(row);
            if (contactsStage)
            {
                // Opening a fresh read is separate from the legacy stage's edit
                // readiness. The Contacts page admits V4 replacement independently.
                if (!canOpenContacts) _body.Add(CreationSavedContactsRow());
                _body.Add(CreationLifestylesRecoveryRow());
            }
            if (resourcesStage)
            {
                // Gear is a Resources substep, not a Contacts prerequisite the
                // player should have to discover. Opening still requires the
                // current committed Resources draft; Gear loads fresh authority.
                CreationBudgetRoute gear = CreationGearRoute(creationResources, readiness.Resources);
                _body.Add(CreationNavigationRow(gear.Title, gear.Detail, gear.Open,
                    enabled: gear.CanOpen, automationId: "creation-stage-gear"));
            }
        }
        return routes;
    }

    private Border CreationSavedContactsRow()
    {
        CharacterOverviewState displayed = Coordinator.State;
        long render = _dossierRenderGeneration;
        long appearance = CaptureAppearanceGeneration();
        bool current = displayed.Profile?.Created == false
            && Coordinator.IsCreationFinalizationDisplayCurrent(displayed)
            && Coordinator.CanDisplayCreationPurchase(displayed);
        // Navigation grants only a fresh owner-bound read. It does not mark the
        // old Contacts projection editable or lend read-only observer authority.
        return CreationNavigationRow(
            CreationFlowStrings.Get("Contacts.Heading", "Contacts"),
            "Open and review saved contacts.",
            () => current && render == _dossierRenderGeneration
                && IsCurrentAppearanceGeneration(appearance) && IsCurrentCreationDashboardPage()
                && Navigation.ModalStack.Count == 0
                && Coordinator.IsCreationFinalizationDisplayCurrent(displayed)
                && Coordinator.CanDisplayCreationPurchase(displayed)
                    ? Navigation.PushAsync(new CreationContactsPage(Coordinator))
                    : Task.CompletedTask,
            enabled: current, automationId: "creation-stage-saved-contacts");
    }

    private Border CreationLifestylesRecoveryRow()
    {
        CharacterOverviewState displayed = Coordinator.State;
        long render = _dossierRenderGeneration;
        long appearance = CaptureAppearanceGeneration();
        bool current = displayed.Profile?.Created == false
            && Coordinator.IsCreationFinalizationDisplayCurrent(displayed)
            && Coordinator.CanDisplayCreationPurchase(displayed);
        // This entry admits only a fresh read. It never lends Contacts authority,
        // marks a stage ready, or constructs an editor from failed projection data.
        return CreationNavigationRow(
            CreationFlowStrings.Get("Lifestyles.Heading", "Lifestyles"),
            WizardStrings.Get("Creation.Dashboard.LifestylesRecovery",
                "Open or reload lifestyle choices."),
            () => current && render == _dossierRenderGeneration
                && IsCurrentAppearanceGeneration(appearance) && IsCurrentCreationDashboardPage()
                && Navigation.ModalStack.Count == 0
                && Coordinator.IsCreationFinalizationDisplayCurrent(displayed)
                && Coordinator.CanDisplayCreationPurchase(displayed)
                    ? Navigation.PushAsync(new CreationLifestylesPage(Coordinator))
                    : Task.CompletedTask,
            enabled: current, automationId: "creation-stage-lifestyles");
    }

    private CreationBudgetRoute CreationGearRoute(
        CharacterCreationResourcesInteractionLoadResult? resources,
        bool resourcesReady)
    {
        CharacterOverviewState displayed = Coordinator.State;
        long generation = _dossierRenderGeneration;
        bool current = resourcesReady && resources is
            { Outcome: CharacterCreationResourcesOutcomes.Available, State: { } state }
            && CreationResourcesPhoneAuthority.IsReady(state, displayed);
        bool saved = current && resources!.State!.PendingDraft is not null;
        bool canOpen = saved && _gearPresenter is not null && _overviewPresenter is not null;
        string detail = canOpen
            ? CurrentPhoneWizardScope.MarkExperimental(CreationFlowStrings.Get(
                "Gear.StageSummary", "Choose equipment using your saved resources."))
            : current && !saved
                ? CreationFlowStrings.Get("Gear.SaveResourcesFirst", "Review and save Resources before choosing equipment.")
                : CreationFlowStrings.Get("Gear.RouteUnavailable", "Equipment is not ready. Check Resources first.");
        return new(AndroidSurfaceStrings.Resolve()["Gear.PageTitle"], detail, canOpen,
            () => canOpen && generation == _dossierRenderGeneration
                && Coordinator.IsCreationFinalizationDisplayCurrent(displayed)
                ? Navigation.PushAsync(new CreationGearPage(Coordinator, _gearPresenter!, _overviewPresenter!))
                : Task.CompletedTask, []);
    }

    private CreationBudgetRoute? CreationContactsPrerequisiteRoute(
        CharacterCreationWizardSnapshot snapshot,
        CharacterCreationContactsInteractionLoadResult? contacts,
        IReadOnlyDictionary<string, CreationBudgetRoute> routes,
        bool resourcesSaved)
    {
        var displayed = Coordinator.State;
        // An absent optional domain can be safe for finalization without being
        // editable. Only Core's current denial and required-step blockers may
        // direct the user elsewhere; no points, drafts or readiness are invented.
        if (contacts is not { Outcome: CharacterCreationContactOutcomes.Available, State: { } state }
            || !CreationContactsPhoneAuthority.IsBound(state, displayed)
            || !state.Blockers.Contains(CharacterCreationContactsBlockers.BudgetAuthorityRequired)) return null;
        foreach (string blocker in snapshot.CompletionBlockers)
        {
            string? step = blocker switch
            {
                CharacterCreationFinalizationBlockers.AttributesDraftRequired => CharacterCreationWizardStepIds.Attributes,
                CharacterCreationFinalizationBlockers.SkillsDraftRequired => CharacterCreationWizardStepIds.Skills,
                CharacterCreationFinalizationBlockers.QualitiesDraftRequired => CharacterCreationWizardStepIds.Qualities,
                CharacterCreationFinalizationBlockers.MagicResonanceDraftRequired => CharacterCreationWizardStepIds.MagicResonance,
                CharacterCreationFinalizationBlockers.ResourcesDraftRequired => CharacterCreationWizardStepIds.Resources,
                _ => null
            };
            CreationBudgetRoute? destination = step is not null ? routes.GetValueOrDefault(step) : null;
            // Resources can be editable before its allocation has been saved.
            // Gear requires that committed draft; sorted blocker order must not
            // send the user past Resources into an unbound Gear page.
            if (blocker == CharacterCreationFinalizationBlockers.GearDraftRequired
                && resourcesSaved && _gearPresenter is not null && _overviewPresenter is not null)
                destination = new(AndroidSurfaceStrings.Resolve()["Gear.PageTitle"], string.Empty, true,
                    () => Navigation.PushAsync(new CreationGearPage(Coordinator, _gearPresenter, _overviewPresenter)), []);
            if (destination?.CanOpen != true) continue;
            var admitted = destination;
            return new(admitted.Title,
                CreationFlowStrings.Get("Contacts.PointsPending", "Contact points need your saved creation choices.")
                    + " " + CreationFlowStrings.FinalizationBlocker(blocker),
                true, () => Coordinator.IsCreationFinalizationDisplayCurrent(displayed)
                    ? admitted.Open() : Task.CompletedTask, state.Blockers);
        }
        return null;
    }

    private void AddCompletionBlockers(CharacterCreationWizardSnapshot snapshot, HashSet<string> shownWarnings)
    {
        string[] messages = snapshot.CompletionBlockers.Select(CreationFlowStrings.DashboardBlocker)
            .Where(shownWarnings.Add).ToArray();
        // Already-shown guidance needs no second card. Exact codes are also
        // retained in the dashboard's technical details for this render.
        if (messages.Length == 0)
            return;

        CharacterOverviewState displayed = Coordinator.State;
        long generation = _dossierRenderGeneration;
        VerticalStackLayout blockers = new() { Spacing = 6 };
        blockers.Add(NativeTheme.Eyebrow(CreationFlowStrings.Get(
            "Finalization.BeforeFinish", "Before you can finish")));
        foreach (string message in messages)
            blockers.Add(NativeTheme.Body(message, NativeTheme.Danger));
        Border card = NativeTheme.Card(blockers);
        card.AutomationId = "creation-wizard-blockers";
        VerticalStackLayout diagnostics = new()
        {
            Spacing = 6, IsVisible = false, AutomationId = "creation-wizard-blockers-details"
        };
        foreach (string code in snapshot.CompletionBlockers.Distinct(StringComparer.Ordinal))
            diagnostics.Add(NativeTheme.Body(code, NativeTheme.Muted));
        Button details = NativeTheme.SecondaryButton(CreationFlowStrings.Get(
            "Qualities.ShowDetails", "Show technical details"));
        details.AutomationId = "creation-wizard-blockers-details-toggle";
        details.Clicked += (_, _) =>
        {
            if (generation != _dossierRenderGeneration || !ReferenceEquals(card.Parent, _body)
                || !Coordinator.IsCreationFinalizationDisplayCurrent(displayed))
                return;
            diagnostics.IsVisible = !diagnostics.IsVisible;
            details.Text = diagnostics.IsVisible
                ? CreationFlowStrings.Get("Qualities.HideDetails", "Hide technical details")
                : CreationFlowStrings.Get("Qualities.ShowDetails", "Show technical details");
        };
        if (NativeTheme.TechnicalDetailsEnabled)
        {
            blockers.Add(details);
            blockers.Add(diagnostics);
        }
        _body.Add(card);
    }

    private void AddLegalNextSteps(
        CharacterCreationWizardSnapshot snapshot,
        CreationDashboardRenderReadiness readiness,
        IReadOnlyDictionary<string, CreationBudgetRoute> routes,
        CreationBudgetRoute methodRoute)
    {
        CreationBudgetRoute? skillsRoute = routes.GetValueOrDefault(CharacterCreationWizardStepIds.Skills);
        var skillsRecovery = skillsRoute?.SkillsRecovery ?? new CreationSkillsDashboardRecovery(null);
        if (!readiness.Skills
            && skillsRoute?.CanOpen != true
            && skillsRecovery.CanCheck(canOpenSkills: false)
            && snapshot.Steps.Any(stage => stage.StepId == CharacterCreationWizardStepIds.Skills))
        {
            // This opens a separate read-only recovery check, never the blocked
            // ordinary Skills editor. Core decides whether history is reviewable.
            _body.Add(CreationNavigationRow(BuildPageUiProjection.SkillsRecoveryLabel(skillsRecovery), null,
                OpenCreationSkillsReReviewAsync, enabled: true, automationId: "creation-skills-rereview-open"));
        }
        CharacterCreationWizardStageState? active = snapshot.Steps.FirstOrDefault(stage =>
            string.Equals(stage.StepId, snapshot.ActiveStepId, StringComparison.Ordinal));
        string[] candidateIds = new[] { snapshot.ActiveStepId }
            .Concat(active?.LegalNextStepIds ?? [])
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (candidateIds.Length == 0)
        {
            return;
        }

        foreach (string stepId in candidateIds)
        {
            CharacterCreationWizardStageState? stage = snapshot.Steps.FirstOrDefault(candidate =>
                string.Equals(candidate.StepId, stepId, StringComparison.Ordinal));
            if (stage is null)
            {
                continue;
            }

            // Use the same render-local authority, callback and scope label as
            // the stage cards. A second route table previously forgot Method.
            // The post-create AttributeEditRequest path must never serve as a wizard fallback.
            CreationBudgetRoute? route = stepId == CharacterCreationWizardStepIds.Method
                ? methodRoute
                : routes.GetValueOrDefault(stepId);
            if (route?.CanOpen != true) continue;
            // Append one direct continuation after the ordinary actions so a
            // newly ready recommendation cannot move their tap targets.
            _body.Add(CreationNavigationRow(
                PhoneStrings.Get("CreationContinue", "Continue") + " · " + StageLabel(snapshot, stage.StepId),
                route.Detail,
                route.Open,
                enabled: true,
                $"creation-next-{Token(stepId)}"));
            break;
        }
    }

    // Copy only: Core's missing drafts and the current editable method distinguish
    // the initial dependency from a load failure. Keep all other guidance intact.
    private bool IsUnsavedPriorityAllocationStage(
        CharacterCreationWizardSnapshot snapshot,
        CharacterCreationWizardStageState stage,
        CreationDashboardAuthorityProjection? projection)
    {
        string? missingDraft = stage.StepId switch
        {
            CharacterCreationWizardStepIds.Attributes => CharacterCreationFinalizationBlockers.AttributesDraftRequired,
            CharacterCreationWizardStepIds.Skills => CharacterCreationFinalizationBlockers.SkillsDraftRequired,
            _ => null
        };
        return missingDraft is not null
            && snapshot.RulesetId == "sr5"
            && snapshot.BuildMethod is (CharacterCreationBuildMethods.Priority or CharacterCreationBuildMethods.SumToTen)
            && projection is not null && projection.Binding.Matches(Coordinator.State, snapshot)
            && projection.Progress.Prerequisite == CreationDashboardAuthorityPhaseState.Ready
            && projection.Progress.Attributes == CreationDashboardAuthorityPhaseState.Ready
            && projection.Progress.Skills == CreationDashboardAuthorityPhaseState.Ready
            && projection.PrerequisiteFailureReason is null
            && projection.AttributesFailureReason is null && projection.SkillsFailureReason is null
            && HasAuthoritativePrerequisiteOptions(projection.Prerequisite)
            && projection.Prerequisite!.Value!.PendingDraft is null
            && projection.Prerequisite.Blockers.Count == 0 && projection.Prerequisite.Value.Blockers.Count == 0
            && projection.Attributes is { Outcome: CharacterCreationFoundationOutcomes.Blocked, Value: null } attributes
            && attributes.Blockers.SequenceEqual([CharacterCreationAttributesBlockers.WorkspaceUnavailable])
            && projection.Skills is { Outcome: CharacterCreationFoundationOutcomes.Blocked, Value: null } skills
            && skills.Blockers.SequenceEqual([CharacterCreationSkillsBlockers.WorkspaceUnavailable])
            && !snapshot.Steps.Any(candidate => candidate.StepId is
                    (CharacterCreationWizardStepIds.Attributes or CharacterCreationWizardStepIds.Skills)
                && (candidate.IsComplete || candidate.Status == CharacterCreationWizardStepStatuses.Complete))
            && stage.Blockers.SequenceEqual([missingDraft]);
    }

    private static string? ProjectionStageBlocker(
        CreationDashboardAuthorityProjection? projection,
        bool prerequisiteStage,
        bool attributeStage,
        bool skillStage,
        bool contactsStage,
        bool resourcesStage)
    {
        if (projection is null)
            return "creation-authority-loading";
        if (prerequisiteStage)
        {
            return projection.Progress.Prerequisite switch
            {
                CreationDashboardAuthorityPhaseState.Loading => "creation-authority-loading",
                CreationDashboardAuthorityPhaseState.Failed => projection.PrerequisiteFailureReason
                    ?? "creation-prerequisite-authority-load-failed",
                _ => null
            };
        }
        if (attributeStage)
        {
            return projection.Progress.Attributes switch
            {
                CreationDashboardAuthorityPhaseState.Loading => "creation-authority-loading",
                CreationDashboardAuthorityPhaseState.Failed => projection.AttributesFailureReason
                    ?? "creation-attributes-authority-load-failed",
                _ => projection.Attributes?.Blockers.FirstOrDefault()
                    ?? projection.Attributes?.Value?.Blockers.FirstOrDefault()
            };
        }
        if (skillStage)
        {
            return projection.Progress.Skills switch
            {
                CreationDashboardAuthorityPhaseState.Loading => "creation-authority-loading",
                CreationDashboardAuthorityPhaseState.Failed => projection.SkillsFailureReason
                    ?? "creation-skills-authority-load-failed",
                _ => projection.Skills?.Blockers.FirstOrDefault()
                    ?? projection.Skills?.Value?.Blockers.FirstOrDefault()
            };
        }
        if (contactsStage)
        {
            return projection.Progress.Contacts switch
            {
                CreationDashboardAuthorityPhaseState.Loading => "creation-authority-loading",
                CreationDashboardAuthorityPhaseState.Failed => projection.ContactsFailureReason
                    ?? "creation-contacts-authority-load-failed",
                _ => null
            };
        }
        if (resourcesStage)
        {
            return BuildPageUiProjection.CreationResourcesStageBlocker(projection);
        }
        return null;
    }

    private bool HasAuthoritativeFoundationOptions()
        => Coordinator.State.Profile?.Created == false
           && Coordinator.State.WorkspaceId is { } workspaceId
           && Coordinator.State.CreationFoundation is { } foundation
           && !foundation.CharacterCreated
           && foundation.Binding.WorkspaceId == workspaceId
           && foundation.Binding.ContentRevision == Coordinator.State.ContentRevision
           && foundation.Binding.SavedRevision == Coordinator.State.SavedRevision
           && foundation.MetatypeOptions.Count > 0
           && foundation.NationalityOptions.Count > 0;

    private bool HasAuthoritativePrerequisiteOptions(
        CharacterCreationFoundationResult<CharacterCreationPrerequisiteState>? result)
        => result is
           {
               Outcome: CharacterCreationFoundationOutcomes.Success,
               Value: { } state
           }
           && Coordinator.IsCreationPrerequisiteStateCurrent(state)
           && CreationPrerequisitePhoneAuthority.IsReady(state, Coordinator.State);

    private bool HasAuthoritativeAttributes(
        CharacterCreationFoundationResult<CharacterCreationAttributesState>? result)
        => result is
           {
               Outcome: CharacterCreationFoundationOutcomes.Success,
               Value: { } state
           }
           && Coordinator.IsCreationAttributesStateCurrent(state)
           && CreationAttributesPhoneAuthority.IsReady(state, Coordinator.State);

    private bool HasAuthoritativeSkills(
        CharacterCreationFoundationResult<CharacterCreationSkillsState>? result)
        => result is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } state }
           && Coordinator.IsCreationSkillsStateCurrent(state)
           && CreationSkillsPhoneAuthority.IsReady(state, Coordinator.State);

    private bool HasAuthoritativeQualities()
        => Coordinator.State.CreationQualities is { } state
           && CreationQualitiesPhoneAuthority.IsReady(state, Coordinator.State);

    private bool HasAuthoritativeMagicResonance()
        => Coordinator.State.CreationMagicResonance is { } core
           && Coordinator.State.CreationMagicResonanceEditor is { } editor
           && CreationMagicResonancePhoneAuthority.IsReady(
               core,
               editor,
               Coordinator.State);

    private bool HasAuthoritativeCreationContacts(
        CharacterCreationContactsInteractionLoadResult? result)
        => result is
           {
               Outcome: CharacterCreationContactOutcomes.Available,
               State: { } state
           }
           && CreationContactsPhoneAuthority.IsReady(state, Coordinator.State);

    private bool HasAuthoritativeResources(
        CharacterCreationResourcesInteractionLoadResult? result)
        => BuildPageUiProjection.HasExactTypedResourcesAuthority(result, Coordinator.State);

    private static bool IsPrerequisiteStage(string stepId, string buildMethod)
        => string.Equals(stepId, CharacterCreationWizardStepIds.Method, StringComparison.Ordinal)
           && buildMethod is (CharacterCreationBuildMethods.Priority
               or CharacterCreationBuildMethods.SumToTen);

    private static bool IsFoundationStage(string stepId)
        => string.Equals(stepId, CharacterCreationWizardStepIds.Foundation, StringComparison.Ordinal)
           || string.Equals(stepId, CharacterCreationWizardStepIds.LifeModules, StringComparison.Ordinal);

    private static bool IsContactsStage(string stepId)
        => string.Equals(
            stepId,
            CharacterCreationWizardStepIds.ContactsLifestyles,
            StringComparison.Ordinal);

    private static bool IsResourcesStage(string stepId)
        => string.Equals(stepId, CharacterCreationWizardStepIds.Resources, StringComparison.Ordinal);

    private Task OpenCreationFoundationAsync()
        => Navigation.PushAsync(new CreationFoundationPage(Coordinator));

    private Task OpenCreationBasicsAsync()
        => Navigation.PushAsync(new CreationBasicsPage(Coordinator));

    private void UpdateCreationRulesMenu()
    {
        if (_creationRules is not null) ToolbarItems.Remove(_creationRules);
        _creationRules = null;
        if (Coordinator.State.Profile?.Created != false
            || Coordinator.State.CreationWizard?.Steps.Any(stage =>
                stage.StepId == CharacterCreationWizardStepIds.Basics && stage.IsAvailable) != true) return;
        var displayed = Coordinator.State;
        long appearance = CaptureAppearanceGeneration();
        long render = _dossierRenderGeneration;
        _creationRules = new ToolbarItem
        {
            Text = CreationAllocationStrings.Get("Basics.PageTitle", "Rules & sources"),
            AutomationId = "creation-rules-summary",
            Order = ToolbarItemOrder.Secondary,
            Command = new Command(async () => await RunAsync(async () =>
            {
                if (render != _dossierRenderGeneration || !IsCurrentAppearanceGeneration(appearance)
                    || !Coordinator.IsCreationFinalizationDisplayCurrent(displayed)) return;
                await OpenCreationBasicsAsync();
            }))
        };
        ToolbarItems.Add(_creationRules);
    }

    internal static string OriginLifeModuleFailureDetail(
        OriginDossierLifeModulePhoneResult result, AndroidSurfaceCopy copy, string fallback)
        => result.Blockers.Contains(OriginDossierLifeModulePhoneRuntime.SavedDraftUnreadable)
            ? copy["Origin.SavedDraftUnreadable"]
            : result.Blockers.FirstOrDefault() ?? copy[fallback];

    private async Task OpenSr5LifeModuleOriginAsync()
    {
#if ANDROID
        if (IPlatformApplication.Current?.Services.GetService<Chummer.Android.Platform.AndroidOriginChapterNotifications>() is { } chapterNotifications)
            await chapterNotifications.AskAtLifeModulesEntryAsync();
#endif
        // Core owns completion of the saved module sequence. A missing or stale
        // optional book timeline must not trap an otherwise admitted runner in
        // Origin.Start's pending-draft conflict. Opening the completion page
        // reloads current owner-bound Core authority; it does not finalize.
        if (Coordinator.CanOpenLifeModuleCompletion())
        {
            await Navigation.PushAsync(new LifeModuleCompletionPage(Coordinator,
                () => Navigation.PushAsync(new RetainedOriginBookPage(Coordinator))));
            return;
        }
        AndroidSurfaceCopy copy = AndroidSurfaceStrings.Resolve();
        OriginDossierLifeModulePhoneResult opened =
            await Coordinator.OpenSr5LifeModuleOriginAsync();
        if (opened.IsSuccess && opened.Completed && opened.StoryCheckpoint is { } savedStory)
        {
            if (Coordinator.CanOpenLifeModuleCompletion())
                await Navigation.PushAsync(new LifeModuleCompletionPage(Coordinator,
                    () => Navigation.PushAsync(new RetainedOriginBookPage(Coordinator))));
            else await Navigation.PushAsync(new RetainedOriginBookPage(Coordinator));
            return;
        }
        if (!opened.IsSuccess || opened.State is null)
        {
            await DisplayAlertAsync(
                copy["Origin.UnavailableTitle"],
                OriginLifeModuleFailureDetail(opened, copy, "Origin.UnavailableDetail"),
                copy["Common.Ok"]);
            return;
        }

        var decisionOwner = Coordinator.State.DisplayOwnerContext;
        long decisionAppearance = CaptureAppearanceGeneration();
        bool CurrentDecisionEntry() => IsCurrentAppearanceGeneration(decisionAppearance)
            && Coordinator.State.DisplayOwnerContext == decisionOwner;
        OriginBookReadingState? openingDetails = null;
        if (opened.StoryCheckpoint is { } opening)
        {
            try { openingDetails = await Coordinator.LoadOpeningStoryDetailsAsync(opening, CurrentDecisionEntry); }
            catch (Exception error) when (error is IOException or InvalidOperationException or OperationCanceledException
                or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        }
        if (!CurrentDecisionEntry()) return;
        var page = new OriginDossierLifeModuleDecisionPage(
            opened,
            CultureInfo.CurrentUICulture.Name,
            async (choiceId, answers) =>
            {
                OriginDossierLifeModulePhoneResult prepared =
                    await Coordinator.PrepareSr5LifeModuleOriginAsync(choiceId, followUpValues: answers);
                if (prepared.IsSuccess)
                    return prepared;
                await DisplayAlertAsync(
                    copy["Origin.PreviewUnavailableTitle"],
                    OriginLifeModuleFailureDetail(prepared, copy, "Origin.PreviewUnavailableDetail"),
                    copy["Common.Ok"]);
                return null;
            },
            async (choiceId, previewDigest) =>
            {
                OriginDossierLifeModulePhoneResult confirmed =
                    await Coordinator.ConfirmSr5LifeModuleOriginAsync(choiceId, previewDigest);
                if (confirmed.IsSuccess)
                    return confirmed;
                await DisplayAlertAsync(
                    copy["Origin.DecisionNotSavedTitle"],
                    OriginLifeModuleFailureDetail(confirmed, copy, "Origin.DecisionNotSavedDetail"),
                    copy["Common.Ok"]);
                return null;
            },
            () => Navigation.PushAsync(new RetainedOriginBookPage(Coordinator)),
            (checkpoint, current) => Coordinator.HasReadCurrentLifeModuleStoryAsync(checkpoint,
                () => current() && Coordinator.State.DisplayOwnerContext == decisionOwner),
            openingDetails,
            (expected, profile, current) => Coordinator.SaveOpeningStoryDetailsAsync(expected, profile,
                () => current() && Coordinator.State.DisplayOwnerContext == decisionOwner),
            async (checkpoint, current) =>
            {
                bool Current() => current() && Coordinator.State.DisplayOwnerContext == decisionOwner;
                var story = await Coordinator.LoadOriginStoryReadinessAsync(default, Current);
                if (!Current()) return;
                if (!Coordinator.IsOriginStoryReadinessCurrent(story)
                    || story.SeedDigest != checkpoint.Projection.SeedDigest)
                    throw new InvalidOperationException("The saved story changed while checking chapter progress.");
                // Present the full text (or its pinned progress) directly.
                // Offline readers still get saved pages and account guidance.
                await Navigation.PushAsync(new RetainedOriginBookPage(Coordinator));
            },
            (checkpoint, current) => Coordinator.LoadOpeningStoryDetailsAsync(checkpoint,
                () => current() && Coordinator.State.DisplayOwnerContext == decisionOwner),
            (expected, checkpoint, brief, current) => Coordinator.SaveChapterRefinementAsync(expected, checkpoint, brief,
                () => current() && Coordinator.State.DisplayOwnerContext == decisionOwner),
            languageCatalog: Coordinator.LifeModuleSuggestionCatalog,
            lifeSuggestions: decisionOwner is { } suggestionOwner
                ? Coordinator.CreateLifeModuleSuggestionSession(suggestionOwner) : null,
            openAiPreference: () => Navigation.PushAsync(new AccountPrivacyPage(Coordinator)));
        await Navigation.PushAsync(page);
    }

    private Task OpenCreationPrerequisiteAsync(
        CharacterCreationPrerequisiteState authority)
        => Coordinator.IsCreationPrerequisiteStateCurrent(authority)
            ? Navigation.PushAsync(new CreationPrerequisitePage(Coordinator, authority))
            : Task.CompletedTask;

    private Task OpenCreationAttributesAsync(CharacterCreationAttributesState authority, string? budgetId = null)
        => Navigation.PushAsync(new CreationAttributesPage(Coordinator, authority, budgetId));

    private Task OpenCreationSkillsAsync(CharacterCreationSkillsState authority)
        => Navigation.PushAsync(new CreationSkillsPage(Coordinator, authority));

    private async Task OpenCreationSkillsReReviewAsync()
    {
        // Capture the real dashboard appearance, not just a matching workspace.
        // A read finishing after Back must not reopen a departed wizard page.
        if (_creationDashboardRouteReadyLifetime is not { IsCancellationRequested: false }) return;
        long generation = _creationDashboardAppearanceGeneration;
        var result = await Task.Run(() => Coordinator.LoadCreationSkillsReReview());
        if (generation != _creationDashboardAppearanceGeneration
            || _creationDashboardRouteReadyLifetime is not { IsCancellationRequested: false }) return;
        if (result.Value is { } state && Coordinator.IsCreationSkillsReReviewStateCurrent(state))
            await Navigation.PushAsync(new CreationSkillsReReviewPage(Coordinator, state));
        else await DisplayAlertAsync(CreationAllocationStrings.Get("SkillsReReview.Title", "Review older Skills choices"),
            CreationAllocationStrings.Get("SkillsReReview.Unavailable", "No supported historical Skills draft is available for this runner. Nothing was changed."), "OK");
    }

    private Task OpenCreationQualitiesAsync()
        => Navigation.PushAsync(new CreationQualitiesPage(Coordinator));

    private Task OpenCreationMagicResonanceAsync()
        => Navigation.PushAsync(new CreationMagicResonancePage(Coordinator));

    private Task OpenCreationMagicResonanceAsync(string budgetId)
        => Navigation.PushAsync(new CreationMagicResonancePage(Coordinator, budgetId));

    private async Task OpenCreationMagicReReviewAsync()
    {
        if (_creationDashboardRouteReadyLifetime is not { IsCancellationRequested: false }) return;
        long generation = _creationDashboardAppearanceGeneration;
        var result = await Task.Run(() => Coordinator.LoadCreationMagicReReview());
        if (generation != _creationDashboardAppearanceGeneration
            || _creationDashboardRouteReadyLifetime is not { IsCancellationRequested: false }) return;
        if (result.Value is { } state && Coordinator.IsCreationMagicReReviewCurrent(state))
            await Navigation.PushAsync(new CreationMagicReReviewPage(Coordinator, state));
        else await DisplayAlertAsync(CreationMagicReReviewPage.Text("Title", "Review saved Magic choices"),
            CreationMagicReReviewPage.Text("Unavailable", "These saved choices cannot be reviewed unchanged. Nothing was changed."), "OK");
    }

    private Task OpenCreationContactsAsync(CharacterCreationContactsInteractionState authority)
        => Navigation.PushAsync(new CreationContactsPage(Coordinator, authority));

    private async Task OpenCreationResourcesAsync(
        CharacterCreationResourcesInteractionState authority)
    {
        if (_resourcesPresenter is null || _overviewPresenter is null)
        {
            await DisplayAlertAsync(
                PhoneStrings.Get("CreationResourcesUnavailableTitle", "Resources unavailable"),
                PhoneStrings.Get("CreationResourcesUnavailable", "Your runner's resources could not be loaded safely. Nothing was changed. Reopen the runner and try again."),
                "OK");
            return;
        }
        await Navigation.PushAsync(new CreationResourcesPage(
            Coordinator,
            _resourcesPresenter,
            _overviewPresenter,
            _gearPresenter,
            authority));
    }

    private static string CreationContactsStageDetail(
        CharacterCreationContactsInteractionState state)
        => CreationFlowStrings.Format(
            "Contacts.StageSummary", "{0} contacts · {1} points remaining",
            state.Contacts.Count, state.ContactBudget.Remaining);

    private static string CreationResourcesStageDetail(
        CharacterCreationResourcesInteractionState state)
        => PhoneStrings.Format("CreationResourcesDetail", "Invest 0–{0:0.##} Karma · {1:N0} starting nuyen",
            state.Authority.MaximumKarmaInvestment, state.Budget.TotalStartingNuyen);

    private static string PrerequisiteStageDetail(CharacterCreationPrerequisiteState state)
    {
        string method = BuildPageUiProjection.MethodLabel(state.BuildMethod);
        return state.PendingDraft is null
            ? PhoneStrings.Format("CreationPrioritiesChoose", "Assign your five {0} priorities.", method)
            : PhoneStrings.Format("CreationPrioritiesResume", "Review your saved {0} choices.", method);
    }

    private static string AttributeGateDetail(CharacterCreationPrerequisiteState state)
        => state.CanEnterAttributes && !state.RequiresMetatypeAttributeAdjustment
            ? $"Core prerequisite complete · effective normal Attribute grant "
              + (state.EffectiveNormalAttributePoints?.ToString(CultureInfo.InvariantCulture)
                 ?? "unavailable")
              + " · Creation Attributes phone authority is ready"
            : $"Raw normal Attribute grant "
              + (state.BaseNormalAttributePoints?.ToString(CultureInfo.InvariantCulture) ?? "not selected")
              + " · Heritage/metatype halveattributepoints adjustment required · Attributes remain disabled";

    internal static string AttributeStageDetail(CharacterCreationAttributesState state)
    {
        if (state.NormalPointBudget.Remaining == 0)
            return state.PendingDraft is null
                ? PhoneStrings.Get("CreationAttributesChooseAction", "Allocate attributes")
                : PhoneStrings.Get("CreationAttributesResumeAction", "Review saved attributes");

        return state.PendingDraft is null
            ? PhoneStrings.Format("CreationAttributesChoose", "Allocate attributes · {0:0.##} normal points left", state.NormalPointBudget.Remaining)
            : PhoneStrings.Format("CreationAttributesResume", "Review saved attributes · {0:0.##} normal points left", state.NormalPointBudget.Remaining);
    }

    internal static string SkillsStageDetail(CharacterCreationSkillsState state)
    {
        if (state.ActiveSkillPointBudget.Remaining == 0)
            return state.PendingDraft is null
                ? PhoneStrings.Get("CreationSkillsChooseAction", "Choose skills")
                : PhoneStrings.Get("CreationSkillsResumeAction", "Review saved skills");

        return state.PendingDraft is null
            ? PhoneStrings.Format("CreationSkillsChoose", "Choose skills · {0:0.##} active skill points left", state.ActiveSkillPointBudget.Remaining)
            : PhoneStrings.Format("CreationSkillsResume", "Review saved skills · {0:0.##} active skill points left", state.ActiveSkillPointBudget.Remaining);
    }

    internal static string QualitiesStageDetail(CharacterCreationQualitiesState state)
    {
        var preview = state.Preview;
        var choices = preview.Selections;
        if (choices.Count > 0)
        {
            // The current preview also covers a saved Starter draft with no separate manual draft.
            var names = choices.Take(2).Select(choice => QualityCatalogStrings.Name(choice.SourceId, choice.Name));
            string detail = string.Join(", ", names);
            return choices.Count <= 2 ? detail : $"{detail} +{choices.Count - 2}";
        }

        if (state.PendingDraft is not null && preview.KarmaRemaining != 0)
            return PhoneStrings.Format("CreationQualitiesResume", "Review saved qualities · {0:0.##} creation Karma left", preview.KarmaRemaining);

        int positive = preview.PositiveQualityBudget.Remaining;
        int negative = preview.NegativeQualityBudget.Remaining;
        if (positive != 0 && negative != 0)
            return PhoneStrings.Format("CreationQualitiesChoose", "Choose qualities · {0:0.##} positive / {1:0.##} negative Karma available",
                positive, negative);
        if (positive == 0 && negative == 0)
            return CreationFlowStrings.Get("Qualities.Choose", "Choose qualities");
        string label = positive != 0
            ? CreationFlowStrings.Get("Qualities.Positive", "Positive qualities")
            : CreationFlowStrings.Get("Qualities.Negative", "Negative qualities");
        return label + " · " + CreationFlowStrings.Format("Qualities.Left", "{0} left", (positive != 0 ? positive : negative) + " Karma");
    }

    internal static string MagicResonanceStageDetail(
        CharacterCreationMagicResonanceEditorState state)
    {
        // An older dashboard snapshot can still require review. Keep that
        // route without asking a Mundane runner to choose a tradition.
        if (!state.HasPendingDraft && state.Talent.Kind == CharacterCreationMagicResonanceKinds.Mundane)
            return CreationMagicResonancePage.KindLabel(state.Talent.Kind);
        if (state.HasPendingDraft && (state.Selections.Tradition ?? state.Selections.Stream) is { } selected)
        {
            var options = state.Selections.Tradition is null ? state.Streams : state.Traditions;
            var matches = options.Where(row => row.Identity == selected).Take(2).ToArray();
            if (matches.Length == 1)
                return CreationMagicResonancePage.KindLabel(state.Talent.Kind) + " · "
                    + MagicCatalogStrings.OptionName(selected.Kind, selected.SourceId, matches[0].Name);
        }
        return state.HasPendingDraft
            ? PhoneStrings.Format("CreationMagicResume", "Review saved choices for {0}.", CreationMagicResonancePage.KindLabel(state.Talent.Kind))
            : PhoneStrings.Format("CreationMagicChoose", "Choose options for {0}.", CreationMagicResonancePage.KindLabel(state.Talent.Kind));
    }

    private static string StageLabel(CharacterCreationWizardSnapshot snapshot, string stepId)
        => BuildPageUiProjection.StageLabel(stepId,
            snapshot.Steps.FirstOrDefault(stage => string.Equals(stage.StepId, stepId, StringComparison.Ordinal))?.Label
            ?? RunnerSessionCoordinator.HumanizeId(stepId));

    private static string HumanizeStatus(string status)
        => PhoneStrings.Get("CreationStatus." + status, RunnerSessionCoordinator.HumanizeId(status));

    private static string ShortDigest(string digest)
        => string.IsNullOrWhiteSpace(digest)
            ? "unavailable"
            : digest[..Math.Min(12, digest.Length)];

    private static string Token(string value)
        => new(value.Trim().ToLowerInvariant().Select(character => char.IsLetterOrDigit(character) ? character : '-').ToArray());

    private void AddDossier()
    {
        CharacterOverviewState original = Coordinator.State;
        long appearance = CaptureAppearanceGeneration();
        long render = _dossierRenderGeneration;
        _body.Add(NativeTheme.Eyebrow("Runner"));
        var originCopy = AndroidSurfaceStrings.Resolve(CultureInfo.CurrentUICulture.Name);
        string? originBlockedReason = Coordinator.StandaloneOriginDossierBlockReason(original);
        _body.Add(NativeTheme.NavigationRow(
            originCopy["Origin.Dossier"],
            originBlockedReason ?? originCopy["Origin.DossierDetail"],
            () => RunAsync(async () =>
            {
                if (render != _dossierRenderGeneration || !IsCurrentAppearanceGeneration(appearance)) return;
                await Coordinator.OpenStandaloneOriginDossierAsync(original,
                    () => Navigation.PushAsync(new OriginDossierPage(Coordinator)),
                    () => render == _dossierRenderGeneration && IsCurrentAppearanceGeneration(appearance));
            }),
            enabled: originBlockedReason is null && original.Profile is not null,
            automationId: "build-origin-dossier"));
        if (originBlockedReason is not null) AddRetainedOriginBookRoute();
        _body.Add(NativeTheme.NavigationRow(
            "Notes",
            "Private notes stored in this runner",
            () => Navigation.PushAsync(new CharacterNotesPage(Coordinator)),
            automationId: "build-character-notes"));
        _body.Add(NativeTheme.NavigationRow(
            "Situational modifiers",
            "Counterspelling dice and active lift/carry hits",
            async () =>
            {
                SituationalModifiersEditorState? editor = await Coordinator.PrepareSituationalModifiersEditAsync();
                if (editor is not null)
                {
                    await Navigation.PushAsync(new SituationalModifiersPage(Coordinator, editor));
                }
            },
            automationId: "build-situational-modifiers"));
        _body.Add(NativeTheme.NavigationRow(
            "Primary arm",
            "Preferred arm or Ambidextrous read-only state",
            () => RunAsync(async () =>
            {
                if (render != _dossierRenderGeneration || !IsCurrentAppearanceGeneration(appearance)) return;
                PrimaryArmEditorState? editor = await Coordinator.PreparePrimaryArmEditAsync(original);
                if (editor is not null && IsCurrentAppearanceGeneration(appearance)
                    && render == _dossierRenderGeneration
                    && Coordinator.IsPrimaryArmEditorCurrent(editor))
                {
                    await Navigation.PushAsync(new PrimaryArmPage(Coordinator, editor));
                }
            }),
            automationId: "build-primary-arm"));
        _body.Add(NativeTheme.NavigationRow(
            "Sustained effects",
            "Edit Psyche, Force, Net Hits, Self-Sustained state, or stop sustaining",
            async () =>
            {
                SustainedObjectsEditorState? editor = await Coordinator.PrepareSustainedObjectsEditAsync();
                if (editor is not null)
                {
                    await Navigation.PushAsync(new SustainedObjectsPage(Coordinator, editor));
                }
            },
            automationId: "build-sustained-effects"));
        _body.Add(NativeTheme.NavigationRow(
            "Group membership",
            "Join or leave a magical group or Resonance network",
            async () =>
            {
                GroupMembershipEditorState? editor = await Coordinator.PrepareGroupMembershipEditAsync();
                if (editor is not null)
                {
                    await Navigation.PushAsync(new GroupMembershipPage(Coordinator, editor));
                }
            },
            automationId: "build-group-membership"));
        _body.Add(NativeTheme.NavigationRow(
            "Group name",
            "Edit the saved initiation group name",
            async () =>
            {
                GroupNameEditorState? editor = await Coordinator.PrepareGroupNameEditAsync();
                if (editor is not null)
                {
                    await Navigation.PushAsync(new GroupNamePage(Coordinator, editor));
                }
            },
            automationId: "build-group-name"));
        _body.Add(NativeTheme.NavigationRow(
            "Tradition name",
            "Edit the saved name of a Custom magical tradition",
            async () =>
            {
                TraditionNameEditorState? editor = await Coordinator.PrepareTraditionNameEditAsync();
                if (editor is not null)
                {
                    await Navigation.PushAsync(new TraditionNamePage(Coordinator, editor));
                }
            },
            automationId: "build-tradition-name"));
        _body.Add(NativeTheme.NavigationRow(
            "Tradition drain",
            "Choose exact drain attributes for an eligible magical tradition",
            async () =>
            {
                TraditionDrainEditorState? editor = await Coordinator.PrepareTraditionDrainEditAsync();
                if (editor is not null)
                {
                    await Navigation.PushAsync(new TraditionDrainPage(Coordinator, editor));
                }
            },
            automationId: "build-tradition-drain"));
        _body.Add(NativeTheme.NavigationRow(
            "Tradition spirits",
            "Edit the five Spirit categories of an exact Custom magical tradition",
            async () =>
            {
                TraditionSpiritCategoryEditorState? editor =
                    await Coordinator.PrepareTraditionSpiritCategoryEditAsync();
                if (editor is not null)
                {
                    await Navigation.PushAsync(new TraditionSpiritCategoryPage(Coordinator, editor));
                }
            },
            automationId: "build-tradition-spirit-categories"));
        _body.Add(NativeTheme.NavigationRow(
            "Convert to Free Sprite",
            "Add Denial and convert an eligible non-Free Sprite",
            async () =>
            {
                if (Coordinator.State.Profile?.Created == true)
                {
                    if (Coordinator.CaptureCareerSocialEntry() is { } entry)
                        await Navigation.PushAsync(new FreeSpriteConversionPage(Coordinator, entry));
                    else
                        await DisplayAlertAsync("Conversion unavailable",
                            "Save or reload this SR5 runner under its current account, resolve any conflict, then reopen Free Sprite conversion.", "OK");
                    return;
                }
                FreeSpriteConversionEditorState? editor = await Coordinator.PrepareFreeSpriteConversionAsync();
                if (editor is not null)
                    await Navigation.PushAsync(new FreeSpriteConversionPage(Coordinator, editor));
                else
                    await DisplayAlertAsync("Conversion unavailable",
                        Coordinator.State.Error ?? "Reload this Sprite and check its selected sources before converting it.", "OK");
            },
            automationId: "build-free-sprite-conversion"));
        _body.Add(NativeTheme.NavigationRow(
            "Martial Arts Notes",
            "Edit notes and color for a saved Martial Art or parent-scoped Technique",
            async () =>
            {
                MartialArtNotesEditorState? editor =
                    await Coordinator.PrepareMartialArtNotesEditAsync();
                if (editor is not null)
                {
                    await Navigation.PushAsync(new MartialArtNotesPage(Coordinator, editor));
                }
            },
            automationId: "build-martial-art-notes"));
        _body.Add(NativeTheme.NavigationRow(
            "Delete Martial Art",
            "Delete a saved Martial Art or parent-scoped Technique after explicit confirmation",
            async () =>
            {
                MartialArtDeleteEditorState? editor =
                    await Coordinator.PrepareMartialArtDeleteAsync();
                if (editor is not null)
                {
                    await Navigation.PushAsync(new MartialArtDeletePage(Coordinator, editor));
                }
            },
            automationId: "build-martial-art-delete"));
        if (Coordinator.State.Profile?.Created == false)
        {
            _body.Add(NativeTheme.NavigationRow(
                "Creation Mugshots",
                "Browse existing portraits and choose or clear the exact Main Mugshot",
                async () =>
                {
                    CreationMugshotEditorState? editor = await Coordinator.PrepareCreationMugshotEditAsync();
                    if (editor is not null)
                    {
                        await Navigation.PushAsync(new CreationMugshotPage(Coordinator, editor));
                    }
                },
                automationId: "build-creation-mugshots"));
        }
        if (Coordinator.State.Profile?.Created == true)
        {
            _body.Add(NativeTheme.NavigationRow(
                "Mugshots",
                "Browse existing portraits, choose or clear the exact Main Mugshot, or delete the selected portrait",
                async () =>
                {
                    CareerMugshotEditorState? editor = await Coordinator.PrepareCareerMugshotEditAsync();
                    if (editor is not null)
                    {
                        await Navigation.PushAsync(new CareerMugshotPage(Coordinator, editor));
                    }
                },
                automationId: "build-career-mugshots"));
            _body.Add(NativeTheme.NavigationRow(
                "Improvement groups",
                "Enable or disable every custom Improvement in one saved group",
                async () =>
                {
                    ImprovementGroupActiveEditorState? editor =
                        await Coordinator.PrepareImprovementGroupActiveEditAsync();
                    if (editor is not null)
                    {
                        await Navigation.PushAsync(new ImprovementGroupActivePage(Coordinator, editor));
                    }
                },
                automationId: "build-improvement-group-active"));
            _body.Add(NativeTheme.NavigationRow(
                "Add Improvement Group",
                "Append one exact saved custom Improvement group name",
                async () =>
                {
                    ImprovementGroupAddEditorState? editor =
                        await Coordinator.PrepareImprovementGroupAddAsync();
                    if (editor is not null)
                    {
                        await Navigation.PushAsync(new ImprovementGroupAddPage(Coordinator, editor));
                    }
                },
                automationId: "build-improvement-group-add"));
            _body.Add(NativeTheme.NavigationRow(
                "Improvements",
                "Enable or disable one directly selected saved Improvement",
                async () =>
                {
                    ImprovementActiveEditorState? editor =
                        await Coordinator.PrepareImprovementActiveEditAsync();
                    if (editor is not null)
                    {
                        await Navigation.PushAsync(new ImprovementActivePage(Coordinator, editor));
                    }
                },
                automationId: "build-improvement-active"));
            _body.Add(NativeTheme.NavigationRow(
                "Improvement Notes",
                "Edit notes and note color for one directly selected saved Improvement",
                async () =>
                {
                    ImprovementNotesEditorState? editor =
                        await Coordinator.PrepareImprovementNotesEditAsync();
                    if (editor is not null)
                    {
                        await Navigation.PushAsync(new ImprovementNotesPage(Coordinator, editor));
                    }
                },
                automationId: "build-improvement-notes"));
            _body.Add(NativeTheme.NavigationRow(
                "Edge use",
                "Spend or regain one point of current Edge",
                async () =>
                {
                    CareerEdgeUseEditorState? editor = await Coordinator.PrepareCareerEdgeUseEditAsync();
                    if (editor is not null)
                    {
                        await Navigation.PushAsync(new CareerEdgeUsePage(Coordinator, editor));
                    }
                },
                automationId: "build-career-edge-use"));
            _body.Add(NativeTheme.NavigationRow(
                "Manual Karma",
                "Record dated Karma gained or spent, with optional Nuyen exchange",
                async () =>
                {
                    CareerManualKarmaEditorState? editor = await Coordinator.PrepareCareerManualKarmaEditAsync();
                    if (editor is not null)
                    {
                        await Navigation.PushAsync(new CareerManualKarmaPage(Coordinator, editor));
                    }
                },
                automationId: "build-career-manual-karma"));
            _body.Add(NativeTheme.NavigationRow(
                "Create expense",
                "Choose a source-exact Karma/Nuyen gained or spent operation",
                async () =>
                {
                    await Navigation.PushAsync(new CareerCreateExpenseMenuPage(Coordinator));
                },
                automationId: "build-career-create-expense"));
            _body.Add(NativeTheme.NavigationRow(
                "Manual Nuyen",
                "Record dated Nuyen gained or spent, with percentage and optional Karma exchange",
                async () =>
                {
                    CareerManualNuyenEditorState? editor = await Coordinator.PrepareCareerManualNuyenEditAsync();
                    if (editor is not null)
                    {
                        await Navigation.PushAsync(new CareerManualNuyenPage(Coordinator, editor));
                    }
                },
                automationId: "build-career-manual-nuyen"));
            _body.Add(NativeTheme.NavigationRow(
                "Nuyen expenses",
                "Select a saved Nuyen expense; edit date and reason, and manual-entry amounts",
                async () =>
                {
                    CareerNuyenExpenseEditorState? editor = await Coordinator.PrepareCareerNuyenExpenseEditAsync();
                    if (editor is not null)
                    {
                        await Navigation.PushAsync(new CareerNuyenExpensePage(Coordinator, editor));
                    }
                },
                automationId: "build-career-nuyen-expenses"));
            _body.Add(NativeTheme.NavigationRow(
                "Karma expenses",
                "Select a saved Karma expense; edit date and reason, and source-authorized amounts",
                async () =>
                {
                    CareerKarmaExpenseEditorState? editor = await Coordinator.PrepareCareerKarmaExpenseEditAsync();
                    if (editor is not null)
                    {
                        await Navigation.PushAsync(new CareerKarmaExpensePage(Coordinator, editor));
                    }
                },
                automationId: "build-career-karma-expenses"));
            _body.Add(NativeTheme.NavigationRow(
                "Advance active skill",
                "Review exact Chummer5 rating, maximum and Karma cost, then confirm one atomic advancement",
                async () =>
                {
                    CareerActiveSkillAdvanceEditorState? editor = await Coordinator.PrepareCareerActiveSkillAdvanceAsync();
                    if (editor is not null)
                    {
                        await Navigation.PushAsync(new CareerActiveSkillAdvancePage(Coordinator, editor));
                    }
                },
                automationId: "build-career-active-skill"));
            _body.Add(NativeTheme.NavigationRow(
                "Advance attribute",
                "Choose an exact SR5 attribute quote, review Karma and legality, then apply through a restart-safe receipt checkpoint",
                async () =>
                {
                    Sr5CareerAttributeCoordinator authority = new(
                        new RunnerSessionSr5CareerAttributePresenter(Coordinator),
                        new PreferencesSr5CareerCheckpointOwnerAuthority());
                    CareerAttributeAdvanceEditorState? editor = await authority.PrepareAsync();
                    if (editor is not null)
                    {
                        await Navigation.PushAsync(new Sr5CareerAttributeWizardPage(Coordinator, editor));
                    }
                },
                automationId: "build-career-attribute"));
            _body.Add(NativeTheme.NavigationRow(
                "Advance Knowledge / Language",
                "Choose an exact saved Knowledge or Language identity, review native-language and Karma authority, then apply through a restart-safe receipt checkpoint",
                async () =>
                {
                    Sr5CareerKnowledgeSkillCoordinator authority = new(
                        new RunnerSessionSr5CareerKnowledgeSkillPresenter(Coordinator),
                        new PreferencesSr5CareerCheckpointOwnerAuthority());
                    CareerKnowledgeSkillAdvanceEditorState? editor = await authority.PrepareAsync();
                    if (editor is not null)
                    {
                        await Navigation.PushAsync(new Sr5CareerKnowledgeSkillWizardPage(Coordinator, editor));
                    }
                },
                automationId: "build-career-knowledge-language"));
            _body.Add(NativeTheme.NavigationRow(
                "Advance skill group",
                "Choose an exact saved group identity, review Core-owned membership, Karma and revisions, then enter the atomic receipt boundary",
                async () =>
                {
                    Sr5CareerSkillGroupCoordinator authority = new(
                        new RunnerSessionSr5CareerSkillGroupPresenter(Coordinator),
                        new PreferencesSr5CareerCheckpointOwnerAuthority());
                    CareerSkillGroupAdvanceEditorState? editor = await authority.PrepareAsync();
                    if (editor is not null)
                    {
                        await Navigation.PushAsync(new Sr5CareerSkillGroupWizardPage(Coordinator, editor));
                    }
                },
                automationId: "build-career-skill-group-editor"));
            _body.Add(NativeTheme.NavigationRow(
                "Add specialization",
                "Choose an exact active or knowledge skill identity, configure a governed or custom option, then review the four-revision quote",
                async () =>
                {
                    Sr5CareerSpecializationCoordinator authority = new(
                        new RunnerSessionSr5CareerSpecializationPresenter(Coordinator),
                        new PreferencesSr5CareerCheckpointOwnerAuthority());
                    CareerSkillSpecializationEditorState? editor = await authority.PrepareAsync();
                    if (editor is not null)
                    {
                        await Navigation.PushAsync(new Sr5CareerSpecializationWizardPage(Coordinator, editor));
                    }
                },
                automationId: "build-career-specialization-editor"));
            // Navigation selection only; checkpoint ownership is read inside RunAsync.
            var afterRunRunner = Coordinator.CaptureAfterRunRewardBinding(Guid.Empty);
            CancellationToken afterRunCancellation = _creationDashboardRouteReadyLifetime?.Token
                ?? new CancellationToken(canceled: true);
            bool AfterRunEntryCurrent() => !afterRunCancellation.IsCancellationRequested
                && render == _dossierRenderGeneration
                && IsCurrentAppearanceGeneration(appearance)
                && Coordinator.IsCreationFinalizationDisplayCurrent(original)
                && Coordinator.CaptureAfterRunRewardBinding(Guid.Empty).SameSelection(afterRunRunner)
                && Navigation.ModalStack.Count == 0
                && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
            Sr5AfterRunEntryFeedback afterRun = null!;
            afterRun = new Sr5AfterRunEntryFeedback(
                "Settle completed run",
                PhoneStrings.Get("AfterRunEntryDetail", "Record rewards or settle the run. Resolve any pending changes first."),
                () => RunWithConditionalRefreshAsync(async () =>
                {
                    if (!AfterRunEntryCurrent()) throw new OperationCanceledException(afterRunCancellation);
                    Sr5AfterRunSettlementCoordinator authority = new(
                        new RunnerSessionSr5AfterRunSettlementPresenter(Coordinator),
                        new PreferencesSr5CareerCheckpointOwnerAuthority());
                    afterRun.SetPreparing(true);
                    try
                    {
                        await Task.Yield(); // Paint feedback before catalog and recovery reads.
                        if (!AfterRunEntryCurrent()) throw new OperationCanceledException(afterRunCancellation);
                        Sr5AfterRunSettlementEditorState editor;
                        try
                        {
                            editor = await authority.PrepareAsync(afterRunCancellation);
                        }
                        catch (InvalidOperationException) when (
                            Coordinator.State.DisplayOwnerContext != original.DisplayOwnerContext
                            || Coordinator.State.Session.OwnerContext != original.Session.OwnerContext)
                        {
                            // An owner switch invalidates the old projection during the catalog read.
                            throw new OperationCanceledException(afterRunCancellation);
                        }
                        if (!AfterRunEntryCurrent()) throw new OperationCanceledException(afterRunCancellation);
                        Page destination;
                        try
                        {
                            destination = await Sr5AfterRunSettlementWizardPage
                                .CreateEntryDestinationAsync(Coordinator, editor, afterRunCancellation);
                        }
                        catch (InvalidOperationException) when (!AfterRunEntryCurrent())
                        {
                            throw new OperationCanceledException(afterRunCancellation);
                        }
                        if (!AfterRunEntryCurrent()) throw new OperationCanceledException(afterRunCancellation);
                        await Navigation.PushAsync(destination);
                        return false;
                    }
                    catch (Exception) when (!AfterRunEntryCurrent())
                    {
                        throw new OperationCanceledException(afterRunCancellation);
                    }
                    finally
                    {
                        // This feedback belongs only to this row, including after replacement.
                        afterRun.SetPreparing(false);
                    }
                }),
                automationId: "build-career-after-run-settlement");
            _body.Add(afterRun);
            _body.Add(NativeTheme.NavigationRow(
                "Calendar",
                "Add the next ISO week, edit its notes and color, or delete it by stable identity",
                async () =>
                {
                    await Navigation.PushAsync(new Sr5DowntimeCalendarWizardPage(Coordinator));
                },
                automationId: "build-career-calendar"));
            if (Coordinator.SupportsCareerReputationEntry)
            {
                CancellationToken reputationCancellation = _creationDashboardRouteReadyLifetime?.Token
                    ?? new CancellationToken(canceled: true);
                var reputationRunner = Coordinator.CaptureAfterRunRewardBinding(Guid.Empty);
                bool ReputationEntryCurrent() => !reputationCancellation.IsCancellationRequested
                    && render == _dossierRenderGeneration
                    && IsCurrentAppearanceGeneration(appearance)
                    && Coordinator.IsCreationFinalizationDisplayCurrent(original)
                    && Coordinator.CaptureAfterRunRewardBinding(Guid.Empty).SameSelection(reputationRunner)
                    && Navigation.ModalStack.Count == 0
                    && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
                _body.Add(NativeTheme.NavigationRow(
                    PhoneStrings.Get("ReputationWizardTitle", "Career · Reputation"),
                    PhoneStrings.Get("ReputationWizardIntro", "Review local reputation changes before saving."),
                    () => RunWithConditionalRefreshAsync(async () =>
                    {
                        if (!ReputationEntryCurrent()) return false;
                        Sr5CareerReputationWizardPage destination;
                        try
                        {
                            var model = await Coordinator.PrepareCareerReputationEntryAsync(reputationCancellation);
                            if (!ReputationEntryCurrent()) return false;
                            destination = new Sr5CareerReputationWizardPage(Coordinator, model);
                            destination.RequireCurrentEntry(reputationCancellation);
                        }
                        catch (InvalidOperationException) when (!ReputationEntryCurrent())
                        {
                            return false;
                        }
                        if (!ReputationEntryCurrent()) return false;
                        await Navigation.PushAsync(destination);
                        return ReputationEntryCurrent();
                    }),
                    automationId: "build-career-reputation"));
            }
        }
    }

    private bool AddWorkspacePicker(VerticalStackLayout? destination = null)
    {
        var displayed = Coordinator.State;
        IReadOnlyList<OpenWorkspaceState> workspaces = displayed.OpenWorkspaces;
        if (workspaces.Count <= 1)
        {
            return false;
        }

        int displayedIndex = workspaces.ToList().FindIndex(workspace => workspace.Id == displayed.WorkspaceId);
        string[] labels = workspaces.Select(static workspace =>
            PhoneStrings.RunnerName(workspace.Name, workspace.Alias)).ToArray();
        Picker picker = NativeTheme.WithColors(new Picker()
        {
            AutomationId = "build-workspace-picker",
            Title = "Runner",
            ItemsSource = labels,
            SelectedIndex = displayedIndex,
            IsEnabled = !IsPageActionRunning,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Ink,
            TitleColor = NativeTheme.Muted
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty, global::Microsoft.Maui.Controls.Picker.TitleColorProperty);
        _workspacePicker = picker;
        long appearance = CaptureAppearanceGeneration();
        long render = _dossierRenderGeneration;
        bool Current() => render == _dossierRenderGeneration
            && IsCurrentAppearanceGeneration(appearance)
            && Coordinator.IsCreationFinalizationDisplayCurrent(displayed);
        picker.SelectedIndexChanged += async (_, _) =>
        {
            int index = picker.SelectedIndex;
            if (index == displayedIndex || !ReferenceEquals(_workspacePicker, picker)) return;
            // Android can deliver the selection after a page action disabled the
            // picker. PDF cancellation keeps this same view for a possible retry.
            if (IsPageActionRunning || index < 0 || index >= workspaces.Count || !Current())
            {
                picker.SelectedIndex = displayedIndex;
                return;
            }
            OpenWorkspaceState selected = workspaces[index];
            await RunAsync(async () =>
            {
                // Let Android dismiss the native Picker before any render can
                // detach its handler (including a refused workspace switch).
                await Task.Yield();
                if (!Current()) return;
                // The retained page does not receive OnAppearing for a Picker
                // switch. Retire the old controls and reload the target's same
                // Core-bound quote/receipt before rendering its actions.
                BeginRunnerLoad();
                CancelCreationProjectionQueues();
                _creationProjection = null;
                _karmaDashboardSession = null;
                _persistedReceiptDisplay = null;
                _persistedCreationReceipt = null;
                CancellationToken cancellation = _creationDashboardRouteReadyLifetime!.Token;
                try
                {
                    var activated = await Coordinator.SwitchWorkspaceAsync(selected, cancellation);
                    if (cancellation.IsCancellationRequested
                        || !IsCurrentAppearanceGeneration(appearance)) return;
                    if (activated is null)
                    {
                        // In particular, a dirty runner correctly refuses the
                        // switch. Do not silently return to the previous runner
                        // with the reason below the fold, and never auto-save or
                        // discard the user's changes to make selection succeed.
                        if (HasUnsavedWorkspaceSwitchNotice)
                            await DisplayAlertAsync("Chummer", ReadableNotice!, "OK");
                        return;
                    }
                    if (Coordinator.State.WorkspaceId != selected.Id
                        || Coordinator.State.DisplayOwnerContext != displayed.DisplayOwnerContext
                        || Coordinator.State.Session.OwnerContext != displayed.Session.OwnerContext) return;
                    await PrepareForAppearanceRefreshAsync(cancellation);
                }
                catch
                {
                    // Leave a failed activation recoverable, not an indefinite
                    // loading surface. RunAsync reports the existing error.
                    if (IsCurrentAppearanceGeneration(appearance)) Refresh();
                    throw;
                }
            });
        };
        (destination ?? _body).Add(picker);
        return true;
    }

    private void AddSummary()
    {
        VerticalStackLayout summary = new() { Spacing = 10 };
        summary.Add(NativeTheme.Eyebrow(Coordinator.State.IsDirty ? PhoneStrings.Get("RunnerUnsaved", "Unsaved changes") : "Runner"));
        summary.Add(NativeTheme.Metric(CreationKarmaCopy.Metatype, Coordinator.State.Profile?.Metatype ?? string.Empty));
        summary.Add(NativeTheme.Metric(PhoneStrings.Get("RunnerMetavariant", "Metavariant"), Coordinator.State.Profile?.Metavariant ?? string.Empty));
        summary.Add(NativeTheme.Metric(PhoneStrings.Get("RunnerRules", "Rules"), Coordinator.State.Rules?.GameEdition ?? string.Empty));
        // Some imported runners expose a human profile name; others only its
        // opaque ID. Do not invent a name or put that implementation ID on the sheet.
        string? settings = Coordinator.State.Rules?.Settings;
        if (!string.IsNullOrWhiteSpace(settings) && !Guid.TryParse(settings, out _))
            summary.Add(NativeTheme.Metric(PhoneStrings.Get("RunnerRuleProfile", "Character Setting"), settings));
        summary.Add(NativeTheme.Metric("Karma", Coordinator.State.Progress?.Karma.ToString() ?? string.Empty));
        summary.Add(NativeTheme.Metric("Nuyen", Coordinator.State.Progress?.Nuyen.ToString() ?? string.Empty));
        _body.Add(NativeTheme.Card(summary));
    }

    private void AddBuildAreas()
    {
        _body.Add(NativeTheme.Eyebrow("Build areas"));
        foreach (NavigationTabDefinition tab in Coordinator.Surface.NavigationTabs)
        {
            string title = RunnerSessionCoordinator.HumanizeId(tab.Id);
            bool enabled = Coordinator.IsTabEnabled(tab);
            bool active = string.Equals(tab.Id, Coordinator.Surface.ActiveTabId, StringComparison.Ordinal);
            string detail = active && Coordinator.State.ActiveSectionRows.Count > 0
                ? $"{Coordinator.State.ActiveSectionRows.Count} details"
                : "Open section";
            _body.Add(NativeTheme.NavigationRow(
                title,
                detail,
                () => RunAsync(async () =>
                {
                    await Coordinator.SelectTabAsync(tab.Id);
                    await Navigation.PushAsync(new BuildSectionPage(Coordinator, tab.Id, title));
                }),
                enabled,
                $"build-section-{tab.Id}"));
        }
    }

}
