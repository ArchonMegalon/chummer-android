using System.Security.Cryptography;
using System.Text;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

/// <summary>
/// Phone-local typed Lifestyle draft. It retains stable catalog identities only;
/// Core owns legality, economics, the preservation proof, and persistence.
/// </summary>
internal sealed class CreationLifestylesPhoneDraft
{
    private CharacterCreationLifestyleBinding? _binding;
    private OwnerContextStamp? _owner;
    private string? _snapshotDigest;
    private string? _originalDigest;
    private CharacterCreationLifestyleConfiguration? _original;
    private CharacterCreationLifestyleConfiguration? _current;
    private string _mutationKind = string.Empty;

    public bool BindCreate(
        CharacterCreationLifestylesInteractionState state,
        Guid lifestyleId,
        string optionId)
    {
        if (Matches(state, lifestyleId, CharacterCreationLifestyleMutationKinds.Create))
            return false;
        CharacterCreationLifestyleCatalogOption? option =
            CreationLifestylesPhoneAuthority.ResolveUniqueSelectableOption(state, optionId);
        if (lifestyleId == Guid.Empty || option is null)
            return false;

        _binding = state.Binding;
        _owner = state.DisplayOwnerContext;
        _snapshotDigest = state.SnapshotDigest;
        _originalDigest = null;
        _mutationKind = CharacterCreationLifestyleMutationKinds.Create;
        _original = null;
        _current = new CharacterCreationLifestyleConfiguration(
            lifestyleId,
            option.OptionId,
            option.Name,
            CharacterCreationLifestyleStyleIds.Standard,
            option.DefaultIncrementId,
            Increments: 1,
            Percentage: 100m,
            Roommates: 0,
            SplitCostWithRoommates: false,
            TrustFund: false,
            Area: 0,
            Comforts: 0,
            Security: 0,
            BonusLifestylePoints: 0,
            City: string.Empty,
            District: string.Empty,
            Borough: string.Empty,
            Qualities: []);
        return true;
    }

    public bool BindEdit(
        CharacterCreationLifestylesInteractionState state,
        CharacterCreationLifestyleProjection projection)
    {
        if (Matches(state, projection.Configuration.LifestyleId, CharacterCreationLifestyleMutationKinds.Edit)
            && string.Equals(_originalDigest, projection.LifestyleDigest, StringComparison.Ordinal))
        {
            return false;
        }
        if (!CreationLifestylesPhoneAuthority.IsExactProjection(projection))
            return false;
        _binding = state.Binding;
        _owner = state.DisplayOwnerContext;
        _snapshotDigest = state.SnapshotDigest;
        _originalDigest = projection.LifestyleDigest;
        _mutationKind = CharacterCreationLifestyleMutationKinds.Edit;
        _original = projection.Configuration;
        _current = projection.Configuration;
        return true;
    }

    // A catalog refresh may change the authority snapshot without changing saved data.
    // Keep typed local choices, including unavailable choices that Core must explain;
    // never transplant a draft across owners, runner revisions, or changed saved lifestyles.
    public bool TryRebindForReload(CharacterCreationLifestylesInteractionState state)
    {
        if (_binding is null || _current is null || _owner != state.DisplayOwnerContext
            || _binding.WorkspaceId != state.Binding.WorkspaceId
            || _binding.ContentRevision != state.Binding.ContentRevision
            || _binding.SavedRevision != state.Binding.SavedRevision
            || _binding.ContentDigest != state.Binding.ContentDigest)
            return false;
        if (_mutationKind == CharacterCreationLifestyleMutationKinds.Edit
            && (CreationLifestylesPhoneAuthority.ResolveUniqueLifestyle(state, _current.LifestyleId) is not { } saved
                || !CreationLifestylesPhoneAuthority.IsExactProjection(saved)
                || saved.LifestyleDigest != _originalDigest)) return false;
        _binding = state.Binding;
        _snapshotDigest = state.SnapshotDigest;
        return true;
    }

