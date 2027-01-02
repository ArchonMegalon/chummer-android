using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;

namespace Chummer.Android.Native;

public sealed partial class CreationCompletionPage
{
    // One settled request, several independently reviewed selections. The controls
    // can pick a review, never supply allocations, prices, or a new operation.
    private sealed record StarterPlan(StarterGroup Keep, CharacterCreationCompletionDraftReview Draft);
    private CompletionAssistantProposal? _comparedProposal;
    private readonly List<StarterPlan> _starterPlans = [];
    private CharacterCreationCompletionReview? _lastExplained;
    private bool _comparisonIncomplete;

    private CharacterCreationCompletionReview? SelectedStarterReview =>
        _draftReview is { } draft && Coordinator.IsCreationCompletionDraftReviewCurrent(draft)
            ? draft.Review
            : _excludedGroups == StarterGroup.None ? _proposal?.Evaluation.Value?.Review : null;

    private void ForgetStarterPlans()
    {
        foreach (var plan in _starterPlans)
            if (!ReferenceEquals(plan.Draft, _draftReview))
                Coordinator.RetireUnappliedDraftReview(plan.Draft);
        _starterPlans.Clear();
        _comparedProposal = null;
        _lastExplained = null;
        _comparisonIncomplete = false;
    }

    // Keep a useful set of recommendations in each option. Prefer alternatives
    // that retain the requested primary skill. Never offer an unchanged copy.
    internal static StarterGroup[] AlternativeStarterPlans(StarterGroup changes, bool otherChanges)
    {
        StarterGroup[] preferences = [StarterGroup.Qualities, StarterGroup.Attributes,
            StarterGroup.Spells, StarterGroup.Skills];
        return preferences.Where(group => (changes & group) != 0 && (otherChanges || changes != group))
            .Take(2).ToArray();
    }

    private StarterGroup[] PlanChoices(CompletionAssistantProposal proposal, CharacterCreationCompletionReview review)
    {
        if (_inputs is not { } inputs) return [];
        var s = review.Request.Selections;
        bool otherChanges = s.Contacts.Any(c => !inputs.Contacts.Contacts.Any(prior => prior.ContactId == c.ContactId))
            || s.Lifestyles.Any(l => !inputs.Lifestyles.Lifestyles.Any(prior => prior.LifestyleId == l.LifestyleId))
            || review.Loadout is { PurchaseCost: > 0 } || review.Vehicles is { NoPurchase: false, QuotedCost: > 0 };
        return AlternativeStarterPlans(Coordinator.ChangedStarterGroups(proposal), otherChanges);
    }

