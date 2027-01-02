using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;

internal static class RookSubjectTests
{
    public static void Run()
    {
        StarterAlternatives();
        var culture = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
            SkillExplanations();
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = culture; }
        CharacterCreationLegalOption elf = Option("heritage-elf", "Elf", false);
        CharacterCreationLegalOption dwarf = Option("heritage-dwarf", "Dwarf", true);
        CharacterCreationWizardSnapshot snapshot = Snapshot(elf, dwarf, Option("D", "D", false));
        string unrelated = Answer(snapshot, "unrelated");
        foreach (string question in new[] { "selfish", "shelf", "elfish", "draft", "D", "a draft" })
        {
            Check(Answer(snapshot, question) == unrelated, "Substring or single-letter match: " + question);
        }

        foreach (string question in new[] { "Elf", "ELF!", "heritage-elf", "heritage elf", "heritage   elf" })
        {
            string answer = Answer(snapshot, question);
            Has(answer, "Elf (heritage-elf):", "Exact name/id or hyphen alias was lost.");
            Has(answer, "currently disabled in step heritage", "Availability must be scoped to its step.");
            Has(answer, "Rules.Heritage.Disabled", "Disable key must remain exact.");
            Has(answer, "required=7", "Disable argument was lost.");
            Has(answer, "available=2", "Disable argument was lost.");
            Has(answer, "-5 Karma from creation-karma", "Projected cost must be retained.");
            Has(answer, "Source: source-elf.", "Source ID was lost.");
            Has(answer, "Page: 42.", "Source page was lost.");
        }

        string enabled = Answer(snapshot, "Dwarf");
        Has(enabled, "currently enabled in step heritage for this draft", "Enabled option scope was lost.");
        Lacks(enabled, "currently legal", "Enabled must not imply general eligibility.");
        Lacks(enabled, "did not provide a reason", "Enabled must not be an unknown disable reason.");
        Lacks(enabled, "Rules.Heritage.Disabled", "Enabled must not explain a stale disable reason.");

        Check(Answer(snapshot, "Elf and Elf") == Answer(snapshot, "Elf"), "Repeated mentions are one subject.");
        Ambiguous(Answer(snapshot, "Elf or Dwarf"), "heritage-elf", "heritage-dwarf");

        CharacterCreationWizardSnapshot duplicates = Snapshot(
            Option("heritage-a-elf", "Elf", true), Option("heritage-d-elf", "Elf", false));
        Ambiguous(Answer(duplicates, "Elf"), "heritage-a-elf", "heritage-d-elf");
        Has(Answer(duplicates, "heritage-d-elf"), "Elf (heritage-d-elf):", "Exact ID must resolve duplicate labels.");

        CharacterCreationWizardSnapshot compound = Snapshot(elf, Option("high-elf", "High Elf", true));
        Has(Answer(compound, "High Elf"), "High Elf (high-elf):", "Contained short label must not win.");
        Ambiguous(Answer(compound, "Elf and High Elf"), "heritage-elf", "high-elf");

        CharacterCreationWizardSnapshot mixed = snapshot with
        {
            Budgets = [Parse<CharacterCreationBudgetState>("""
                {"BudgetId":"creation-karma","Label":"Karma","Total":25,"Used":5,"Remaining":20,
                 "Unit":"Karma","IsExact":true,"Blockers":[]}
                """)],
            Steps = [Stage("skills", "Skills")]
        };
        Ambiguous(Answer(mixed, "Karma and Elf"), "creation-karma", "heritage-elf");
        Ambiguous(Answer(mixed, "Skills and Dwarf"), "skills", "heritage-dwarf");
        Has(Answer(mixed, "Karma"), "20 Karma remaining", "Exact budget query regressed.");
        Has(Answer(mixed, "Skills"), "Skills is", "Exact stage query regressed.");

        CharacterCreationWizardSnapshot sameLabel = snapshot with
        {
            LegalOptionsByStep = new Dictionary<string, IReadOnlyList<CharacterCreationLegalOption>>
            {
                ["heritage"] = [elf], ["another-step"] = [elf]
            }
        };
        Ambiguous(Answer(sameLabel, "heritage-elf"), "step: heritage", "step: another-step");