    public bool Matches(
        CharacterCreationLifestylesInteractionState state,
        Guid lifestyleId,
        string mutationKind)
        => _binding is not null
           && _owner == state.DisplayOwnerContext
           && _current is { } current
           && current.LifestyleId == lifestyleId
           && string.Equals(_mutationKind, mutationKind, StringComparison.Ordinal)
           && CreationLifestylesPhoneAuthority.BindingEquals(_binding, state.Binding)
           && string.Equals(_snapshotDigest, state.SnapshotDigest, StringComparison.Ordinal);

    public CharacterCreationLifestyleConfiguration? Current(
        CharacterCreationLifestylesInteractionState state)
        => _current is { } current
           && Matches(state, current.LifestyleId, _mutationKind)
            ? current
            : null;

    public bool TrySelectBase(
        CharacterCreationLifestylesInteractionState state,
        string optionId)
    {
        if (!TryCurrent(state, out CharacterCreationLifestyleConfiguration current)
            || CreationLifestylesPhoneAuthority.ResolveUniqueSelectableOption(state, optionId) is not { } option)
        {
            return false;
        }
        _current = current with
        {
            BaseLifestyleOptionId = option.OptionId,
            IncrementId = option.DefaultIncrementId,
            Area = string.Equals(current.StyleId, CharacterCreationLifestyleStyleIds.Standard, StringComparison.Ordinal)
                ? 0 : state.Authority.Mechanics is not null ? current.Area : Math.Min(current.Area, option.MaximumArea),
            Comforts = string.Equals(current.StyleId, CharacterCreationLifestyleStyleIds.Standard, StringComparison.Ordinal)
                ? 0 : state.Authority.Mechanics is not null ? current.Comforts : Math.Min(current.Comforts, option.MaximumComforts),
            Security = string.Equals(current.StyleId, CharacterCreationLifestyleStyleIds.Standard, StringComparison.Ordinal)
                ? 0 : state.Authority.Mechanics is not null ? current.Security : Math.Min(current.Security, option.MaximumSecurity),
            BonusLifestylePoints = option.AllowsBonusLifestylePoints
                ? current.BonusLifestylePoints : 0,
            Qualities = current.Qualities.Where(quality => !quality.IsBuiltIn).ToArray()
        };
        return true;
    }

    public bool TrySetName(CharacterCreationLifestylesInteractionState state, string? value)
        => TrySetText(state, value, current => current with { Name = value! }, requireNonEmpty: true);

    public bool TrySetCity(CharacterCreationLifestylesInteractionState state, string? value)
        => TrySetText(state, value, current => current with { City = value! });

    public bool TrySetDistrict(CharacterCreationLifestylesInteractionState state, string? value)
        => TrySetText(state, value, current => current with { District = value! });

    public bool TrySetBorough(CharacterCreationLifestylesInteractionState state, string? value)
        => TrySetText(state, value, current => current with { Borough = value! });

    public bool TrySetStyle(CharacterCreationLifestylesInteractionState state, string styleId)
    {
        if (!TryCurrent(state, out CharacterCreationLifestyleConfiguration current)
            || !CharacterCreationLifestyleStyleIds.All.Contains(styleId))
        {
            return false;
        }
        bool standard = string.Equals(styleId, CharacterCreationLifestyleStyleIds.Standard, StringComparison.Ordinal);
        _current = current with
        {
            StyleId = styleId,
            Area = standard ? 0 : current.Area,
            Comforts = standard ? 0 : current.Comforts,
            Security = standard ? 0 : current.Security,
            BonusLifestylePoints = standard ? 0 : current.BonusLifestylePoints
        };
        return true;
    }

    public bool TrySetIncrements(CharacterCreationLifestylesInteractionState state, int value)
        => TrySetInt(state, value, 1, 1200, current => current with { Increments = value });

    public bool TrySetPercentage(CharacterCreationLifestylesInteractionState state, decimal value)
    {
        if (!TryCurrent(state, out CharacterCreationLifestyleConfiguration current)
            || value <= 0m || value > 1000m)
        {
            return false;
        }
        _current = current with { Percentage = value };
        return true;
    }

    public bool TrySetRoommates(CharacterCreationLifestylesInteractionState state, int value)
        => TrySetInt(state, value, 0, 100, current => current with
        {
            Roommates = value,
            SplitCostWithRoommates = value > 0 && current.SplitCostWithRoommates
        });