    private void RenderStarterPlans(CompletionAssistantProposal proposal, long appearance, long render)
    {
        if (_proposalNeedingStatus is not null || !ProposalCurrent(proposal)) return;
        var review = SelectedStarterReview;
        if (review is null)
        {
            if (_excludedGroups != StarterGroup.None)
            {
                var pending = StarterExplanationHeader();
                var guidance = NativeTheme.Body(Copy("Plans.Changed", "Review your changes to update Rook’s explanation and the costs."));
                guidance.AutomationId = "creation-completion-rook-pending";
                pending.Add(guidance);
                _body.Add(pending);
            }
            return;
        }

        _body.Add(StarterExplanation(proposal, review, _excludedGroups));
        if (!ReferenceEquals(_lastExplained, review) && !_busy && !_leaving && !_applyStarted)
        {
            _lastExplained = review;
            // A new view starts at the top. Only reset a mounted preview that was scrolled down.
            if (_suggestionScroll.IsLoaded && _suggestionScroll.Handler is not null && _suggestionScroll.ScrollY > 0)
                _ = ShowStarterExplanationAsync(appearance);
        }
        if (_review is not null || _draftReview is not { } selected || _applyStarted
            || !Coordinator.IsCreationCompletionDraftReviewCurrent(selected)) return;
        if (_starterPlans.Count > 1 && ReferenceEquals(_comparedProposal, proposal)
            && _starterPlans.Any(row => ReferenceEquals(row.Draft, selected)))
        {
            _body.Add(NativeTheme.Eyebrow(Copy("Plans.CompareHeading", "Compare starter plans")));
            foreach (var option in _starterPlans)
            {
                if (!Coordinator.IsCreationCompletionDraftReviewCurrent(option.Draft)) continue;
                bool active = ReferenceEquals(selected, option.Draft);
                string name = PlanName(option.Keep);
                var button = NativeTheme.SecondaryButton(active
                    ? CreationFlowStrings.Format("Completion.Plans.Selected", "Selected · {0}", name) : name);
                button.AutomationId = "creation-completion-plan-" +
                    (option.Keep == StarterGroup.None ? "full" : option.Keep.ToString().ToLowerInvariant());
                button.HeightRequest = -1;
                button.MinimumHeightRequest = 48;
                button.IsEnabled = !active && !_busy && !_confirming;
                button.Clicked += (_, _) =>
                {
                    if (!button.IsEnabled || !ReferenceEquals(button.Parent, _body) || !Current(appearance, render)
                        || _busy || _confirming || _applyStarted || _discarding || _leaving
                        || !ReferenceEquals(_comparedProposal, proposal) || !ProposalCurrent(proposal)
                        || !ReferenceEquals(_draftReview, selected)
                        || !_starterPlans.Any(row => ReferenceEquals(row, option))
                        || !Coordinator.IsCreationCompletionDraftReviewCurrent(option.Draft)) return;
                    _excludedGroups = option.Keep;
                    _draftReview = option.Draft;
                    _review = null;
                    _roll = string.Empty;
                    _rollVersion++;
                    _idempotencyKey = null;
                    _blockers = option.Keep == StarterGroup.None
                        ? RequiredProposalBlockers(proposal, proposal.Evaluation.Blockers) : [];
                    Refresh();
                };
                _body.Add(button);
                _body.Add(NativeTheme.Body(BudgetText(option.Draft.Review.Balances), NativeTheme.Muted));
            }
        }
        else if (_excludedGroups == StarterGroup.None && PlanChoices(proposal, review).Length != 0)
        {
            _body.Add(NativeTheme.Body(Copy("Plans.Scope",
                "Compare variations of this suggestion. Each keeps some of your choices. Checking them sends no new AI request."), NativeTheme.Muted));
            AddAction(_body, Copy("Plans.Compare", "Compare starter plans"), "creation-completion-compare-plans",
                () => CompareStarterPlansAsync(proposal, selected, appearance, render), appearance, render,
                !_busy && !_confirming && !_discarding);
        }
        if (_comparisonIncomplete)
            _body.Add(NativeTheme.Body(Copy("Plans.Limited",
                "Some variations could not be verified. Only checked plans are available."), NativeTheme.Muted));
    }

