using System.Runtime.CompilerServices;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

internal sealed record CareerMagicScreen(CharacterOverviewState Display, CharacterCareerMagicRead? Catalog, CareerMagicPending? Pending)
{
    // Recovery uses the original command before any fresh source catalog is queried.
    public CharacterCareerInitiationFamily Family => Pending?.Initiation?.Quote.Family
        ?? Catalog?.Family ?? CharacterCareerInitiationFamily.Magic;
}
internal sealed record CareerMagicReview(CareerMagicScreen Screen, CharacterCareerPowerPlan? Power, CharacterCareerInitiationPlan? Initiation);
internal enum CareerMagicStatus { Unknown, Saved, NotApplied, Stale }
internal sealed record CareerMagicResolution(CareerMagicPending Pending, CareerMagicStatus Status);

public sealed partial class RunnerSessionCoordinator
{
    // Assigned by the separately proposed constructor hunk; no Finish Character body changes.
    private readonly ICareerMagicTransactions? _careerMagicTransactions;
    private readonly CareerMagicPendingStore? _careerMagicPendingStore;
    private readonly SemaphoreSlim _careerMagicGate = new(1, 1);
    private readonly ConditionalWeakTable<CareerMagicScreen, MagicScreenIssue> _careerMagicScreens = new();
    private readonly ConditionalWeakTable<CareerMagicReview, MagicIssue> _careerMagicReviews = new();
    private sealed record MagicIssue(string Digest);
    private sealed record MagicScreenIssue(string Digest, long Activation);

    // Reopening the same runner can leave both the saved revision and owner unchanged.
    // Use the same selection counter that fences the other playtime wizards.
    private long MagicActivation => CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration;

    private bool MagicOwnerCurrent(CharacterOverviewState display) => !_disposed
        && State.WorkspaceId == display.WorkspaceId && display.WorkspaceId is not null
        && display.DisplayOwnerContext is { IsValid: true } owner
        && State.DisplayOwnerContext == owner && State.Session.OwnerContext == owner
        && _shellPresenter.State.OwnerContext == owner
        && TryCaptureWorkspaceOwner(out var active) && active == owner;

    private bool MagicRevisionCurrent(CharacterOverviewState display, bool allowError = false) => MagicOwnerCurrent(display)
        && State.Profile?.Created == true && string.Equals(State.Rules?.GameEdition, "SR5", StringComparison.OrdinalIgnoreCase)
        && State.ContentRevision == display.ContentRevision && State.SavedRevision == display.SavedRevision
        && State.ContentRevision == State.SavedRevision && !State.IsDirty && !State.IsBusy
        && (allowError || State.Error is null) && State.ConflictState is null;

    private bool IsIssuedMagicScreen(CareerMagicScreen screen) => _careerMagicScreens.TryGetValue(screen, out var issue)
        && issue.Activation == MagicActivation
        && CharacterCareerInitiationRules.Digest(new { screen.Catalog, screen.Pending }) == issue.Digest;

    internal bool IsCareerMagicScreenCurrent(CareerMagicScreen screen) => IsIssuedMagicScreen(screen)
        && (screen.Pending is null ? MagicRevisionCurrent(screen.Display) : MagicOwnerCurrent(screen.Display));

    private static bool MagicCatalogMatches(CharacterCareerMagicRead catalog, CharacterOverviewState display)
        => display.WorkspaceId is { } workspace && display.DisplayOwnerContext is { } owner
        && catalog.Binding.OwnerId == owner.Owner.NormalizedValue && catalog.Binding.WorkspaceId == workspace.Value
        && catalog.Binding.OwnerAuthorityInstanceId == owner.AuthorityInstanceId
        && catalog.Binding.OwnerTransitionRevision == owner.TransitionRevision
        && catalog.Binding.WorkspaceRevision == display.ContentRevision && catalog.Binding.SavedRevision == display.SavedRevision;

    internal async Task<CareerMagicScreen?> LoadCareerMagicAsync(Func<bool> currentPage, CancellationToken token)
    {
        if (_careerMagicTransactions is null || _careerMagicPendingStore is null) return null;
        long activation = MagicActivation;
        var display = State;
        if (!MagicRevisionCurrent(display, allowError: true) || !currentPage() || token.IsCancellationRequested) return null;
        if (!await _careerMagicGate.WaitAsync(0, token)) throw new InvalidOperationException("Magic action busy.");
        try
        {
            var owner = display.DisplayOwnerContext!.Value;
            var id = display.WorkspaceId!.Value;
            var pending = await Task.Run(() => _careerMagicPendingStore.Read(owner, id), token);
            // A failed refresh may leave an error on an otherwise clean display. Only
            // its retained operation can be checked; fresh choices still require no error.
            if (!currentPage() || token.IsCancellationRequested || activation != MagicActivation
                || !MagicRevisionCurrent(display, allowError: pending is not null)) return null;
            // Recovery does not require the old source catalog to remain available.
            var catalog = pending is null ? await Task.Run(() => _careerMagicTransactions.Read(owner, id), token) : null;
            if (!currentPage() || token.IsCancellationRequested || activation != MagicActivation
                || !MagicRevisionCurrent(display, allowError: pending is not null)
                || catalog is not null && !MagicCatalogMatches(catalog, display)) return null;
            if (pending is null && (catalog is null || !catalog.Applicable)) return null;
            var screen = new CareerMagicScreen(display, catalog, pending);
            _careerMagicScreens.Add(screen, new(CharacterCareerInitiationRules.Digest(new { screen.Catalog, screen.Pending }), activation));
            return screen;
        }
        finally { _careerMagicGate.Release(); }
    }