    public bool TrySetSplit(CharacterCreationLifestylesInteractionState state, bool value)
    {
        if (!TryCurrent(state, out CharacterCreationLifestyleConfiguration current)
            || value && (current.Roommates == 0 || current.TrustFund))
        {
            return false;
        }
        _current = current with { SplitCostWithRoommates = value };
        return true;
    }

    public bool TrySetTrustFund(CharacterCreationLifestylesInteractionState state, bool value)
    {
        if (!TryCurrent(state, out CharacterCreationLifestyleConfiguration current))
            return false;
        _current = current with
        {
            TrustFund = value,
            Roommates = value ? 0 : current.Roommates,
            SplitCostWithRoommates = value ? false : current.SplitCostWithRoommates
        };
        return true;
    }

    public bool TrySetArea(CharacterCreationLifestylesInteractionState state, int value)
        => TrySetAspect(state, value, static aspects => aspects.MaximumAreaIncrease,
            static (current, selected) => current with { Area = selected });

    public bool TrySetComforts(CharacterCreationLifestylesInteractionState state, int value)
        => TrySetAspect(state, value, static aspects => aspects.MaximumComfortsIncrease,
            static (current, selected) => current with { Comforts = selected });

    public bool TrySetSecurity(CharacterCreationLifestylesInteractionState state, int value)
        => TrySetAspect(state, value, static aspects => aspects.MaximumSecurityIncrease,
            static (current, selected) => current with { Security = selected });

    public bool TrySetBonusLifestylePoints(CharacterCreationLifestylesInteractionState state, int value)
    {
        if (!TryCurrent(state, out CharacterCreationLifestyleConfiguration current)
            || CreationLifestylesPhoneAuthority.ResolveUniqueSelectableOption(
                state,
                current.BaseLifestyleOptionId) is not { AllowsBonusLifestylePoints: true }
            || value is < 0 or > 100)
        {
            return false;
        }
        _current = current with { BonusLifestylePoints = value };
        return true;
    }

    public bool TryToggleQuality(
        CharacterCreationLifestylesInteractionState state,
        string optionId,
        bool selected)
    {
        if (!TryCurrent(state, out CharacterCreationLifestyleConfiguration current)) return false;
        // Checking an already selected row must retain its instance, text provenance and flags.
        if (selected)
            return current.Qualities.Any(item => !item.IsBuiltIn && item.OptionId == optionId)
                || TryAddQuality(state, optionId);
        CharacterCreationLifestyleQualitySelection[] retained = current.Qualities
            .Where(item => item.IsBuiltIn
                || !string.Equals(item.OptionId, optionId, StringComparison.Ordinal))
            .ToArray();
        _current = current with { Qualities = retained };
        return true;
    }

    public bool TryAddQuality(CharacterCreationLifestylesInteractionState state, string optionId)
    {
        if (!TryCurrent(state, out var current)
            || CreationLifestylesPhoneAuthority.ResolveUniqueSelectableQuality(state, optionId) is not { } option
            || option.SelectionSemantics is not { AllowMultiple: true }
                && current.Qualities.Any(item => item.OptionId == optionId)) return false;
        _current = current with
        {
            Qualities = current.Qualities.Append(new CharacterCreationLifestyleQualitySelection(
                    option.SelectionSemantics is { AllowMultiple: true }
                        ? Guid.NewGuid() : DeterministicQualityIdentity(current.LifestyleId, optionId),
                    optionId,
                    Extra: string.Empty,
                    UseLifestylePoints: false,
                    IsFree: false,
                    IsBuiltIn: false))
                .OrderBy(item => item.InstanceId)
                .ToArray()
        };
        return true;
    }

    public bool TryRemoveQuality(CharacterCreationLifestylesInteractionState state, Guid instanceId)
    {
        if (!TryCurrent(state, out var current)
            || !current.Qualities.Any(item => item.InstanceId == instanceId && !item.IsBuiltIn)) return false;
        _current = current with { Qualities = current.Qualities.Where(item => item.InstanceId != instanceId).ToArray() };
        return true;
    }

