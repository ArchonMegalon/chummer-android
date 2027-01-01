using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;

namespace Chummer.Android.Native;

public static class RookConversationRoles
{
    public const string User = "user";
    public const string Rook = "rook";
}

public sealed record RookConversationMessage(
    string MessageId,
    string Role,
    string Text,
    long WorkspaceRevision,
    string WizardSnapshotDigest)
{
    public bool IsStale(long currentRevision, string? currentSnapshotDigest)
        => WorkspaceRevision != currentRevision
            || !string.Equals(WizardSnapshotDigest, currentSnapshotDigest, StringComparison.Ordinal);
}

public sealed record RookConversationThreadState(
    string WorkspaceId,
    string ThreadId,
    IReadOnlyList<RookConversationMessage> Messages)
{
    public static RookConversationThreadState Empty { get; } = new(string.Empty, string.Empty, []);
}

/// <summary>
/// Phone-session conversation memory. Threads are isolated by workspace and every message carries
/// the exact revision/snapshot binding that authorized its facts. No provider or mutation path is
/// reachable from this store.
/// </summary>
public sealed class RookConversationStore
{
    private const string PreferencePrefix = "chummer.android.rook-thread.v1.";
    private const int MaximumMessagesPerThread = 80;
    private const int MaximumPersistedMessageLength = 8_000;
    private readonly object _gate = new();
    private readonly Dictionary<string, Thread> _threads = new(StringComparer.Ordinal);

    public RookConversationThreadState Read(string workspaceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        lock (_gate)
        {
            Thread thread = GetOrRestoreThread(workspaceId);
            return thread.Snapshot();
        }
    }

    public RookConversationThreadState AddGroundedTurn(
        CharacterCreationWizardSnapshot snapshot,
        string question)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentException.ThrowIfNullOrWhiteSpace(question);

        string normalizedQuestion = question.Trim();
        if (normalizedQuestion.Length > 2000)
        {
            normalizedQuestion = normalizedQuestion[..2000];
        }