        foreach (string question in new[]
        {
            "Elf subtypes", "Elves subtpyes", "Elf sub-types", "Elves variants", "Elf metavariants",
            "Elfen Unterarten", "Elfen Varianten", "Elfen Metavarianten", "Heritage D",
            "Why are Elf variants blocked at Heritage D?", "What kinds of Elves are available?"
        })
        {
            string answer = Answer(snapshot, question);
            Has(answer, "Priorities for this draft", "Variant query must retain its draft context.");
            Has(answer, "Heritage family chooser", "Variant query must target the family chooser.");
            Has(answer, "Ask Rook", "Variant query must direct to contextual Ask Rook.");
            Lacks(answer, "Rules.Heritage.Disabled", "Base option cannot explain variant blocking.");
            Lacks(answer, "currently enabled", "Base option cannot establish variant availability.");
        }

        CharacterCreationWizardSnapshot noReason = Snapshot(Option("heritage-elf", "Elf", false, null));
        Has(Answer(noReason, "Elf"), "did not provide a reason", "Missing reason must remain unknown.");

        var previousCulture = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            foreach (var (locale, priorities, heritage, ask, question) in new[]
            {
                ("en-GB", "Priorities", "Choose heritage", "Ask Rook · Why these choices?", "Elf variants"),
                ("de-AT", "Prioritäten", "Herkunft auswählen", "Rook fragen · Warum diese Auswahl?", "Elfen Varianten"),
                ("es-MX", "Prioridades", "Elegir herencia", "Preguntar a Rook · ¿Por qué estas opciones?", "Elf variants")
            })
            {
                System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(locale);
                string answer = Answer(snapshot, question);
                Has(answer, priorities, "Variant guidance must name the localized Priorities screen.");
                Has(answer, heritage, "Variant guidance must name the actual localized family chooser.");
                Has(answer, ask, "Variant guidance must name the localized Rook action.");
                Has(answer, CreationFlowStrings.Get("Priority.Heritage.Rook.BlockedFamilies", "missing"),
                    "Blocked-only families must have a reachable explanation named in variant guidance.");
                Check(CreationFlowStrings.Get("Priority.Heritage.Rook.VariantGuidance", "missing") != "missing",
                    "Missing variant guidance resource: " + locale);
                if (locale != "en-GB")
                    Lacks(answer, "For Heritage subtypes and variants", "Variant guidance fell back to English.");
                Lacks(answer, "Rules.Heritage.Disabled", "Localized variant guidance leaked a base-option reason.");
            }
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previousCulture;
        }

        CharacterCreationWizardSnapshot lifeModules = snapshot with
        {
            BuildMethod = CharacterCreationBuildMethods.LifeModules,
            Steps = [Stage(CharacterCreationWizardStepIds.LifeModules, "Life Modules")]
        };
        foreach (string question in new[] { "life modules", "life-modules", "module", "karma flow", "life module variants" })
        {
            string answer = Answer(lifeModules, question);
            Has(answer, "Life Modules are blocked", "Blocked Life Modules guard regressed.");
            Has(answer, "will not substitute the Karma workflow", "Life Modules must retain its workflow.");
            Has(answer, "Projection.Blocked", "Life Modules authoritative blocker was lost.");
        }
    }

    private static void StarterAlternatives()
    {
        foreach (var changes in Enumerable.Range(0, 16).Select(mask => (StarterGroup)mask))
        foreach (bool otherChanges in new[] { false, true })
        {
            var options = CreationCompletionPage.AlternativeStarterPlans(changes, otherChanges);
            int count = System.Numerics.BitOperations.PopCount((uint)changes);
            Check(options.Length == (count == 1 && !otherChanges ? 0 : Math.Min(count, 2))
                && options.Distinct().Count() == options.Length
                && options.All(group => group != StarterGroup.None && changes.HasFlag(group)
                    && (otherChanges || changes != group)),
                "Only distinct alternatives with remaining suggestions may be offered.");
        }
        Check(CreationCompletionPage.AlternativeStarterPlans(
                StarterGroup.Attributes | StarterGroup.Qualities | StarterGroup.Skills, false)
            .SequenceEqual(new[] { StarterGroup.Qualities, StarterGroup.Attributes }),
            "Prefer alternatives retaining primary skill recommendations.");
    }

    private static void SkillExplanations()
    {
        const string con = "6d7f48d3-84a1-4fce-90d3-58d566f70fa6";
        const string negotiation = "729c9cee-ef8f-492d-aa7f-17ec1bc3816e";
        var first = Skill(con, "Con", 3);
        var second = Skill(negotiation, "Negotiation", 4);
        var review = SkillReview(first, second);
        var proposal = SkillProposal(negotiation) with
        {
            Evaluation = new(CharacterCreationFoundationOutcomes.Success,
                new(null!, review.Request.Selections, null, null, null, null, review, [], "plan"), [])
        };
        string Explain(CompletionAssistantProposal p, CharacterCreationCompletionReview r)
            => string.Join(" ", StarterRookSkills.Explain(p, r));
        var summary = CreationCompletionPage.StarterExplanation(proposal, review, StarterGroup.None);
        Check(summary.Children[0] is Microsoft.Maui.Controls.Grid header
            && header.Children[0] is Microsoft.Maui.Controls.Label
                { Text: "Why this plan?", AutomationId: "creation-completion-rook-heading" }
            && header.Children[1] is Microsoft.Maui.Controls.Label { Text: "Rook" },
            "Rook must lead the suggestion with a visible Why this plan? heading.");
        var reason = (Microsoft.Maui.Controls.Label)summary.Children[1];
        Has(reason.Text, "Negotiation", "Show the actual primary skill before other details.");
        var changed = CreationCompletionPage.StarterExplanation(proposal, review with
            { Balances = review.Balances with { RemainingCreationKarma = 13 } }, StarterGroup.Qualities);
        Check(((Microsoft.Maui.Controls.Label)changed.Children[1]).Text != reason.Text,
            "An alternative must explain the difference from the full suggestion.");
        Has(((Microsoft.Maui.Controls.Label)changed.Children.Last()).Text, "13", "Use the selected plan’s budget.");
        Check(changed.Children.OfType<Microsoft.Maui.Controls.Label>().Any(l => l.Text.Contains("10 more Karma")),
            "Describe the difference between the two reviewed balances.");
        string answer = Explain(proposal, review);
        Check(answer.StartsWith("Your primary skill, Negotiation, is rated 4", StringComparison.Ordinal),
            "Typed primary skill must outrank the first role goal.");
        Has(answer, "Charisma 5", "Use the selected review's current linked attribute.");
        Has(answer, "Con 3 also uses Charisma", "Shared attributes must come from exact projections.");
        Has(answer, "4 skill points and 2 Karma", "Quote projection costs without recomputing.");
        Lacks(answer, negotiation, "Do not expose raw source identities.");
        Lacks(answer, "dice", "Do not invent dice or specialization bonuses.");
        Check(StarterRookSkills.Explain(proposal, review).Count <= 3, "Keep explanations short.");

        var target = new CompletionSuggestion(new(CompletionChoiceDomain.ActiveSkill, negotiation),
            6, "private-reason", CompletionChoiceOrigin.AcceptedAssistant,
            CompletionSuggestionState.TargetMet, 99);
        var targeted = proposal with { Suggestions = [target] };
        answer = Explain(targeted, review);
        Has(answer, "is rated 4", "A stale proposal cannot supply the selected rating.");
        Has(answer, "below its proposed target of 6", "Re-evaluate targets against the selected review.");
        Lacks(answer, "99", "Never render stale evaluated ratings.");
        Lacks(answer, "private-reason", "Do not render model or reason-key prose.");

        var alternative = CreationCompletionPage.StarterExplanation(targeted, review, StarterGroup.Qualities);
        var details = alternative.Children.OfType<Microsoft.Maui.Controls.Label>().Select(label => label.Text).ToArray();
        Check(details[0] == ((Microsoft.Maui.Controls.Label)changed.Children[1]).Text,
            "The kept choices must still lead the alternative.");
        foreach (string fact in new[] { "Negotiation, is rated 4", "below its proposed target of 6", "Con 3 also uses Charisma" })
            Check(details.Count(text => text.Contains(fact, StringComparison.Ordinal)) == 1,
                "The alternative must show the primary skill, target gap and shared attribute once each.");
        Console.WriteLine("PASS Rook alternative shows the selected skill, target gap and shared attribute.");
        Lacks(Explain(targeted with { Suggestions = [target, target] }, review), "target of",
            "Duplicate targets are ambiguous.");
        Lacks(Explain(targeted with { Suggestions = [target with
        { Choice = new(CompletionChoiceDomain.KnowledgeSkill, negotiation) }] }, review), "target of",
            "Target identities include their domain.");

        var neutral = proposal with { Intent = proposal.Intent with { RolePriority = null } };
        var rigger = neutral with { Intent = neutral.Intent with { ArchetypeId = "rigger" } };
        var pilot = Skill("ae91a8a6-80e7-4f52-b9eb-21725a5528a4", "Pilot Ground Craft", 4)
            with { DefaultAttribute = "REA" };
        var driving = SkillReview(pilot);
        var drivingSkills = driving.Skills!;
        driving = driving with { Skills = drivingSkills with { Attributes = drivingSkills.Attributes with
            { Attributes = [drivingSkills.Attributes.Attributes[0] with { AttributeId = "REA" }] } } };
        Has(Explain(rigger, driving), "piloting your vehicle or drone", "Use a Rigger goal with the actual retained skill.");
        Has(Explain(rigger, driving), "Reaction 5", "Use the selected vehicle skill’s linked attribute.");
        Has(Explain(neutral, review), "Con 3 supports deception", "Resolve canonical role goal identities.");
        var unknown = neutral with { Intent = neutral.Intent with { ArchetypeId = "unknown" } };
        Check(Explain(unknown, review).Length == 0, "No role or target evidence means no explanation.");
        Has(Explain(unknown with { Suggestions = [target] }, review), "Negotiation is rated 4",
            "An evaluated typed target can anchor an unknown role.");
        Check(Explain(proposal with { Intent = proposal.Intent with
        { RolePriority = new(CompletionRolePriorityKind.PrimarySkill, "Negotiation") } }, review).Length == 0,
            "Never resolve typed identities by display name.");
        Check(Explain(proposal with { Intent = proposal.Intent with
        { RolePriority = new(CompletionRolePriorityKind.PrimarySkill, negotiation, "missing") } }, review).Length == 0,
            "A missing specialization cannot establish the selected primary choice.");

        foreach (var unsafeSkill in new[]
        {
            second with { IsEnabled = false }, second with { Blockers = ["blocked"] },
            second with { SourceAnchorIds = [] }, second with { EffectiveRating = null },
            second with { DefaultAttribute = "UNKNOWN" }, second with { Name = negotiation },
            second with { IsNativeLanguage = true }, second with { Name = "Con" }
        })
            Check(Explain(proposal, SkillReview(first, unsafeSkill)).Length == 0,
                "Unsafe primary evidence must not fall through to a different role goal.");
        Check(Explain(proposal, SkillReview(first, second, second with { IsEnabled = false })).Length == 0,
            "Filtering must not hide an ambiguous disabled duplicate.");
        var projected = review.Skills!;
        var attribute = projected.Attributes.Attributes[0];
        foreach (var attributes in new IReadOnlyList<CharacterCreationAttributeProjection>[]
        {
            [], [attribute, attribute], [attribute with { IsEnabled = false }],
            [attribute with { DisableReasons = ["blocked"] }], [attribute with { SourceAnchorIds = [] }]
        })
            Check(Explain(proposal, review with { Skills = projected with
            { Attributes = projected.Attributes with { Attributes = attributes } } }).Length == 0,
                "Missing, ambiguous or blocked attributes cannot support a relationship.");
        Check(Explain(proposal, review with { Skills = null }).Length == 0, "Missing projection must be silent.");
        Check(Explain(proposal, review with { InputsSnapshotDigest = "other" }).Length == 0,
            "Do not combine scopes.");
        Check(Explain(proposal, review with { Request = review.Request with
        { InputsSnapshotDigest = "other" } }).Length == 0, "The review request must share the scope.");
        Check(Explain(proposal, review with { Skills = projected with { Blockers = ["blocked"] } }).Length == 0,
            "Blocked skill reviews must be silent.");
        var previousCulture = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            foreach (var (culture, primaryWord) in new[] { ("de-AT", "Hauptfertigkeit"), ("es-MX", "habilidad principal") })
            {
                System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
                Has(Explain(proposal, review), primaryWord, "Localize the explanation.");
                Lacks(Explain(proposal, review), "Your primary skill", "Do not fall back to English.");
                Has(Explain(neutral, review), CreationFlowStrings.Get("Completion.RookSkill.Goal.Deception", "missing"),
                    "Localize the role goal.");
            }
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = previousCulture; }
    }

    private static CharacterCreationSkillProjection Skill(string id, string name, int rating)
        => new(id, CharacterCreationSkillKinds.Active, name, "Social", "CHA", null,
            rating, rating, rating, null, null, false, true, [], ["source"])
        { KarmaCost = 2 };

    private static CompletionAssistantProposal SkillProposal(string id)
        => new("test", new(default!, "scope", "face", new([], []), new())
            { RolePriority = new(CompletionRolePriorityKind.PrimarySkill, id) },
            null, null, null, null!, null!, [], [], [], "proposal");

    private static CharacterCreationCompletionReview SkillReview(params CharacterCreationSkillProjection[] skills)
        => Parse<CharacterCreationCompletionReview>(JsonSerializer.Serialize(new
        {
            Schema = "test", InputsSnapshotDigest = "scope",
            Request = new { InputsSnapshotDigest = "scope", Selections = new { } },
            Balances = new { RemainingCreationKarma = 3, RemainingNuyen = 400 },
            Blockers = Array.Empty<string>(),
            Skills = new
            {
                Skills = skills, Blockers = Array.Empty<string>(),
                Attributes = new
                {
                    Blockers = Array.Empty<string>(),
                    Attributes = new[]
                    {
                        new CharacterCreationAttributeProjection("CHA", "normal", 1, 6, 9,
                            5, 4, 0, 4, 0, true, [], ["attribute-source"])
                    }
                }
            }
        }));

    private static CharacterCreationWizardSnapshot Snapshot(params CharacterCreationLegalOption[] options)
        => new(CharacterCreationWizardSchemas.SnapshotV1, "rook-subject-test", 1,
            "content", "source", "sr5", "runtime", CharacterCreationBuildMethods.Priority,
            false, CharacterCreationWizardStepIds.Foundation, [], [],
            new Dictionary<string, IReadOnlyList<CharacterCreationLegalOption>> { ["heritage"] = options },
            [], [], false, "snapshot");

    private static CharacterCreationLegalOption Option(
        string id, string label, bool enabled, string? disableReasonKey = "Rules.Heritage.Disabled")
        => Parse<CharacterCreationLegalOption>(JsonSerializer.Serialize(new
        {
            OptionId = id, Label = label, IsEnabled = enabled,
            DisableReasonKey = disableReasonKey,
            DisableReasonArguments = disableReasonKey is null ? new Dictionary<string, string>()
                : new Dictionary<string, string> { ["required"] = "7", ["available"] = "2" },
            Costs = new[] { new { BudgetId = "creation-karma", Delta = -5, Unit = "Karma" } },
            SourceId = "source-elf", SourcePage = 42
        }));

    private static CharacterCreationWizardStageState Stage(string id, string label)
        => Parse<CharacterCreationWizardStageState>(JsonSerializer.Serialize(new
        {
            StepId = id, Label = label, Status = "blocked", IsAvailable = false,
            Blockers = new[] { "Projection.Blocked" }, LegalNextStepIds = Array.Empty<string>()
        }));

    private static T Parse<T>(string json) => JsonSerializer.Deserialize<T>(json)!;
    private static string Answer(CharacterCreationWizardSnapshot snapshot, string question)
        => RookLocalGroundedResponder.Answer(snapshot, question);
    private static void Ambiguous(string answer, string first, string second)
    {
        Has(answer, "Please choose one exact subject", "Multiple subjects must be disambiguated.");
        Has(answer, first, "First subject is missing from clarification.");
        Has(answer, second, "Second subject is missing from clarification.");
        Lacks(answer, "currently disabled", "Ambiguity must not explain an arbitrary option.");
    }
    private static void Has(string answer, string expected, string message)
        => Check(answer.Contains(expected, StringComparison.Ordinal), message + " Answer: " + answer);
    private static void Lacks(string answer, string unexpected, string message)
        => Check(!answer.Contains(unexpected, StringComparison.Ordinal), message + " Answer: " + answer);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