    public bool TrySelectQualityText(CharacterCreationLifestylesInteractionState state, Guid instanceId, string choiceId)
    {
        if (!TryQuality(state, instanceId, out var selection, out var option)
            || option.Mechanics?.Prompt is not { } prompt) return false;
        var choices = prompt.Choices.Where(choice => choice.ChoiceId == choiceId).Take(2).ToArray();
        return choices is [var choice] && ReplaceQuality(state, selection with
        {
            Extra = choice.Text,
            TextSelection = new CharacterCreationLifestyleTextSelection("catalogue", choice.ChoiceId)
        });
    }

    public bool TrySetQualityText(CharacterCreationLifestylesInteractionState state, Guid instanceId, string? text)
    {
        text ??= string.Empty;
        if (!TryQuality(state, instanceId, out var selection, out var option)
            || option.Mechanics?.Prompt is { AllowCustom: false }
            || text.Length > CharacterCreationLifestylesRules.MaximumTextLength
            || option.Mechanics?.Prompt is null && text != text.Trim()
            || text.Any(character => char.IsControl(character) && character is not '\r' and not '\n' and not '\t')) return false;
        // Empty draft text is retained and reported by Core; it never becomes confirmable.
        return ReplaceQuality(state, selection with
        {
            Extra = text,
            TextSelection = option.Mechanics?.Prompt is null
                ? null : new CharacterCreationLifestyleTextSelection("custom", null)
        });
    }

    private bool TryQuality(CharacterCreationLifestylesInteractionState state, Guid instanceId,
        out CharacterCreationLifestyleQualitySelection selection, out CharacterCreationLifestyleQualityCatalogOption option)
    {
        selection = null!; option = null!;
        if (!TryCurrent(state, out var current)) return false;
        var matches = current.Qualities.Where(item => item.InstanceId == instanceId && !item.IsBuiltIn).Take(2).ToArray();
        if (matches is not [var found]
            || CreationLifestylesPhoneAuthority.ResolveUniqueSelectableQuality(state, found.OptionId) is not { } resolved) return false;
        selection = found; option = resolved;
        return true;
    }

    private bool ReplaceQuality(CharacterCreationLifestylesInteractionState state, CharacterCreationLifestyleQualitySelection selection)
    {
        if (!TryCurrent(state, out var current)) return false;
        _current = current with { Qualities = current.Qualities.Select(item => item.InstanceId == selection.InstanceId ? selection : item).ToArray() };
        return true;
    }

    public bool HasChanges(CharacterCreationLifestylesInteractionState state)
        => TryCurrent(state, out CharacterCreationLifestyleConfiguration current)
           && (_original is null || !ConfigurationEquals(_original, current));

    public CharacterCreationLifestyleMutationInput? ToInput(
        CharacterCreationLifestylesInteractionState state)
        => TryCurrent(state, out CharacterCreationLifestyleConfiguration current)
           && HasChanges(state)
            ? new CharacterCreationLifestyleMutationInput(_mutationKind, current.LifestyleId, current)
                { DisplayOwnerContext = state.DisplayOwnerContext }
            : null;

    public CharacterCreationLifestyleMutationInput? ToDeleteInput(
        CharacterCreationLifestylesInteractionState state)
        => TryCurrent(state, out CharacterCreationLifestyleConfiguration current)
           && string.Equals(_mutationKind, CharacterCreationLifestyleMutationKinds.Edit, StringComparison.Ordinal)
            ? new CharacterCreationLifestyleMutationInput(
                CharacterCreationLifestyleMutationKinds.Delete,
                current.LifestyleId,
                Configuration: null)
                { DisplayOwnerContext = state.DisplayOwnerContext }
            : null;

    private bool TrySetText(
        CharacterCreationLifestylesInteractionState state,
        string? value,
        Func<CharacterCreationLifestyleConfiguration, CharacterCreationLifestyleConfiguration> update,
        bool requireNonEmpty = false)
    {
        value ??= string.Empty;
        if (!TryCurrent(state, out CharacterCreationLifestyleConfiguration current)
            || requireNonEmpty && value.Length == 0
            || value.Length > 1024
            || !string.Equals(value, value.Trim(), StringComparison.Ordinal)
            || value.Any(character => char.IsControl(character)
                && character is not '\r' and not '\n' and not '\t'))
        {
            return false;
        }
        _current = update(current);
        return true;
    }

