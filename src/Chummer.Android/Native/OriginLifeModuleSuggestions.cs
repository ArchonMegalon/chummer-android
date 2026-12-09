using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.LifeModules;
using Chummer.Application.Owners;
using Chummer.Contracts.LifeModules;
using Chummer.Presentation.OriginBooks;
using Chummer.Run.Contracts.Community;

namespace Chummer.Android.Native;

// The caller owns live Core/workspace validation. A page snapshot alone cannot
// detect an account switch away/back or a revision change outside this page.
internal sealed class OriginLifeModuleSuggestionSession(IAndroidLifeModuleSuggestionTransport account,
    OwnerContextStamp owner, int settingYear, Func<LifeModuleOriginDossierDraftCheckpoint, bool> isCurrent,
    CharacterCreationLifeModuleCatalogProjection catalog)
{
    internal int SettingYear => settingYear;
    internal CharacterCreationLifeModuleCatalogProjection Catalog => catalog;
    internal bool IsCurrent(LifeModuleOriginDossierDraftCheckpoint checkpoint)
        => owner.IsValid && checkpoint.OwnerId == owner.Owner.Value && isCurrent(checkpoint);

    internal bool SupportsStoryConsent => account is IAndroidLifeModuleSuggestionConsentTransport;

    internal AndroidLifeModuleSuggestionConsentScope ConsentScope(LifeModuleOriginDossierDraftCheckpoint checkpoint)
        => new(checkpoint.WorkspaceId, AndroidLifeModuleSuggestions.Hash(new
        {
            LifeModuleSuggestionConsentStore.DisclosureVersion,
            owner = owner.Owner.Value,
            checkpoint.WorkspaceId,
            checkpoint.Projection.ArcSeedId,
            checkpoint.Projection.CurrentTurn.RulesetId,
            checkpoint.Projection.CurrentTurn.Locale,
            settingYear,
            checkpoint.BoundSourceDigest,
            checkpoint.BoundRulesDigest,
            checkpoint.BoundRuntimeDigest,
            checkpoint.LtdProvenance.Schema,
            checkpoint.LtdProvenance.State,
            checkpoint.LtdProvenance.ProviderId,
            checkpoint.LtdProvenance.ProviderModelId,
            checkpoint.LtdProvenance.ProviderRouteReceiptDigest,
            checkpoint.LtdProvenance.IsVerified
            // Accepted answers/revisions are authorized story progress, not a
            // new disclosure. Each request still binds the exact checkpoint,
            // decision, prompt, source, context and turn seed in the protocol.
        }));

    internal async Task<AndroidLifeModuleSuggestionConsentResult> ConsentAsync(
        LifeModuleOriginDossierDraftCheckpoint checkpoint, bool? acknowledged, Func<bool> pageCurrent)
    {
        bool Current() => pageCurrent() && IsCurrent(checkpoint);
        if (!Current()) return new("stale");
        if (account is not IAndroidLifeModuleSuggestionConsentTransport consent) return new("unavailable");
        var result = await consent.LifeModuleSuggestionConsentAsync(owner, ConsentScope(checkpoint), acknowledged, Current);
        return Current() ? result : new("stale");
    }

    internal async Task<AndroidLifeModuleSuggestionResult> ReadPreparedAsync(
        LifeModuleOriginDossierDraftCheckpoint checkpoint, AndroidLifeModuleSuggestionInput input,
        Func<bool> pageCurrent, bool explicitRecovery = false)
    {
        bool Current() => pageCurrent() && IsCurrent(checkpoint);
        if (!Current()) return new("stale");
        if (account is not IAndroidLifeModuleSuggestionConsentTransport consent) return new("unavailable");
        var result = await consent.PreparedLifeModuleSuggestionsAsync(owner, ConsentScope(checkpoint), input, Current, explicitRecovery);
        return Current() && (result.Response is null || result.Response.Status == result.Status
                && AndroidLifeModuleSuggestions.Matches(result.Response, input))
            ? result : new("stale", Admitted: result.Admitted);
    }

    internal async Task<AndroidLifeModuleSuggestionResult> ReadAsync(LifeModuleOriginDossierDraftCheckpoint checkpoint,
        AndroidLifeModuleSuggestionInput input, bool request, bool aiConsent, bool externalConsent, Func<bool> pageCurrent, bool explicitRecovery = false)
    {
        bool Current() => pageCurrent() && IsCurrent(checkpoint);
        if (!Current()) return new("stale");
        var result = await account.LifeModuleSuggestionsAsync(owner, input, request, aiConsent, externalConsent, Current, explicitRecovery: explicitRecovery);
        return Current() && (result.Response is null || AndroidLifeModuleSuggestions.Matches(result.Response, input))
            ? result : new("stale", Admitted: result.Admitted);
    }
}