    private async Task CompareStarterPlansAsync(CompletionAssistantProposal proposal,
        CharacterCreationCompletionDraftReview original, long appearance, long render)
    {
        long version = _inputVersion;
        bool CurrentPlan() => CurrentInput(appearance, version) && !_applyStarted && !_confirming
            && !_discarding && _review is null && _excludedGroups == StarterGroup.None
            && ReferenceEquals(_draftReview, original) && ProposalCurrent(proposal)
            && Coordinator.IsCreationCompletionDraftReviewCurrent(original);
        if (_busy || !Current(appearance, render) || !CurrentPlan() || _starterPlans.Count > 1) return;
        var choices = PlanChoices(proposal, original.Review);
        if (choices.Length == 0) return;
        var token = ReadToken;
        _busy = true;
        var analysis = BeginReadAnalysis(new(CompletionAnalysisStage.FinalReview, 0, choices.Length), CurrentPlan, token);
        analysis.StarterSummary = () => !token.IsCancellationRequested && _proposalNeedingStatus is null
            && !_leaving && CurrentPlan() ? StarterExplanation(proposal, original.Review, StarterGroup.None) : null;
        var prepared = new List<StarterPlan>();
        try
        {
            for (int i = 0; i < choices.Length; i++)
            {
                if (!CurrentPlan()) return;
                analysis.IndeterminateStatus = CreationFlowStrings.Format("Completion.Plans.Checking",
                    "Checking variation {0} of {1}…", i + 1, choices.Length);
                if (i == 0) Refresh();
                else UpdateReadProgress();
                var result = await Coordinator.ReviewSelectedDraftAsync(proposal, choices[i], token);
                if (result is not { Outcome: CharacterCreationFoundationOutcomes.Success,
                    Value: { } draft, Blockers.Count: 0 })
                {
                    // A specific combination can be illegal. Never probe another
                    // after a failed admission, stale request or unknown outcome.
                    if (result.Outcome == CharacterCreationFoundationOutcomes.Invalid && CurrentPlan()) continue;
                    break;
                }
                if (!CurrentPlan() || !Coordinator.IsCreationCompletionDraftReviewCurrent(draft))
                {
                    Coordinator.RetireUnappliedDraftReview(draft);
                    return;
                }
                prepared.Add(new(choices[i], draft));
            }
            if (!CurrentPlan()) return;
            ForgetStarterPlans();
            _comparedProposal = proposal;
            _comparisonIncomplete = prepared.Count != choices.Length;
            _starterPlans.Add(new(StarterGroup.None, original));
            _starterPlans.AddRange(prepared);
            prepared.Clear();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (CurrentPlan())
            {
                _comparedProposal = proposal;
                _comparisonIncomplete = true;
            }
        }
        finally
        {
            foreach (var plan in prepared) Coordinator.RetireUnappliedDraftReview(plan.Draft);
            EndReadAnalysis(analysis);
            if (IsCurrentAppearanceGeneration(appearance))
            {
                _busy = false;
                Refresh();
            }
        }
    }

    private async Task ShowStarterExplanationAsync(long appearance)
    {
        try
        {
            await _suggestionScroll.ScrollToAsync(0, 0, animated: false);
        }
        catch (OperationCanceledException) { }
        catch (InvalidOperationException) when (_suggestionScroll.Handler is null || !IsCurrentPage(appearance)) { }
    }