    private bool TrySetInt(
        CharacterCreationLifestylesInteractionState state,
        int value,
        int minimum,
        int maximum,
        Func<CharacterCreationLifestyleConfiguration, CharacterCreationLifestyleConfiguration> update)
    {
        if (!TryCurrent(state, out CharacterCreationLifestyleConfiguration current)
            || value < minimum || value > maximum)
        {
            return false;
        }
        _current = update(current);
        return true;
    }

    private bool TrySetAspect(
        CharacterCreationLifestylesInteractionState state,
        int value,
        Func<CharacterCreationLifestyleAspectProjection, int> maximum,
        Func<CharacterCreationLifestyleConfiguration, int, CharacterCreationLifestyleConfiguration> update)
    {
        if (!TryCurrent(state, out CharacterCreationLifestyleConfiguration current)
            || string.Equals(current.StyleId, CharacterCreationLifestyleStyleIds.Standard, StringComparison.Ordinal)
            || value is < 0 or > 100)
        {
            return false;
        }
        if (state.Authority.Mechanics is not null)
        {
            // Core projects the selected base plus every quality, including raised ceilings.
            // Keep out-of-range retained values visible until the user explicitly corrects them.
            CharacterCreationLifestylesRules.TryProject(current, state.Authority, out var projection, out _);
            if (projection.Aspects is not { } aspects || value > maximum(aspects)) return false;
        }
        _current = update(current, value);
        return true;
    }

    private bool TryCurrent(
        CharacterCreationLifestylesInteractionState state,
        out CharacterCreationLifestyleConfiguration current)
    {
        current = _current!;
        return _current is not null
               && Matches(state, _current.LifestyleId, _mutationKind);
    }

    private static Guid DeterministicQualityIdentity(Guid lifestyleId, string optionId)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(
            "chummer.android.creation-lifestyle-quality/v1\0"
            + lifestyleId.ToString("D") + "\0" + optionId));
        return new Guid(hash.AsSpan(0, 16));
    }

    private static bool ConfigurationEquals(
        CharacterCreationLifestyleConfiguration left,
        CharacterCreationLifestyleConfiguration right)
        => left with { Qualities = [] } == right with { Qualities = [] }
           && left.Qualities.OrderBy(item => item.InstanceId)
               .SequenceEqual(right.Qualities.OrderBy(item => item.InstanceId));
}

internal static class CreationLifestylesPhoneAuthority
{
    public static bool IsBound(
        CharacterCreationLifestylesInteractionState state,
        CharacterOverviewState overview)
        => overview.Profile?.Created == false
           && state.DisplayOwnerContext == overview.DisplayOwnerContext
           && overview.WorkspaceId is { } workspaceId
           && overview.CreationWizard is { CharacterCreated: false } wizard
           && state.Binding.WorkspaceId == workspaceId
           && state.Binding.WorkspaceRevision == overview.ContentRevision
           && state.Binding.ContentRevision == overview.ContentRevision
           && state.Binding.SavedRevision == overview.SavedRevision
           && string.Equals(state.Binding.ContentDigest, wizard.ContentDigest, StringComparison.Ordinal)
           && string.Equals(wizard.WorkspaceId, workspaceId.Value, StringComparison.Ordinal)
           && wizard.WorkspaceRevision == overview.ContentRevision
           && IsDigest(state.SnapshotDigest)
           && IsDigest(state.Binding.ContentDigest)
           && !string.IsNullOrWhiteSpace(state.Binding.AuxiliaryStateDigest)
           && IsDigest(state.Binding.SourceDigest)
           && IsDigest(state.Binding.RulesDigest)
           && IsDigest(state.Binding.RuntimeDigest)
           && state.Blockers.All(blocker => !string.IsNullOrWhiteSpace(blocker))
           && state.Lifestyles.All(IsExactProjection)
           && state.Lifestyles.Select(item => item.Configuration.LifestyleId).Distinct().Count()
                == state.Lifestyles.Count;

    public static bool IsReady(
        CharacterCreationLifestylesInteractionState state,
        CharacterOverviewState overview)
        => IsBound(state, overview)
           && state.CanEdit
           && state.Blockers.Count == 0
           && state.Budget.IsExact
           && state.Budget.Blockers.Count == 0
           && state.Authority.IsAuthoritative
           && state.Authority.Blockers.Count == 0
           && state.Authority.LifestyleOptions.Any(option =>
               option.IsSelectable && option.EligibilityIsExact && option.Blockers.Count == 0);