internal static class OriginLifeModuleSuggestionProjection
{
    internal static bool IsOpen(LifeModuleFollowUpPromptDto prompt)
        => prompt.InputKind == "text" && prompt.Options.Count == 0;

    internal static AndroidLifeModuleSuggestionInput? Create(LifeModuleOriginDossierDraftCheckpoint checkpoint,
        OriginDossierLifeModuleDecisionState state, string choiceId, LifeModuleFollowUpPromptDto prompt,
        int settingYear, IReadOnlyList<LifeModuleLegalOptionDto>? modules)
    {
        var turn = checkpoint.Projection.CurrentTurn;
        if (!IsOpen(prompt) || modules is null || checkpoint.OwnerId != state.OwnerId
            || checkpoint.WorkspaceId != state.WorkspaceId || checkpoint.WorkspaceRevision != state.WorkspaceRevision
            || turn.WorkspaceId != state.WorkspaceId || turn.WorkspaceRevision != state.WorkspaceRevision
            || turn.SeedDigest != state.BoundTurnSeedDigest || checkpoint.CheckpointDigest != state.CheckpointDigest
            || turn.Locale != state.Locale || turn.RulesetId is not ("sr5" or "sr6")) return null;
        try
        {
            var choice = turn.LegalChoices.SingleOrDefault(c => c.ChoiceId == choiceId);
            if (choice is not { IsLegal: true } || choice.Blockers.Count != 0
                || !checkpoint.Projection.AllowedChoiceIds.Contains(choiceId)
                || choice.FollowUps?.SingleOrDefault(p => p.PromptId == prompt.PromptId) is not { } admitted
                || !SamePrompt(admitted, prompt)) return null;
            var sourcePrompts = modules.SelectMany(m => m.FollowUps.Concat(m.Versions.SelectMany(v => v.FollowUps))).ToArray();
            if (!sourcePrompts.Any(p => SamePrompt(p, prompt))) return null;
            string semantic = Semantic(prompt.Label);
            string answerKind = semantic is "city" or "stadt" or "ciudad" or "anarchist city" ? "city"
                : semantic is "region" or "country" or "land" or "país" ? "region" : "narrative-text";
            // Exact short source category supplies semantics, not rulebook prose.
            string expected = string.IsNullOrWhiteSpace(prompt.DisplayLabel) ? prompt.Label : prompt.DisplayLabel;
            expected = expected.Trim().Trim('[', ']').Trim();
            var story = checkpoint.Projection;
            var facts = new List<LifeModuleSuggestionFact>();
            var location = new List<LifeModuleSuggestionFact>();
            foreach (string decision in story.CanonicalLayer.AcceptedDecisionIds)
            {
                var locationsThisDecision = new List<LifeModuleSuggestionFact>();
                bool locationAnswered = false, locationUnknown = false;
                foreach (var fact in story.CanonicalLayer.Facts.Where(f => f.AcceptedDecisionId == decision
                    && story.AllowedCanonicalFactIds.Contains(f.FactId)))
                {
                    if (fact.FactKind == "accepted-life-module")
                    {
                        // A nationality establishes a region only through the
                        // actual source module role, never by guessing a label.
                        var nationality = modules.SingleOrDefault(m => m.StageOrder == LifeModuleJourneyStageOrders.Nationality
                            && fact.FactId == "life-module:" + m.ModuleId && fact.LocalizedSummary == m.Name
                            && m.SourceAnchorIds.Count > 0
                            && m.SourceAnchorIds.All(fact.SourceAnchorIds.Contains)
                            && turn.AcceptedDecisionIds.Contains(decision)
                            && turn.CanonicalFacts.Any(accepted => accepted.FactId == fact.FactId
                                && accepted.AcceptedDecisionId == decision && accepted.FactDigest == fact.FactDigest
                                && accepted.LocalizedSummary == fact.LocalizedSummary
                                && accepted.SourceAnchorIds.SequenceEqual(fact.SourceAnchorIds)));
                        bool nationalityIdentity = modules.Any(m => m.StageOrder == LifeModuleJourneyStageOrders.Nationality
                            && fact.FactId == "life-module:" + m.ModuleId);
                        // A known nationality identity with missing/mismatched provenance
                        // removes confidence; it cannot revive an older region.
                        if (nationalityIdentity && nationality is null)
                        { locationAnswered = true; locationUnknown = true; continue; }
                        var projected = Fact(fact, nationality is null ? "history" : "region", nationality?.SourceAnchorIds);
                        if (projected is null)
                        {
                            if (nationality is not null) { locationAnswered = true; locationUnknown = true; }
                            continue; // omit a whole fact, never shorten a claim
                        }
                        if (nationality is null) facts.Add(projected);
                        else
                        {
                            locationAnswered = true;
                            if (Unknown(nationality.Name)) locationUnknown = true;
                            else locationsThisDecision.Add(projected);
                        }
                    }
                    else if (fact.FactKind == "accepted-life-module-answer")
                    {
                        // Match the exact source prompt hash, anchors AND label.
                        var roles = sourcePrompts.Where(p => IsOpen(p)
                            && fact.FactId.EndsWith(":answer:" + LifeModuleDecisionAcceptanceIntegrity.ComputeCanonicalDigest(p.PromptId), StringComparison.Ordinal)
                            && p.SourceAnchorIds.SequenceEqual(fact.SourceAnchorIds)
                            && fact.LocalizedSummary.StartsWith(p.Label + ": ", StringComparison.Ordinal)).ToArray();
                        var geographic = roles.Where(p => Semantic(p.Label) is "city" or "stadt" or "ciudad"
                            or "anarchist city" or "region" or "country" or "land" or "país").ToArray();
                        if (geographic.Length == 0)
                        {
                            // An unresolvable later place answer cannot silently
                            // fall back to an older location. Labels may remove
                            // confidence here, but never establish geography.
                            int colon = fact.LocalizedSummary.IndexOf(": ", StringComparison.Ordinal);
                            if (colon > 0 && (Semantic(fact.LocalizedSummary[..colon]) is "city" or "stadt" or "ciudad"
                                or "anarchist city" or "region" or "country" or "land" or "país"))
                            { locationAnswered = true; locationUnknown = true; }
                            continue;
                        }
                        locationAnswered = true;
                        string value = fact.LocalizedSummary[(geographic[0].Label.Length + 2)..];
                        var projected = Fact(fact, Semantic(geographic[0].Label) is "region" or "country" or "land" or "país" ? "region" : "city");
                        if (Unknown(value) || projected is null) locationUnknown = true;
                        else locationsThisDecision.Add(projected);
                    }
                }
                if (locationAnswered)
                {
                    // A newer explicit unknown overrides earlier known places.
                    // Ambiguous multiple cities are not silently ranked.
                    location = !locationUnknown && locationsThisDecision.Count <= 4
                        && locationsThisDecision.Where(f => f.Kind == "city").Select(f => f.Text).Distinct().Count() <= 1
                        ? locationsThisDecision : [];
                }
            }
            // Recent complete module names + latest explicit geographic facts.
            // Never include prose, optional profile, mechanical grants or names.
            var selected = facts.TakeLast(8).Concat(location).ToArray();
            var context = new LifeModuleSuggestionContext(turn.RulesetId, settingYear, state.Locale,
                answerKind, expected, selected, location.Select(f => f.FactId).ToArray());
            var binding = new LifeModuleSuggestionBinding(state.WorkspaceId, state.WorkspaceRevision,
                AndroidLifeModuleSuggestions.Hash(new { turn.TurnId, choice.ChoiceId }), prompt.PromptId,
                AcceptedTurnDigest(checkpoint), checkpoint.BoundSourceDigest,
                AndroidLifeModuleSuggestions.Hash(new { turn.DecisionDigest, choice.ChoiceDigest, prompt = admitted }),
                LifeModuleSuggestionIdentity.ContextDigest(context));
            return AndroidLifeModuleSuggestions.Capture(new(binding, context, state.BoundTurnSeedDigest));
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException
            or UnauthorizedAccessException or System.Xml.XmlException or System.Text.Json.JsonException) { return null; }
    }

