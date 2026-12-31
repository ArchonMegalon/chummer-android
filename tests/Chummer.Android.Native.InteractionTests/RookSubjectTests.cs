using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;

internal static class RookSubjectTests
{
    public static void Run()
    {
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