    public static CharacterCreationLifestyleCatalogOption? ResolveUniqueSelectableOption(
        CharacterCreationLifestylesInteractionState state,
        string optionId)
    {
        CharacterCreationLifestyleCatalogOption[] matches = state.Authority.LifestyleOptions
            .Where(option => string.Equals(option.OptionId, optionId, StringComparison.Ordinal))
            .Take(2)
            .ToArray();
        return matches is [{ IsSelectable: true, EligibilityIsExact: true } option]
               && option.Blockers.Count == 0
            ? option
            : null;
    }

    public static CharacterCreationLifestyleQualityCatalogOption? ResolveUniqueSelectableQuality(
        CharacterCreationLifestylesInteractionState state,
        string optionId)
    {
        CharacterCreationLifestyleQualityCatalogOption[] matches = state.Authority.QualityOptions
            .Where(option => string.Equals(option.OptionId, optionId, StringComparison.Ordinal))
            .Take(2)
            .ToArray();
        return matches is [{ IsSelectable: true, EligibilityIsExact: true } option]
               && option.Blockers.Count == 0
            ? option
            : null;
    }

    public static CharacterCreationLifestyleProjection? ResolveUniqueLifestyle(
        CharacterCreationLifestylesInteractionState state,
        Guid lifestyleId)
    {
        CharacterCreationLifestyleProjection[] matches = state.Lifestyles
            .Where(item => item.Configuration.LifestyleId == lifestyleId)
            .Take(2)
            .ToArray();
        return matches is [var projection] && IsExactProjection(projection)
            ? projection
            : null;
    }

    public static bool IsExactProjection(CharacterCreationLifestyleProjection projection)
        => projection.Configuration.LifestyleId != Guid.Empty
           && projection.SourceId != Guid.Empty
           && IsDigest(projection.LifestyleDigest)
           && string.Equals(
               projection.LifestyleDigest,
               CharacterCreationLifestylesRules.ComputeProjectionDigest(projection),
               StringComparison.Ordinal);

    public static bool PreparedMatches(
        CharacterCreationLifestylePreparedPreview prepared,
        CharacterCreationLifestylesInteractionState state,
        CharacterOverviewState overview)
        => IsReady(state, overview)
           && prepared.DisplayOwnerContext == state.DisplayOwnerContext
           && BindingEquals(prepared.Binding, state.Binding)
           && string.Equals(prepared.LifestylesSnapshotDigest, state.SnapshotDigest, StringComparison.Ordinal)
           && prepared.LifestylesBefore.Count == state.Lifestyles.Count
           && prepared.LifestylesBefore.All(before => state.Lifestyles.Any(current =>
               current.Configuration.LifestyleId == before.Configuration.LifestyleId
               && string.Equals(current.LifestyleDigest, before.LifestyleDigest, StringComparison.Ordinal)))
           && prepared.Mutation.LifestyleId != Guid.Empty
           && prepared.RequiresExplicitConfirmation
           && prepared.CanConfirm
           && ProjectionCanConfirm(prepared, state)
           && prepared.Blockers.Count == 0
           && prepared.WritePlan.PreservesUntouchedSiblingState
           && prepared.WritePlan.PreservesNestedState
           && string.Equals(prepared.WritePlan.ContentDigestBefore, state.Binding.ContentDigest, StringComparison.Ordinal)
           && string.Equals(
               prepared.WritePlan.PlanDigest,
               CharacterCreationLifestylesRules.ComputePlanDigest(prepared.WritePlan),
               StringComparison.Ordinal)
           && string.Equals(
               prepared.PreviewDigest,
               CharacterCreationLifestylesRules.ComputePreviewDigest(new CharacterCreationLifestylePreview(
                   CharacterCreationLifestylesSchemas.PreviewV1,
                   CharacterCreationWizardStepIds.ContactsLifestyles,
                   prepared.Binding,
                   prepared.Mutation.MutationKind,
                   prepared.Before,
                   prepared.After,
                   prepared.BudgetBefore,
                   prepared.BudgetAfter,
                   prepared.WritePlan,
                   prepared.Blockers,
                   prepared.RequiresExplicitConfirmation,
                   prepared.CanConfirm,
                   prepared.PreviewDigest)),
               StringComparison.Ordinal)
           && prepared.IdempotencyKey is { Length: > 0 and <= 200 };