        lock (_gate)
        {
            Thread thread = GetOrRestoreThread(snapshot.WorkspaceId);

            thread.Add(
                RookConversationRoles.User,
                normalizedQuestion,
                snapshot.WorkspaceRevision,
                snapshot.SnapshotDigest);
            thread.Add(
                RookConversationRoles.Rook,
                RookLocalGroundedResponder.Answer(snapshot, normalizedQuestion),
                snapshot.WorkspaceRevision,
                snapshot.SnapshotDigest);
            RookConversationThreadState state = thread.Snapshot();
            Persist(state);
            return state;
        }
    }

    private Thread GetOrRestoreThread(string workspaceId)
    {
        if (_threads.TryGetValue(workspaceId, out Thread? existing))
        {
            return existing;
        }

        string threadId = ThreadId(workspaceId);
        RookConversationThreadState? restored = Restore(workspaceId, threadId);
        var thread = new Thread(
            workspaceId,
            threadId,
            restored?.Messages ?? []);
        _threads.Add(workspaceId, thread);
        return thread;
    }

    private static RookConversationThreadState? Restore(string workspaceId, string threadId)
    {
        try
        {
            string json = Preferences.Default.Get(PreferenceKey(workspaceId), string.Empty);
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            RookConversationThreadState? state = JsonSerializer.Deserialize<RookConversationThreadState>(json);
            if (state is null
                || !string.Equals(state.WorkspaceId, workspaceId, StringComparison.Ordinal)
                || !string.Equals(state.ThreadId, threadId, StringComparison.Ordinal)
                || state.Messages.Count > MaximumMessagesPerThread
                || state.Messages.Any(message => !IsValidPersistedMessage(message, threadId)))
            {
                return null;
            }

            return state;
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    private static bool IsValidPersistedMessage(RookConversationMessage message, string threadId)
        => message.Role is RookConversationRoles.User or RookConversationRoles.Rook
            && message.MessageId.StartsWith($"{threadId}-", StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(message.Text)
            && message.Text.Length <= MaximumPersistedMessageLength
            && message.WorkspaceRevision > 0
            && IsSha256Digest(message.WizardSnapshotDigest);

    private static bool IsSha256Digest(string value)
        => value.Length == 71
            && value.StartsWith("sha256:", StringComparison.Ordinal)
            && value.AsSpan(7).IndexOfAnyExcept("0123456789abcdef") < 0;

    private static void Persist(RookConversationThreadState state)
    {
        try
        {
            Preferences.Default.Set(
                PreferenceKey(state.WorkspaceId),
                JsonSerializer.Serialize(state));
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidOperationException)
        {
            // Conversation persistence is best-effort. The grounded in-memory answer remains usable,
            // and no provider or mutation fallback is introduced when the platform store is unavailable.
        }
    }

    private static string PreferenceKey(string workspaceId)
        => PreferencePrefix + ThreadKey(workspaceId);

    private static string ThreadKey(string workspaceId)
    {
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(workspaceId));
        return Convert.ToHexString(digest).ToLowerInvariant();
    }

    private static string ThreadId(string workspaceId)
    {
        return $"rook-local-{ThreadKey(workspaceId)[..16]}";
    }

    private sealed class Thread
    {
        private readonly List<RookConversationMessage> _messages = [];
        private readonly string _workspaceId;
        private readonly string _threadId;
        private long _nextSequence;

        public Thread(
            string workspaceId,
            string threadId,
            IEnumerable<RookConversationMessage> messages)
        {
            _workspaceId = workspaceId;
            _threadId = threadId;
            _messages.AddRange(messages);
            _nextSequence = _messages
                .Select(message => ParseSequence(message.MessageId, threadId))
                .DefaultIfEmpty(0L)
                .Max();
        }

        public void Add(string role, string text, long revision, string snapshotDigest)
        {
            _messages.Add(new RookConversationMessage(
                $"{_threadId}-{checked(++_nextSequence)}",
                role,
                text,
                revision,
                snapshotDigest));
            if (_messages.Count > MaximumMessagesPerThread)
            {
                _messages.RemoveRange(0, _messages.Count - MaximumMessagesPerThread);
            }
        }

        public RookConversationThreadState Snapshot()
            => new(_workspaceId, _threadId, _messages.ToArray());

        private static long ParseSequence(string messageId, string threadId)
            => messageId.StartsWith($"{threadId}-", StringComparison.Ordinal)
               && long.TryParse(
                   messageId.AsSpan(threadId.Length + 1),
                   NumberStyles.None,
                   CultureInfo.InvariantCulture,
                   out long value)
                ? value
                : 0L;
    }
}

public static class RookLocalGroundedResponder
{
    public const string FallbackLabel = "Local grounded fallback";

    public static string Answer(CharacterCreationWizardSnapshot snapshot, string question)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        string normalized = question.Trim().ToLowerInvariant();

        if (string.Equals(snapshot.BuildMethod, CharacterCreationBuildMethods.LifeModules, StringComparison.Ordinal)
            && ContainsAny(normalized, "life module", "life modules", "module", "modules", "karma flow")
            && snapshot.Steps.FirstOrDefault(candidate => string.Equals(
                candidate.StepId,
                CharacterCreationWizardStepIds.LifeModules,
                StringComparison.Ordinal)) is { } lifeModuleStage
            && (!lifeModuleStage.IsAvailable || lifeModuleStage.Blockers.Count > 0))
        {
            return Prefix(
                "Life Modules are blocked by the current authoritative projection. Rook will not substitute "
                + "the Karma workflow. "
                + BlockerSentence(lifeModuleStage.Blockers));
        }

        if (ContainsAny(normalized,
            "subtype", "subtypes", "subtpyes", "sub-type", "sub-types", "variant", "variants",
            "metavariant", "metavariants", "unterart", "unterarten", "varianten", "metavarianten",
            "subtypen")
            || MatchPositions(NormalizeName(normalized, hyphenAliases: false), "heritage d").Any()
            || (ContainsAny(normalized, "elf", "elves", "elfen")
                && ContainsAny(normalized, "types", "kinds", "arten")))
        {
            return Prefix(CreationFlowStrings.Format("Priority.Heritage.Rook.VariantGuidance",
                "For Heritage subtypes and variants, open {0} for this draft, then the Heritage family chooser ({1}) and use its {2}. "
                + "A base Heritage row does not establish a variant's availability or why it is blocked. "
                + "For families with no available choices, use {3} on that chooser.",
                WizardStrings.Get("Priority.PageTitle", "Priorities"),
                WizardStrings.Get("Priority.DetailPage.ChooseHeritage", "Choose heritage"),
                CreationFlowStrings.Get("Priority.Heritage.Rook.Ask", "Ask Rook · Why these choices?"),
                CreationFlowStrings.Get("Priority.Heritage.Rook.BlockedFamilies", "Ask Rook · Explain unavailable families")));
        }

        Subject[] subjects = ResolveSubjects(snapshot, normalized);
        if (subjects.Length > 1)
        {
            return Prefix("Please choose one exact subject: " + string.Join("; ", subjects.Select(candidate =>
                $"{candidate.Label} ({candidate.Kind}, id: {candidate.Id}"
                + (candidate.StepId is null ? ")" : $", step: {candidate.StepId})"))) + ".");
        }

        Subject? subject = subjects.SingleOrDefault();
        if (subject?.Value is CharacterCreationBudgetState budget)
        {
            return Prefix(BudgetSentence(budget));
        }

        if (subject?.Value is CharacterCreationLegalOption option)
        {
            string availability = option.IsEnabled
                ? $"It is currently enabled in step {subject.StepId} for this draft."
                : $"It is currently disabled in step {subject.StepId}: {DisableReason(option)}.";
            string costs = option.Costs.Count == 0
                ? "No projected budget cost is attached."
                : "Projected costs: " + string.Join(
                    ", ",
                    option.Costs.Select(cost =>
                        $"{Format(cost.Delta)} {cost.Unit} from {cost.BudgetId}")) + ".";
            string source = string.IsNullOrWhiteSpace(option.SourceId) ? string.Empty : $" Source: {option.SourceId}.";
            if (option.SourcePage is { } page)
            {
                source += $" Page: {page.ToString(CultureInfo.InvariantCulture)}.";
            }
            return Prefix($"{option.Label} ({option.OptionId}): {availability} {costs}{source}");
        }

        if (subject?.Value is CharacterCreationWizardStageState stage)
        {
            string next = stage.LegalNextStepIds.Count == 0
                ? "No legal next stage is projected from it."
                : $"Legal next stages: {Labels(snapshot, stage.LegalNextStepIds)}.";
            return Prefix(
                $"{stage.Label} is {Humanize(stage.Status)}. "
                + BlockerSentence(stage.Blockers)
                + " "
                + next
                + " "
                + LegalOptionsSentence(snapshot, stage.StepId)
                + " "
                + TipSentence(snapshot, stage));
        }

        if (ContainsAny(normalized, "block", "blocked", "blocker", "blockers", "blocking",
            "why", "finish", "complete", "completion", "legal"))
        {
            return Prefix(BlockerSentence(snapshot.CompletionBlockers));
        }

        CharacterCreationWizardStageState? active = snapshot.Steps.FirstOrDefault(candidate =>
            string.Equals(candidate.StepId, snapshot.ActiveStepId, StringComparison.Ordinal));
        string activeFact = active is null
            ? $"The projected active stage is {Humanize(snapshot.ActiveStepId)}."
            : $"The active stage is {active.Label} ({Humanize(active.Status)}).";
        string budgets = snapshot.Budgets.Count == 0
            ? "No authoritative budgets are projected."
            : string.Join(" ", snapshot.Budgets.Select(BudgetSentence));
        string nextSteps = active?.LegalNextStepIds.Count > 0
            ? $"Legal next stages: {Labels(snapshot, active.LegalNextStepIds)}."
            : "No legal next stage is currently projected.";
        string legalOptions = active is null
            ? "No active-stage legal options are projected."
            : LegalOptionsSentence(snapshot, active.StepId);
        return Prefix(
            $"{activeFact} {budgets} {nextSteps} {legalOptions} "
            + BlockerSentence(snapshot.CompletionBlockers)
            + " "
            + TipSentence(snapshot, active));
    }

    private static string BudgetSentence(CharacterCreationBudgetState budget)
    {
        if (!budget.IsExact)
        {
            return $"{budget.Label} is not exact; {BlockerSentence(budget.Blockers)}";
        }

        string unit = string.IsNullOrWhiteSpace(budget.Unit) ? "points" : budget.Unit;
        return $"{budget.Label}: {Format(budget.Remaining)} {unit} remaining "
            + $"({Format(budget.Used)} used of {Format(budget.Total)}).";
    }

    private static string BlockerSentence(IReadOnlyList<string> blockers)
        => blockers.Count == 0
            ? "No authoritative blocker is reported."
            : $"Current blockers: {string.Join("; ", blockers)}.";

    private static string Labels(CharacterCreationWizardSnapshot snapshot, IReadOnlyList<string> ids)
        => string.Join(", ", ids.Select(id =>
            snapshot.Steps.FirstOrDefault(step => string.Equals(step.StepId, id, StringComparison.Ordinal))?.Label
            ?? Humanize(id)));

    private static string LegalOptionsSentence(CharacterCreationWizardSnapshot snapshot, string stepId)
    {
        if (!snapshot.LegalOptionsByStep.TryGetValue(stepId, out IReadOnlyList<CharacterCreationLegalOption>? options)
            || options.Count == 0)
        {
            return "No authoritative legal options are projected for this stage.";
        }

        CharacterCreationLegalOption[] enabled = options.Where(static option => option.IsEnabled).Take(8).ToArray();
        if (enabled.Length == 0)
        {
            return "No option is currently enabled for this stage.";
        }

        string suffix = options.Count(option => option.IsEnabled) > enabled.Length ? ", …" : string.Empty;
        return $"Enabled options: {string.Join(", ", enabled.Select(static option => option.Label))}{suffix}.";
    }

    private static string DisableReason(CharacterCreationLegalOption option)
    {
        string reason = string.IsNullOrWhiteSpace(option.DisableReasonKey)
            ? "the local rules projection did not provide a reason"
            : option.DisableReasonKey;

        if (option.DisableReasonArguments.Count == 0)
        {
            return reason;
        }

        return reason
            + " ("
            + string.Join(", ", option.DisableReasonArguments.Select(static pair => $"{pair.Key}={pair.Value}"))
            + ")";
    }

    private static string TipSentence(
        CharacterCreationWizardSnapshot snapshot,
        CharacterCreationWizardStageState? stage)
    {
        if (stage is not null && stage.Blockers.Count > 0)
        {
            return $"Grounded tip: resolve “{stage.Blockers[0]}” before trying to advance this stage.";
        }

        if (stage is not null
            && snapshot.LegalOptionsByStep.TryGetValue(
                stage.StepId,
                out IReadOnlyList<CharacterCreationLegalOption>? options)
            && options.FirstOrDefault(static option => option.IsEnabled) is { } enabled)
        {
            return $"Grounded tip: {enabled.Label} is an enabled option you can inspect next.";
        }

        CharacterCreationBudgetState? remaining = snapshot.Budgets.FirstOrDefault(budget =>
            budget.IsExact && budget.Remaining > 0);
        if (remaining is not null)
        {
            return $"Grounded tip: {remaining.Label} still has {Format(remaining.Remaining)} "
                + $"{remaining.Unit} available.";
        }

        return "Grounded tip: review the projected blockers before continuing.";
    }

    private sealed record Subject(string Kind, string Id, string Label, string? StepId, object Value);

    private sealed record SubjectMatch(Subject Subject, int Start, int Length);

    private static Subject[] ResolveSubjects(CharacterCreationWizardSnapshot snapshot, string question)
    {
        IEnumerable<Subject> subjects = snapshot.Budgets.Select(budget =>
                new Subject("budget", budget.BudgetId, budget.Label, null, budget))
            .Concat(snapshot.LegalOptionsByStep.SelectMany(step => step.Value.Select(option =>
                new Subject("option", option.OptionId, option.Label, step.Key, option))))
            .Concat(snapshot.Steps.Select(stage =>
                new Subject("stage", stage.StepId, stage.Label, null, stage)));
        string text = NormalizeName(question);
        SubjectMatch[] matches = subjects.SelectMany(subject =>
                MatchPositions(text, subject.Id).Concat(MatchPositions(text, subject.Label))
                    .Select(match => new SubjectMatch(subject, match.Start, match.Length)))
            .ToArray();

        // A complete name owns its span: "High Elf" must not also select "Elf".
        // An additional mention elsewhere still counts as a separate subject.
        return matches.Where(match => !matches.Any(other =>
                other.Length > match.Length && other.Start <= match.Start
                && other.Start + other.Length >= match.Start + match.Length))
            .Select(match => match.Subject).Distinct().ToArray();
    }

    private static IEnumerable<(int Start, int Length)> MatchPositions(string question, string value)
    {
        string name = NormalizeName(value);
        if (name.Count(char.IsLetterOrDigit) < 2)
        {
            yield break;
        }

        for (int start = question.IndexOf(name, StringComparison.Ordinal); start >= 0;
            start = question.IndexOf(name, start + 1, StringComparison.Ordinal))
        {
            int end = start + name.Length;
            if ((start == 0 || !IsNameCharacter(question[start - 1]))
                && (end == question.Length || !IsNameCharacter(question[end])))
            {
                yield return (start, name.Length);
            }
        }
    }

    private static bool IsNameCharacter(char value) => char.IsLetterOrDigit(value) || value == '_';

    private static string NormalizeName(string value, bool hyphenAliases = true)
        => string.Join(" ", (hyphenAliases ? value.Replace('-', ' ') : value).ToLowerInvariant()
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static bool ContainsAny(string value, params string[] candidates)
        => candidates.Any(candidate => MatchPositions(NormalizeName(value), candidate).Any());

    private static string Prefix(string text) => $"{FallbackLabel}. {text}";

    private static string Humanize(string value)
        => RunnerSessionCoordinator.HumanizeId(value);

    private static string Format(decimal value)
        => value.ToString("0.##", CultureInfo.InvariantCulture);
}

/// <summary>Selected-review facts only; intent supplies priorities, never ratings.</summary>
internal static class StarterRookSkills
{
    internal static IReadOnlyList<string> Explain(
        CompletionAssistantProposal proposal, CharacterCreationCompletionReview review)
    {
        var intent = proposal.Intent;
        var projection = review.Skills;
        if (intent is null || projection?.Attributes is null
            || string.IsNullOrWhiteSpace(intent.InputsSnapshotDigest)
            || intent.InputsSnapshotDigest != review.InputsSnapshotDigest
            || review.Request?.InputsSnapshotDigest != review.InputsSnapshotDigest
            || review.Blockers is not { Count: 0 }
            || projection.Blockers is not { Count: 0 }
            || projection.Attributes.Blockers is not { Count: 0 }
            || projection.Skills is null || projection.Attributes.Attributes is null)
            return [];

        // Resolve duplicates before filtering: a disabled duplicate is still ambiguous.
        var names = projection.Skills.ToLookup(s => s.Name, StringComparer.OrdinalIgnoreCase);
        var attributes = projection.Attributes.Attributes.ToLookup(a => a.AttributeId, StringComparer.Ordinal);
        var skills = projection.Skills.GroupBy(s => s.SourceSkillId, StringComparer.Ordinal)
            .Where(g => g.Count() == 1).Select(g => g.Single())
            .Where(s => s.IsEnabled && s.Blockers is { Count: 0 } && Anchored(s.SourceAnchorIds)
                && !string.IsNullOrWhiteSpace(s.SourceSkillId) && Label(s.Name)
                && s.Name != s.SourceSkillId && !Guid.TryParse(s.Name, out _)
                && !s.IsNativeLanguage && s.EffectiveRating is >= 0
                && s.Kind is CharacterCreationSkillKinds.Active or CharacterCreationSkillKinds.Knowledge
                && names[s.Name].Count() == 1)
            .ToArray();
        var facts = new List<SkillFact>();
        foreach (var skill in skills)
        {
            var matches = attributes[skill.DefaultAttribute].Take(2).ToArray();
            string attribute = AttributeName(skill.DefaultAttribute);
            if (matches.Length != 1 || attribute.Length == 0) continue;
            var current = matches[0];
            if (!current.IsEnabled || current.DisableReasons is not { Count: 0 }
                || !Anchored(current.SourceAnchorIds) || current.Current < 0) continue;
            facts.Add(new(skill, current, attribute));
        }

        var goals = CompletionOodaRoleGoals.ForArchetype(intent.ArchetypeId)
            .OrderBy(g => g.Priority).ToArray();
        var primary = intent.RolePriority;
        if (primary is not null && !primary.IsValid()) return [];
        bool hasPrimary = primary?.Kind == CompletionRolePriorityKind.PrimarySkill;
        SkillFact? anchor = null;
        string goalLabel = string.Empty;
        if (hasPrimary)
        {
            anchor = facts.SingleOrDefault(f => f.Skill.SourceSkillId == primary!.SourceSkillId);
            if (anchor is null || (primary!.SpecializationOptionId is not null
                && primary.SpecializationOptionId != anchor.Skill.SpecializationOptionId)) return [];
        }
        else
        {
            foreach (var goal in goals)
            {
                goalLabel = GoalName(goal.Capability);
                if (goalLabel.Length == 0) continue;
                anchor = goal.AlternativeSkillIds.Select(id => facts.SingleOrDefault(f =>
                    f.Skill.Kind == CharacterCreationSkillKinds.Active && f.Skill.SourceSkillId == id))
                    .FirstOrDefault(f => f is not null && f.Skill.EffectiveRating > 0);
                if (anchor is not null) break;
            }
            if (anchor is null)
            {
                goalLabel = string.Empty;
                anchor = facts.FirstOrDefault(f => Target(proposal, f.Skill) is not null);
            }
        }
        if (anchor is null) return [];

        var skillFact = anchor.Skill;
        var sentences = new List<string>(3)
        {
            hasPrimary
                ? Say("Primary", "Your primary skill, {0}, is rated {1} and normally uses {2} {3}.",
                    skillFact.Name, skillFact.EffectiveRating!, anchor.AttributeName, anchor.Attribute.Current)
                : goalLabel.Length > 0
                    ? Say("Role", "{0} {1} supports {4} and normally uses {2} {3}.",
                        skillFact.Name, skillFact.EffectiveRating!, anchor.AttributeName, anchor.Attribute.Current, goalLabel)
                    : Say("Target", "{0} is rated {1} toward its proposed target and normally uses {2} {3}.",
                        skillFact.Name, skillFact.EffectiveRating!, anchor.AttributeName, anchor.Attribute.Current)
        };
        int? target = Target(proposal, skillFact);
        if (target is not null && skillFact.EffectiveRating < target)
            sentences.Add(Say("Missed", "{0} is below its proposed target of {1}.", skillFact.Name, target.Value));
        var shared = facts.FirstOrDefault(f => f.Skill.SourceSkillId != skillFact.SourceSkillId
            && f.Skill.DefaultAttribute == skillFact.DefaultAttribute && f.Skill.EffectiveRating > 0
            && (Target(proposal, f.Skill) is not null || goals.Any(g => GoalName(g.Capability).Length > 0
                && f.Skill.Kind == CharacterCreationSkillKinds.Active
                && g.AlternativeSkillIds.Contains(f.Skill.SourceSkillId, StringComparer.Ordinal))));
        if (shared is not null)
            sentences.Add(Say("Shared", "{0} {1} also uses {2}, sharing that attribute with {3}.",
                shared.Skill.Name, shared.Skill.EffectiveRating!, anchor.AttributeName, skillFact.Name));
        if (sentences.Count < 3 && skillFact.PointCost >= 0 && skillFact.KarmaCost >= 0
            && (skillFact.PointCost > 0 || skillFact.KarmaCost > 0))
            sentences.Add(Say("Cost", "The review quotes {0} skill points and {1} Karma for {2}.",
                skillFact.PointCost, skillFact.KarmaCost, skillFact.Name));
        return sentences;
    }

    private sealed record SkillFact(CharacterCreationSkillProjection Skill,
        CharacterCreationAttributeProjection Attribute, string AttributeName);

    private static int? Target(CompletionAssistantProposal proposal, CharacterCreationSkillProjection skill)
    {
        var domain = skill.Kind == CharacterCreationSkillKinds.Active
            ? CompletionChoiceDomain.ActiveSkill : CompletionChoiceDomain.KnowledgeSkill;
        var matches = proposal.Suggestions?.Where(s => s.Choice.Domain == domain
            && s.Choice.SourceId == skill.SourceSkillId).ToArray();
        return matches is { Length: 1 } && matches[0].TargetRating >= 0
            && matches[0].State is CompletionSuggestionState.TargetMet or CompletionSuggestionState.TargetUnmet
            ? matches[0].TargetRating : null;
    }

    private static bool Anchored(IReadOnlyList<string>? anchors)
        => anchors is { Count: > 0 } && anchors.All(a => !string.IsNullOrWhiteSpace(a));
    private static bool Label(string? value)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= 60
            && !value.Any(c => char.IsControl(c) || c is '.' or '!' or '?' or '\u2028' or '\u2029');
    private static string Say(string key, string fallback, params object[] values)
        => CreationFlowStrings.Format("Completion.RookSkill." + key, fallback, values);
    private static string Word(string key, string fallback)
        => CreationFlowStrings.Get("Completion.RookSkill." + key, fallback);
    private static string AttributeName(string id) => id switch
    {
        "BOD" => Word("Attribute.BOD", "Body"),
        "AGI" => Word("Attribute.AGI", "Agility"),
        "REA" => Word("Attribute.REA", "Reaction"),
        "STR" => Word("Attribute.STR", "Strength"),
        "CHA" => Word("Attribute.CHA", "Charisma"),
        "INT" => Word("Attribute.INT", "Intuition"),
        "LOG" => Word("Attribute.LOG", "Logic"),
        "WIL" => Word("Attribute.WIL", "Willpower"),
        "MAG" => Word("Attribute.MAG", "Magic"),
        "RES" => Word("Attribute.RES", "Resonance"),
        _ => string.Empty
    };
    // Shared capability identities only; provider focus prose is never rendered.
    private static string GoalName(string capability) => capability switch
    {
        "primary-piloting" => Word("Goal.Piloting", "piloting your vehicle or drone"),
        "mounted-weapons" => Word("Goal.Mounted", "using mounted weapons"),
        "electronic-control" => Word("Goal.Electronic", "electronic control of a vehicle network"),
        "platform-maintenance" => Word("Goal.Maintenance", "vehicle maintenance"),
        "matrix-specialty" => Word("Goal.MatrixSpecialty", "your Matrix specialty"),
        "platform-specialty" => Word("Goal.Platform", "your platform specialty"),
        "power-supported-specialty" => Word("Goal.Adept", "your adept specialty"),
        "practical-support" => Word("Goal.Support", "practical team support"),
        "resonance-specialty" => Word("Goal.Resonance", "your Resonance specialty"),
        "sprite-retention" => Word("Goal.Sprites", "sprite registration"),
        "primary-weapon" or "self-defense" => Word("Goal.Combat", "personal combat"),
        "physical-mobility" => Word("Goal.Mobility", "physical mobility"),
        "social-specialty" or "social-entry" => Word("Goal.Social", "social interaction"),
        "spirit-support" or "bound-spirit-support" => Word("Goal.Spirits", "spirit support"),
        "astral-assessment" => Word("Goal.Astral", "astral assessment"),
        "deception" => Word("Goal.Deception", "deception"),
        "negotiation" => Word("Goal.Negotiation", "negotiation"),
        "social-access" => Word("Goal.SocialAccess", "social access"),
        "threat-awareness" => Word("Goal.Awareness", "threat awareness"),
        "infiltration" or "avoid-conflict" => Word("Goal.Stealth", "moving unnoticed"),
        "spellcasting" => Word("Goal.Spellcasting", "spellcasting"),
        "magical-defense" => Word("Goal.MagicDefense", "magical defense"),
        "matrix-intrusion" => Word("Goal.MatrixIntrusion", "Matrix intrusion"),
        "matrix-observation" => Word("Goal.MatrixObservation", "Matrix observation"),
        "matrix-control" => Word("Goal.MatrixControl", "Matrix control"),
        _ => string.Empty
    };
}