    // Suggestion custody is the accepted turn, not its mutable pending review.
    // Full CheckpointDigest remains mandatory in Create and in the live page /
    // coordinator guards before disclosure, selection, Prepare and Confirm.
    internal static string AcceptedTurnDigest(LifeModuleOriginDossierDraftCheckpoint checkpoint)
        => AndroidLifeModuleSuggestions.Hash(new
        {
            domain = "native-life-suggestions/accepted-turn/v1",
            checkpoint.Schema, checkpoint.OwnerId, checkpoint.WorkspaceId, checkpoint.WorkspaceRevision,
            checkpoint.Projection.SeedDigest, checkpoint.TimelineChapterDigests,
            checkpoint.BoundSeedDigest, checkpoint.BoundDecisionGraphDigest,
            checkpoint.BoundContentDigest, checkpoint.BoundSourceDigest, checkpoint.BoundRulesDigest,
            checkpoint.BoundRuntimeDigest, checkpoint.BoundMechanicsSnapshotDigest
        });

    private static bool SamePrompt(LifeModuleFollowUpPromptDto a, LifeModuleFollowUpPromptDto b)
        => a.PromptId == b.PromptId && a.Label == b.Label && a.InputKind == b.InputKind && a.IsRequired == b.IsRequired
            && a.EffectId == b.EffectId && a.ValuePath == b.ValuePath && a.Options.Count == 0 && b.Options.Count == 0
            && a.SourceAnchorIds.SequenceEqual(b.SourceAnchorIds);