    internal static bool ProjectionCanConfirm(CharacterCreationLifestylePreparedPreview prepared,
        CharacterCreationLifestylesInteractionState state)
    {
        if (prepared.Mutation.MutationKind == CharacterCreationLifestyleMutationKinds.Delete)
            return prepared.After is null && prepared.Mutation.Configuration is null
                && prepared.Before?.Configuration.LifestyleId == prepared.Mutation.LifestyleId;
        return prepared.After is { } after && after.Economics.Blockers.Count == 0
            && prepared.Mutation.Configuration is { } configuration
            && configuration.LifestyleId == prepared.Mutation.LifestyleId
            && CharacterCreationLifestylesRules.TryProject(configuration, state.Authority, out var projected, out _)
            && string.Equals(projected.LifestyleDigest, after.LifestyleDigest, StringComparison.Ordinal);
    }

    public static bool ReceiptMatches(
        CharacterCreationLifestylePreparedPreview prepared,
        CharacterCreationLifestyleReceipt receipt)
        => receipt.WorkspaceId == prepared.Binding.WorkspaceId
           && receipt.LifestyleId == prepared.Mutation.LifestyleId
           && string.Equals(receipt.MutationKind, prepared.Mutation.MutationKind, StringComparison.Ordinal)
           && receipt.PreviousWorkspaceRevision == prepared.Binding.WorkspaceRevision
           && receipt.WorkspaceRevision == receipt.PreviousWorkspaceRevision + 1
           && receipt.PreviousContentRevision == prepared.Binding.ContentRevision
           && receipt.ContentRevision == receipt.PreviousContentRevision + 1
           && receipt.SavedRevision == receipt.ContentRevision
           && string.Equals(receipt.ContentDigestBefore, prepared.Binding.ContentDigest, StringComparison.Ordinal)
           && string.Equals(receipt.ContentDigestAfter, prepared.WritePlan.ContentDigestAfter, StringComparison.Ordinal)
           && IsDigest(receipt.ReceiptDigest)
           && string.Equals(receipt.ReceiptDigest,
               CharacterCreationLifestylesRules.ComputeReceiptDigest(receipt), StringComparison.Ordinal);

    public static bool RefreshedStateMatches(
        CharacterCreationLifestylePreparedPreview prepared,
        CharacterCreationLifestyleReceipt receipt,
        CharacterCreationLifestylesInteractionState refreshed,
        CharacterOverviewState overview)
        => IsReady(refreshed, overview)
           && refreshed.Binding.WorkspaceId == receipt.WorkspaceId
           && refreshed.Binding.WorkspaceRevision == receipt.WorkspaceRevision
           && refreshed.Binding.ContentRevision == receipt.ContentRevision
           && refreshed.Binding.SavedRevision == receipt.SavedRevision
           && string.Equals(refreshed.Binding.ContentDigest, receipt.ContentDigestAfter, StringComparison.Ordinal)
           && refreshed.Budget.Used == prepared.BudgetAfter.Used
           && refreshed.Budget.Remaining == prepared.BudgetAfter.Remaining
           && (prepared.After is null
               ? refreshed.Lifestyles.All(item => item.Configuration.LifestyleId != receipt.LifestyleId)
               : refreshed.Lifestyles.Any(item =>
                   item.Configuration.LifestyleId == receipt.LifestyleId
                   && string.Equals(item.LifestyleDigest, prepared.After.LifestyleDigest, StringComparison.Ordinal)));

    public static bool BindingEquals(
        CharacterCreationLifestyleBinding left,
        CharacterCreationLifestyleBinding right)
        => left == right;

    private static bool IsDigest(string? value)
        => value is { Length: 71 }
           && value.StartsWith("sha256:", StringComparison.Ordinal)
           && value.AsSpan(7).ToString().All(character =>
               character is >= '0' and <= '9' or >= 'a' and <= 'f');
}