    private void RequireMagicSelection(CareerMagicScreen screen)
    {
        if (!IsCareerMagicScreenCurrent(screen) || screen.Pending is not null
            || screen.Catalog is not { Applicable: true, AllowsOwnerManagedTransactions: true })
            throw new InvalidOperationException("Magic selection changed or campaign authority is unavailable.");
    }

    internal async Task<CharacterCareerInitiationQuote?> QuoteCareerInitiationAsync(CareerMagicScreen screen,
        CharacterCareerInitiationSelection selection, Func<bool> currentPage, CancellationToken token)
    {
        RequireMagicSelection(screen);
        if (!Enum.IsDefined(selection.Mode) || screen.Family != CharacterCareerInitiationFamily.Resonance
            && (selection.Mode != CharacterCareerInitiationMode.GradeAndBenefit || selection.TargetGradeId is not null)) return null;
        if (!currentPage() || !await _careerMagicGate.WaitAsync(0, token)) return null;
        try
        {
            RequireMagicSelection(screen);
            var quote = await Task.Run(() => _careerMagicTransactions!.QuoteInitiation(screen.Display.DisplayOwnerContext!.Value,
                screen.Display.WorkspaceId!.Value, selection), token);
            if (!currentPage() || !IsCareerMagicScreenCurrent(screen) || quote is null
                || quote.Selection != selection || quote.Family != screen.Family) return null;
            var binding = quote.Binding;
            var catalog = screen.Catalog!.Binding;
            return binding.OwnerId == catalog.OwnerId && binding.WorkspaceId == catalog.WorkspaceId
                && binding.OwnerAuthorityInstanceId == catalog.OwnerAuthorityInstanceId
                && binding.OwnerTransitionRevision == catalog.OwnerTransitionRevision
                && binding.WorkspaceRevision == catalog.WorkspaceRevision && binding.SavedRevision == catalog.SavedRevision
                && binding.DocumentDigest == catalog.CharacterDigest && binding.AuxiliaryDigest == catalog.AuxiliaryDigest ? quote : null;
        }
        finally { _careerMagicGate.Release(); }
    }

    internal async Task<CareerMagicReview?> ReviewCareerPowerAsync(CareerMagicScreen screen, CharacterCareerMagicPowerTarget target,
        Func<bool> currentPage, CancellationToken token)
    {
        RequireMagicSelection(screen);
        if (screen.Family != CharacterCareerInitiationFamily.Magic) return null;
        if (!screen.Catalog!.Choices.SelectMany(x => x.Targets).Any(x => ReferenceEquals(x, target))
            || !target.Plan.Quote.HasEnoughPoints || !currentPage() || !await _careerMagicGate.WaitAsync(0, token)) return null;
        try
        {
            var plan = target.Plan;
            var binding = screen.Catalog.Binding;
            if (plan.Command.ReadBinding != binding
                || plan.OwnerId != binding.OwnerId || plan.WorkspaceId != binding.WorkspaceId
                || plan.ExpectedWorkspaceRevision != binding.WorkspaceRevision || plan.ExpectedSavedRevision != binding.SavedRevision
                || plan.ExpectedCharacterDigest != binding.CharacterDigest || plan.ExpectedAuxiliaryDigest != binding.AuxiliaryDigest) return null;
            var reviewed = await Task.Run(() => _careerMagicTransactions!.ReviewPower(screen.Display.DisplayOwnerContext!.Value,
                screen.Display.WorkspaceId!.Value, plan.Command), token);
            if (!currentPage() || !IsCareerMagicScreenCurrent(screen)
                || !CharacterCareerInitiationRules.Same(reviewed.Plan, plan)) return null;
            return IssueMagicReview(new(screen, reviewed.Plan, null));
        }
        finally { _careerMagicGate.Release(); }
    }

    internal async Task<CareerMagicReview?> ReviewCareerInitiationAsync(CareerMagicScreen screen,
        CharacterCareerInitiationQuote displayed, Func<bool> currentPage, CancellationToken token)
    {
        var quote = await QuoteCareerInitiationAsync(screen, displayed.Selection, currentPage, token);
        if (quote is not { CanApply: true } || !CharacterCareerInitiationRules.Same(quote, displayed)) return null;
        var plan = new CharacterCareerInitiationPlan(Guid.NewGuid(), quote, DateTime.SpecifyKind(DateTime.Today, DateTimeKind.Unspecified));
        return CharacterCareerInitiationRules.IsValid(plan) ? IssueMagicReview(new(screen, null, plan)) : null;
    }

    private CareerMagicReview IssueMagicReview(CareerMagicReview review)
    {
        _careerMagicReviews.Add(review, new(CharacterCareerInitiationRules.Digest(new { review.Power, review.Initiation })));
        return review;
    }
}