    private static LifeModuleSuggestionFact? Fact(OriginCanonicalNarrativeFact fact, string kind,
        IReadOnlyList<string>? relevantAnchors = null)
    {
        var anchors = relevantAnchors ?? fact.SourceAnchorIds;
        return AndroidLifeModuleSuggestions.Id(fact.FactId) && AndroidLifeModuleSuggestions.Id(fact.AcceptedDecisionId)
            && AndroidLifeModuleSuggestions.Plain(fact.LocalizedSummary, 240) && AndroidLifeModuleSuggestions.Digest(fact.FactDigest)
            && anchors.Count is > 0 and <= 4 && anchors.All(AndroidLifeModuleSuggestions.Id)
            ? new(fact.FactId, kind, fact.LocalizedSummary, fact.AcceptedDecisionId, anchors.ToArray(), fact.FactDigest) : null;
    }

    private static string Semantic(string label) => label.Trim().Trim('[', ']').Trim().ToLowerInvariant();
    private static bool Unknown(string value)
    {
        string text = Semantic(value);
        return text is "?" or "-" or "n/a" or "none" or ""
            || new[] { "unknown", "unspecified", "not known", "not specified", "i don't know", "i do not know",
                "unbekannt", "nicht bekannt", "nicht angegeben", "weiß nicht", "desconocido", "desconocida",
                "sin especificar", "no se sabe", "no sé" }.Any(marker => text == marker
                    || text.StartsWith(marker + " ", StringComparison.Ordinal)
                    || text.StartsWith(marker + "(", StringComparison.Ordinal));
    }
}

// Choice state is deliberately separate from response receipt. Receiving new
// suggestions never writes an answer or prepares/confirms a Core preview.
internal sealed class OriginSuggestionChoices(IEnumerable<string> initial, string? existing)
{
    internal string[] Answers { get; private set; } = initial.ToArray();
    internal string? Answer { get; private set; } = existing;
    internal string? CustomDraft { get; private set; } = existing;
    internal int CustomIndex => Answers.Length;
    internal int SelectedIndex { get; private set; } = -1;
    internal void Initialize()
    {
        int found = Array.IndexOf(Answers, Answer);
        SelectedIndex = string.IsNullOrWhiteSpace(Answer) ? -1 : found >= 0 ? found : CustomIndex;
        CustomDraft = found < 0 ? Answer : null;
    }
    internal void Receive(IEnumerable<string> answers)
    {
        Answers = answers.ToArray();
        // Keep the current exact value as Custom; never select a remote answer.
        SelectedIndex = string.IsNullOrWhiteSpace(Answer) ? -1 : CustomIndex;
        if (SelectedIndex == CustomIndex) CustomDraft = Answer;
    }
    internal void Select(int index)
    {
        SelectedIndex = index >= 0 && index <= CustomIndex ? index : -1;
        Answer = SelectedIndex == CustomIndex ? CustomDraft : SelectedIndex >= 0 ? Answers[SelectedIndex] : null;
    }
    internal void Edit(string? text)
    { Answer = text; if (SelectedIndex == CustomIndex) CustomDraft = text; }
}