// Presentation only: Core evaluates predicates and prices. No quality names or identities are embedded here.
internal static class CreationLifestyleDisplay
{
    internal static string Quality(CharacterCreationLifestyleQualitySelection selection,
        CharacterCreationLifestylesAuthority? authority)
    {
        string name = authority?.QualityOptions.FirstOrDefault(option => option.OptionId == selection.OptionId)?.Name
            ?? "Selected quality";
        string kind = selection.TextSelection?.Kind switch
        {
            "catalogue" => "catalogue",
            "custom" => "custom",
            null => "text",
            _ => "unverified text"
        };
        return name + (selection.Extra.Length == 0 ? string.Empty : $" · “{selection.Extra}” ({kind})")
            + (selection.IsBuiltIn ? " · included" : string.Empty);
    }

    internal static string Predicate(CharacterCreationLifestylePredicate predicate,
        CharacterCreationLifestylesAuthority authority)
    {
        if (predicate.Kind is "oneof" or "allof")
            return (predicate.Kind == "oneof" ? "one of (" : "all of (")
                + string.Join(", ", predicate.Children.Select(child => Predicate(child, authority))) + ")";
        string name = predicate.Value;
        if (Guid.TryParse(name, out var id))
            name = authority.QualityOptions.FirstOrDefault(option => option.SourceId == id)?.Name
                ?? authority.LifestyleOptions.FirstOrDefault(option => option.SourceId == id)?.Name
                ?? authority.Mechanics?.CharacterQualities.FirstOrDefault(fact => fact.SourceId == id)?.Name
                ?? "a source selection that is currently unavailable";
        return name + (predicate.Kind == "characterquality" ? " (character quality)" : string.Empty)
            + (predicate.Extra is null ? string.Empty : $" ({predicate.Extra})");
    }

    internal static string Blocker(string blocker, CharacterCreationLifestylesAuthority? authority = null)
    {
        if (authority is not null)
            foreach (var option in authority.QualityOptions)
            {
                bool Is(string code) => blocker == code + ":" + option.OptionId
                    || blocker.StartsWith(code + ":" + option.OptionId + ":", StringComparison.Ordinal);
                if (Is(CharacterCreationLifestyleMechanicsRules.PrerequisiteNotMet) && option.Mechanics is { } required)
                    return option.Name + " requires " + string.Join("; ", required.Required.Select(row => Predicate(row, authority))) + ".";
                if (Is(CharacterCreationLifestyleMechanicsRules.ExclusionMatched) && option.Mechanics is { } forbidden)
                    return option.Name + " cannot be combined with " + string.Join("; ", forbidden.Forbidden.Select(row => Predicate(row, authority))) + ".";
                if (Is(CharacterCreationLifestyleMechanicsRules.TextSelectionInvalid))
                    return "Choose a catalogue entry or permitted custom text for " + option.Name + ".";
                if (Is(CharacterCreationLifestylesBlockers.InvalidMutation))
                    return "Check the number of selected instances for " + option.Name + ".";
                if (Is(CharacterCreationLifestylesBlockers.UnsupportedSemantics))
                    return "Reopen this runner so its character qualities can be checked for " + option.Name + ".";
            }
        if (blocker.StartsWith("creation-lifestyles-stale-", StringComparison.Ordinal))
            return "This runner changed. Reopen lifestyles before reviewing the selection.";
        return blocker switch
        {
            CharacterCreationLifestylesBlockers.InsufficientFunds => "The selection costs more than the available starting nuyen.",
            CharacterCreationLifestylesBlockers.LifestylePointsExceeded => "The selection uses more lifestyle points than are available.",
            CharacterCreationLifestylesBlockers.NoChange => "There are no changes to review.",
            CharacterCreationLifestylesBlockers.LifestyleNotFound => "This lifestyle is no longer available. Reopen the list.",
            CharacterCreationLifestylesBlockers.InvalidMutation => "Check the entered values, aspect increase limits and selected qualities.",
            CharacterCreationLifestyleMechanicsRules.TextSelectionInvalid => "Choose valid text for each selected quality.",
            CharacterCreationLifestylesBlockers.UnsupportedSemantics => "These choices cannot be priced with the current rules. Choose another option.",
            _ => "The selection could not be verified. Reopen lifestyles before trying again."
        };
    }
}