    private static VerticalStackLayout StarterExplanationHeader()
    {
        var summary = new VerticalStackLayout { AutomationId = "creation-completion-rook", Spacing = 6 };
        var title = new Grid { ColumnSpacing = 8, ColumnDefinitions =
            { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        Label heading = NativeTheme.Title(Copy("Plans.Heading", "Why this plan?"), 18);
        heading.AutomationId = "creation-completion-rook-heading";
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
        title.Add(heading, 0, 0);
        title.Add(NativeTheme.Body("Rook", NativeTheme.Muted), 1, 0);
        summary.Add(title);
        return summary;
    }

    internal static VerticalStackLayout StarterExplanation(CompletionAssistantProposal proposal,
        CharacterCreationCompletionReview review, StarterGroup keep)
    {
        var summary = StarterExplanationHeader();
        var reasons = StarterRookSkills.Explain(proposal, review);
        string? kept = KeepReason(keep);
        var reason = NativeTheme.Body(kept ?? reasons.FirstOrDefault()
            ?? Copy("Plans.Start", "These choices fill gaps in your current build. You can still change them before saving."));
        reason.AutomationId = "creation-completion-rook-reason";
        summary.Add(reason);
        // A kept-group note is separate from the three bounded skill facts.
        foreach (var detail in reasons.Skip(kept is null ? 1 : 0))
            summary.Add(NativeTheme.Body(detail));

        if (review.Vehicles is { RequirementsSatisfied: true, Blockers.Count: 0 } vehicles
            && review.Request.Selections.Vehicles?.Requirements is
            { Mobility: CharacterCreationMobilityRequirement.OwnedTransport, Drones: CharacterCreationDroneRequirement.OwnedDrone } needs
            && needs.IsValid())
            summary.Add(NativeTheme.Body(CreationFlowStrings.Format("Completion.Plans.Rigger",
                "The transport and drone meet your minimums of {0} seats and Pilot {1}. The vehicle quote uses {2} ¥.",
                needs.MinimumSeats, needs.MinimumDronePilot, Number(vehicles.QuotedCost))));

        if (TradeOff(keep, proposal, review) is string tradeOff)
            summary.Add(NativeTheme.Body(tradeOff));
        Label budget = NativeTheme.Body(BudgetText(review.Balances), NativeTheme.Muted);
        budget.AutomationId = "creation-completion-rook-budget";
        summary.Add(budget);
        return summary;
    }

    private static string? TradeOff(StarterGroup keep, CompletionAssistantProposal proposal, CharacterCreationCompletionReview review)
    {
        if (keep != StarterGroup.None
            && proposal.Evaluation.Value?.Review.Balances.RemainingCreationKarma is int full
            && review.Balances.RemainingCreationKarma is int remaining && full != remaining)
            return remaining > full
                ? CreationFlowStrings.Format("Completion.Plans.MoreKarma",
                    "You keep {0} more Karma than with the full suggestion.", (long)remaining - full)
                : CreationFlowStrings.Format("Completion.Plans.LessKarma",
                    "You have {0} less Karma than with the full suggestion.", (long)full - remaining);
        if (review.Request.Selections.SkillKarmaPurchases is { Count: > 0 }
            && review.Balances.SkillsKarmaCost is > 0)
            return CreationFlowStrings.Format("Completion.Plans.Training",
                "The skills use {0} Karma, leaving less for other choices.", Number(review.Balances.SkillsKarmaCost));
        if (review.Loadout is { PurchaseCost: > 0, Blockers.Count: 0 } loadout)
            return CreationFlowStrings.Format("Completion.Plans.Equipment",
                "Weapons and armor use {0} ¥ of your budget, leaving less for gear and lifestyle.", Number(loadout.PurchaseCost));
        return null;
    }

    private static string BudgetText(CharacterCreationCompletionPoolBalances b)
        => CreationFlowStrings.Format("Completion.Plans.Remaining", "Remaining · {0} Karma · {1} ¥",
            Number(b.RemainingCreationKarma), Number(b.RemainingNuyen));

    private static string PlanName(StarterGroup keep) => keep switch
    {
        StarterGroup.Attributes => Copy("Plans.Attributes", "Keep my attributes"),
        StarterGroup.Skills => Copy("Plans.Skills", "Keep my skills and languages"),
        StarterGroup.Qualities => Copy("Plans.Qualities", "Keep my qualities"),
        StarterGroup.Spells => Copy("Plans.Spells", "Keep my spells"),
        _ => Copy("Plans.Full", "Full suggestion")
    };

    private static string? KeepReason(StarterGroup keep) => keep switch
    {
        StarterGroup.Attributes => Copy("Plans.SkipAttributes", "This keeps your current attributes. You can allocate those points yourself, but you give up the suggested increases."),
        StarterGroup.Skills => Copy("Plans.SkipSkills", "This keeps your skills and languages. You decide where to spend the training points instead of taking the proposed ratings."),
        StarterGroup.Qualities => Copy("Plans.SkipQualities", "This keeps your current qualities. You skip both the benefits and the drawbacks of the suggested changes."),
        StarterGroup.Spells => Copy("Plans.SkipSpells", "This keeps your spells. You choose the extra spells yourself and give up their effects for now."),
        StarterGroup.None => null,
        _ => Copy("Plans.Custom", "This plan keeps the groups you unchecked. Only the remaining suggestions are included.")
    };

    private static int? SelectedRating(CharacterCreationCompletionReview review, CompletionChoiceIdentity choice)
    {
        var skills = review.Skills;
        if (skills is null) return null;
        if (choice.Domain == CompletionChoiceDomain.Attribute)
            return skills.Attributes.Attributes.FirstOrDefault(row => row.AttributeId == choice.SourceId && row.IsEnabled)?.Current;
        if (choice.Domain == CompletionChoiceDomain.SkillGroup)
            return skills.SkillGroups.FirstOrDefault(row => row.GroupId == choice.SourceId && row.IsEnabled)?.Rating;
        var kind = choice.Domain == CompletionChoiceDomain.ActiveSkill
            ? CharacterCreationSkillKinds.Active : CharacterCreationSkillKinds.Knowledge;
        var skill = skills.Skills.FirstOrDefault(row => row.SourceSkillId == choice.SourceId && row.Kind == kind && row.IsEnabled);
        return skill?.EffectiveRating ?? skill?.Rating;
    }
}
