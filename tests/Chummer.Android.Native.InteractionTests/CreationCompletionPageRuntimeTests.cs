using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Desktop.Runtime;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Creation;
using Chummer.Presentation.Overview;
using Chummer.Run.Contracts.Completion;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    private static void AssertCompletionPreflightBlockerGuidance(RunnerSessionCoordinator coordinator)
    {
        (string Code, string Key)[] mappings =
        [
            ("physical-initiative-source-unavailable", "Ai.PhysicalInitiativeUnavailable"),
            ("creation-complete-fixed-authority-unavailable", "Ai.CreationAuthorityUnavailable"),
            ("creation-complete-assessment-invalid", "Ai.AssessmentUnavailable"),
            ("creation-sourcebooks-authority-unavailable", "Ai.SourcebooksUnavailable"),
            ("creation-sourcebooks-authority-invalid", "Ai.SourcebooksUnavailable"),
            ("creation-sourcebooks-execution-authority-required", "Ai.SourcebooksUnavailable"),
            ("creation-sourcebooks-reexport-required", "Ai.SourcebooksUnavailable"),
            ("creation-effective-policy-coverage-unavailable", "Recovery.RuleCoverage"),
            ("creation-completion-review-authority-unavailable", "Ai.ReviewAuthorityUnavailable"),
            ("creation-complete-campaign-authority-unavailable", "Ai.CampaignAuthorityUnavailable")
        ];
        const string preparationFailure = "completion-ui-request-preparation-failed";
        const string unrelatedBlocker = "creation-sourcebooks-authority-unavailable";
        const string qualityReviewRequired = "completion.quality-bundle.review-required";
        string[] unresolvedResultCodes = ["completion-ui-request-result-unavailable", "completion-ui-load-failed"];
        Require(!CreationCompletionPage.HasUnresolvedHostedResult([]),
            "An empty blocker list must not imply an unresolved hosted result.");
        Require(!CreationCompletionPage.HasUnresolvedHostedResult([unrelatedBlocker]),
            "Unrelated blockers must not imply an unresolved hosted result.");
        Require(!CreationCompletionPage.HasUnresolvedHostedResult([preparationFailure]),
            "A known pre-dispatch preparation failure must not imply an unresolved hosted result.");
        Require(CreationCompletionPage.HasUnresolvedHostedResult(unresolvedResultCodes),
            "Both exact unresolved-result codes must be recognized together.");
        foreach (string code in unresolvedResultCodes)
        {
            foreach (string[] blockers in new string[][]
            {
                [code],
                [code, preparationFailure, unrelatedBlocker],
                [preparationFailure, code, unrelatedBlocker],
                [unrelatedBlocker, preparationFailure, code],
                [preparationFailure, code, code, unrelatedBlocker]
            })
                Require(CreationCompletionPage.HasUnresolvedHostedResult(blockers),
                    "An exact unresolved-result code must be recognized anywhere, including mixed or duplicate lists.");
            foreach (string diagnostic in new[] { code + ": private diagnostic", code + ".private-detail",
                code.ToUpperInvariant(), " " + code, code + " " })
                Require(!CreationCompletionPage.HasUnresolvedHostedResult([preparationFailure, diagnostic]),
                    "Decorated diagnostics must not imply an unresolved hosted result.");
        }
        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var culture in new[]
            {
                (Name: "en-GB", Manual: "You can continue editing manually.",
                    Initiative: "The app could not verify this metatype’s physical initiative for suggestions. You can continue editing manually.",
                    OpenFailed: "Starter suggestions could not be displayed. Return to creation and continue editing manually.",
                    InputsUnverified: "The app could not verify the character and rules needed for suggestions. Review your saved creation choices and enabled rules, or continue editing manually.",
                    ValidationFailed: "The app could not finish validating these suggestions. Review your choices manually in creation. If an original AI request is retained, check its status.",
                    PreparationFailed: "The app could not finish preparing this request. Return to creation and review your choices manually. No suggestion request was sent.",
                    ResultUnavailable: "The app could not finish loading the result of this request. Return to creation and continue editing manually. Keep your app data and do not send another request while its outcome is unknown.",
                    RecoveryRequired: "Check the original AI request or stop AI to verify cancellation. Reopening this page will not repeat the request.",
                    Sourcebooks: "The app could not verify the enabled sourcebooks for suggestions. You can continue editing manually."),
                (Name: "de-AT", Manual: "Du kannst manuell weiterarbeiten.",
                    Initiative: "Die App konnte die körperliche Initiative dieses Metatyps für Vorschläge nicht überprüfen. Du kannst manuell weiterarbeiten.",
                    OpenFailed: "Startervorschläge konnten nicht angezeigt werden. Kehre zur Charaktererschaffung zurück und bearbeite die Figur manuell weiter.",
                    InputsUnverified: "Die App konnte die für Vorschläge nötige Figur und ihre Regeln nicht überprüfen. Prüfe deine gespeicherten Erschaffungsentscheidungen und aktivierten Regeln oder bearbeite manuell weiter.",
                    ValidationFailed: "Die Prüfung dieser Vorschläge konnte nicht abgeschlossen werden. Prüfe deine Auswahl manuell in der Charaktererschaffung. Ist ein ursprünglicher KI-Auftrag vermerkt, prüfe seinen Status.",
                    PreparationFailed: "Die App konnte die Vorbereitung dieser Anfrage nicht abschließen. Kehre zur Charaktererschaffung zurück und prüfe deine Auswahl manuell. Es wurde keine Anfrage nach Vorschlägen gesendet.",
                    ResultUnavailable: "Die App konnte das Ergebnis dieser Anfrage nicht vollständig laden. Kehre zur Charaktererschaffung zurück und bearbeite die Figur manuell weiter. Behalte deine App-Daten und sende keine weitere Anfrage, solange der Ausgang unklar ist.",
                    RecoveryRequired: "Prüfe den ursprünglichen KI-Auftrag oder stoppe die KI, um den Abbruch zu prüfen. Erneutes Öffnen dieser Seite wiederholt den Auftrag nicht.",
                    Sourcebooks: "Die App konnte die für Vorschläge aktivierten Quellenbücher nicht überprüfen. Du kannst manuell weiterarbeiten."),
                (Name: "es-ES", Manual: "Puedes seguir editando manualmente.",
                    Initiative: "La aplicación no pudo verificar la iniciativa física de este metatipo para las sugerencias. Puedes seguir editando manualmente.",
                    OpenFailed: "No se pudieron mostrar las sugerencias iniciales. Vuelve a la creación y sigue editando manualmente.",
                    InputsUnverified: "La aplicación no pudo verificar el personaje y las reglas necesarios para las sugerencias. Revisa tus elecciones de creación guardadas y las reglas activadas, o sigue editando manualmente.",
                    ValidationFailed: "No se pudo terminar de validar estas sugerencias. Revisa tus elecciones manualmente en la creación. Si hay una solicitud de IA original conservada, comprueba su estado.",
                    PreparationFailed: "La aplicación no pudo terminar de preparar esta solicitud. Vuelve a la creación y revisa tus elecciones manualmente. No se envió ninguna solicitud de sugerencias.",
                    ResultUnavailable: "La aplicación no pudo terminar de cargar el resultado de esta solicitud. Vuelve a la creación y sigue editando manualmente. Conserva los datos de la aplicación y no envíes otra solicitud mientras se desconozca el resultado.",
                    RecoveryRequired: "Comprueba la solicitud original de IA o detén la IA para verificar la cancelación. Reabrir esta página no repetirá la solicitud.",
                    Sourcebooks: "La aplicación no pudo verificar los libros de reglas activados para las sugerencias. Puedes seguir editando manualmente.")
            })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture.Name);
                string fallback = Guidance("Blocked");
                Require(fallback.EndsWith(culture.Manual, StringComparison.Ordinal),
                    "Unknown completion failures must allow manual editing in " + culture.Name);
                foreach (var mapping in mappings)
                {
                    string expected = Guidance(mapping.Key);
                    Require(expected != fallback && expected.EndsWith(culture.Manual, StringComparison.Ordinal),
                        "Preflight guidance must explain unavailable verification and manual editing in " + culture.Name);
                    if (mapping.Code == "physical-initiative-source-unavailable")
                        Require(expected == culture.Initiative,
                            "Physical initiative guidance must identify this metatype without assigning blame or requesting a resend.");
                    if (mapping.Key == "Ai.SourcebooksUnavailable")
                        Require(expected == culture.Sourcebooks,
                            "Unavailable and invalid sourcebooks must share localized verification guidance in " + culture.Name);
                    AssertMessages([mapping.Code], expected);
                }

                var recoveryMappings = new[]
                {
                    (Code: "completion-ui-open-failed", Key: "Recovery.OpenFailed", Text: culture.OpenFailed),
                    (Code: "completion-ui-inputs-unverified", Key: "Recovery.InputsUnverified", Text: culture.InputsUnverified),
                    (Code: "completion.android.execution-identity-invalid", Key: "Recovery.InputsUnverified", Text: culture.InputsUnverified),
                    (Code: "completion-ui-validation-failed", Key: "Recovery.ValidationFailed", Text: culture.ValidationFailed),
                    (Code: "completion-ui-request-preparation-failed", Key: "Ai.RequestPreparationFailed", Text: culture.PreparationFailed)
                };
                foreach (var mapping in recoveryMappings)
                {
                    Require(Guidance(mapping.Key) == mapping.Text && mapping.Text != fallback,
                        "Completion recovery must use specific localized guidance in " + culture.Name + ": " + mapping.Key);
                    AssertMessages([mapping.Code], mapping.Text);
                    AssertMessages([mapping.Code, mapping.Code], mapping.Text);
                }
                AssertMessages(recoveryMappings.Select(mapping => mapping.Code).ToArray(),
                    culture.OpenFailed, culture.InputsUnverified, culture.ValidationFailed, culture.PreparationFailed);
                AssertMessages(["creation-sourcebooks-authority-invalid", "creation-sourcebooks-authority-unavailable"],
                    culture.Sourcebooks);

                string[] missingResultCodes = ["completion-ui-request-result-unavailable", "completion-ui-load-failed"];
                Require(Guidance("Ai.RequestResultUnavailable") == culture.ResultUnavailable
                    && culture.ResultUnavailable != fallback && culture.ResultUnavailable != culture.PreparationFailed
                    && Guidance("Ai.RecoveryRequired") == culture.RecoveryRequired
                    && culture.ResultUnavailable != culture.RecoveryRequired,
                    "Missing results must distinguish unknown custody from preparation and retained-original recovery in "
                        + culture.Name);
                foreach (string code in missingResultCodes)
                {
                    AssertMessages([code], culture.ResultUnavailable);
                    AssertMessages([code, code], culture.ResultUnavailable);
                }
                AssertMessages(missingResultCodes, culture.ResultUnavailable);
                AssertMessages(["completion-ui-request-preparation-failed", .. missingResultCodes],
                    culture.PreparationFailed, culture.ResultUnavailable);
                AssertMessages([.. missingResultCodes, "completion-ui-request-preparation-failed"],
                    culture.ResultUnavailable, culture.PreparationFailed);

                // A retained original observed on an old appearance is not current custody.
                var unconfirmedRecovery = new CreationCompletionPage(coordinator);
                var session = unconfirmedRecovery.Suggestions;
                Require(session.Publish(session.BeginRead(), new(coordinator.State, -1,
                    RunnerSessionCoordinator.CompletionAiCustodyState.Retained, false)) && session.HasOriginal,
                    "Setup needs a real stale observation.");
                AssertPageMessages(unconfirmedRecovery, missingResultCodes, culture.ResultUnavailable);
                AssertPageMessages(unconfirmedRecovery, ["completion-ui-request-preparation-failed"], culture.PreparationFailed);

                // A retained quality review that cannot be presented still needs specific guidance, without a new request.
                string[] qualityReviewMessages = RenderPageMessages(new CreationCompletionPage(coordinator), [qualityReviewRequired]);
                Require(qualityReviewMessages.Length == 1 && !string.IsNullOrWhiteSpace(qualityReviewMessages[0])
                    && qualityReviewMessages[0] != fallback
                    && qualityReviewMessages[0] == Guidance("Quality.ReviewUnavailable")
                    && !qualityReviewMessages[0].Contains(qualityReviewRequired, StringComparison.Ordinal),
                    "An unavailable retained quality review must render specific localized guidance in " + culture.Name);
                string qualityReviewGuidance = qualityReviewMessages[0];
                AssertMessages(["unmapped-quality-review"], fallback);
                AssertMessages([qualityReviewRequired, qualityReviewRequired], qualityReviewGuidance);
                AssertMessages([qualityReviewRequired, unrelatedBlocker, "completion.android.original-recovery-required",
                    "unmapped-quality-review"],
                    new[] { qualityReviewGuidance, culture.Sourcebooks, culture.RecoveryRequired, fallback }
                        .Distinct(StringComparer.Ordinal).ToArray());
                AssertMessages(["unmapped-quality-review", "completion.android.original-recovery-required", unrelatedBlocker,
                    qualityReviewRequired],
                    new[] { fallback, culture.RecoveryRequired, culture.Sourcebooks, qualityReviewGuidance }
                        .Distinct(StringComparer.Ordinal).ToArray());

                // Only exact public codes may select specific guidance; decorated diagnostics remain private.
                foreach (string code in mappings.Select(mapping => mapping.Code)
                    .Concat(recoveryMappings.Select(mapping => mapping.Code)).Concat(missingResultCodes).Append(qualityReviewRequired))
                    foreach (string unknown in new[] { code + ": private diagnostic", code + ".private-detail",
                        code.ToUpperInvariant(), " " + code, code + " " })
                        AssertMessages([unknown], fallback);

                // Empty successful blocker lists stay silent; failed reads without a code use the load sentinel.
                AssertMessages([]);
                AssertPageMessages(unconfirmedRecovery, []);
                AssertMessages(["completion-ui-load-failed"], culture.ResultUnavailable);
                foreach (var (code, key) in new[]
                {
                    ("completion.android.preference-unavailable", "Ai.PreferenceUnavailable"),
                    ("completion.android.preference-access", "Ai.PreferenceAccess"),
                    ("completion.android.campaign-expired", "Ai.CampaignExpired"),
                    ("completion-assistant-intent-invalid", "Ai.Setup"),
                    ("completion.ooda.input-invalid", "Ai.Setup"),
                    ("completion-assistant-archetype-baseline-unavailable", "Ai.SkillBaseline"),
                    ("completion-assistant-snapshot-conflict", "Ai.SavedReview"),
                    ("completion.ooda.advice.operation-conflict", "Ai.RequestMismatch"),
                    ("completion.ooda.rule-source-execution-unavailable", "Ai.RulesReview"),
                    ("completion.ooda.scope-invalid", "Ai.RulesReview"),
                    ("completion.ooda.authority-invalid", "Ai.RulesReview"),
                    ("completion.ooda.advice.capture-invalid", "Ai.RulesReview"),
                    ("completion.ooda.no-candidate-proposed", "Ai.NoProposal"),
                    ("completion.ooda.no-reviewable-proposal", "Ai.NoProposal"),
                    ("completion.ooda.response-invalid", "Ai.ResponseInvalid"),
                    ("completion.ooda.unvalidated-selection", "Ai.ResponseInvalid"),
                    ("completion.round.invalid", "Ai.ResponseInvalid"),
                    ("completion.quality-bundle.confirmed-review-required", "Ai.RecoveryRequired"),
                    ("completion.ooda.observation-not-admissible", "Ai.ObservationInvalid"),
                    ("completion.round.unavailable", "Ai.RoundUnavailable")
                })
                {
                    string message = Guidance(key);
                    Require(message != fallback && !message.Contains(code, StringComparison.Ordinal),
                        "Preview failures must select a specific localized message without raw internal codes.");
                    AssertMessages([code], message);
                    AssertMessages([code + ".private-detail"], fallback);
                }
                AssertMessages([null!], fallback);
                AssertMessages([""], fallback);
                AssertMessages([" \t "], fallback);
                AssertMessages(["unmapped-preflight: internal-diagnostic-must-stay-hidden"], fallback);
                AssertMessages([mappings[0].Code, mappings[0].Code], culture.Initiative);
                AssertMessages([mappings[0].Code, "unmapped-preflight"], culture.Initiative, fallback);

                AssertMessages(["completion.android.pending-original"], Guidance("Ai.Pending"));
                AssertMessages(["completion.android.missing-original"], Guidance("Ai.Missing"));
                AssertMessages(["completion.android.original-recovery-required"], Guidance("Ai.RecoveryRequired"));
                AssertMessages(["completion.quality-bundle.confirmed-review-required",
                    "completion.android.original-recovery-required"], Guidance("Ai.RecoveryRequired"));
                AssertMessages(["completion.android.original-recovery-required",
                    "completion.quality-bundle.confirmed-review-required"], Guidance("Ai.RecoveryRequired"));
                AssertMessages(["completion-ui-open-failed", "completion.android.pending-original",
                    "completion-ui-validation-failed", "completion.android.missing-original",
                    "completion.android.original-recovery-required", "completion.android.execution-identity-invalid",
                    "private: player data"], culture.OpenFailed, Guidance("Ai.Pending"), culture.ValidationFailed,
                    Guidance("Ai.Missing"), Guidance("Ai.RecoveryRequired"), culture.InputsUnverified, fallback);
                AssertMessages(["creation-finalization-skills-draft-required"],
                    CreationFlowStrings.FinalizationBlocker("creation-finalization-skills-draft-required"));
            }
        }
        finally { CultureInfo.CurrentUICulture = previousCulture; }

        static string Guidance(string key)
        {
            const string missing = "__missing-preflight-guidance__";
            string value = CreationCompletionPage.Copy(key, missing);
            Require(value != missing, "Completion guidance must have a localized resource: " + key);
            return value;
        }

        void AssertMessages(string[] codes, params string[] expected)
            => AssertPageMessages(new CreationCompletionPage(coordinator), codes, expected);

        void AssertPageMessages(CreationCompletionPage page, string[] codes, params string[] expected)
        {
            Require(RenderPageMessages(page, codes).SequenceEqual(expected),
                "Completion blockers must render only the expected localized guidance in " + CultureInfo.CurrentUICulture.Name);
        }

        string[] RenderPageMessages(CreationCompletionPage page, string[] codes)
        {
            var body = (VerticalStackLayout)typeof(CreationCompletionPage)
                .GetField("_body", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            var footer = (VerticalStackLayout)typeof(CreationCompletionPage)
                .GetField("_footer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            body.Clear();
            typeof(CreationCompletionPage).GetMethod("AddBlockers", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(page, [codes]);
            string[] messages = body.Children.OfType<Label>().Select(label => label.Text).ToArray();
            Require(body.Children.Count == messages.Length && footer.Children.Count == 0,
                "Completion blockers must render only guidance labels without new actions in "
                    + CultureInfo.CurrentUICulture.Name);
            return messages;
        }
    }

    private static void AssertCompletionCoverageBlockerGuidance(RunnerSessionCoordinator coordinator)
    {
        const string weapon = "completion.ooda.coverage.weapons.no-evaluated-line";
        const string ammunition = "completion.ooda.coverage.ammunition.core-coverage-unavailable";
        const string ammunitionBlocked = "completion.ooda.coverage.ammunition.blocked";
        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var culture in new[]
            {
                (Name: "en-GB",
                    Weapon: "These suggestions include no verified weapon. Review your weapon choice manually in creation.",
                    AmmunitionBlocked: "These suggestions did not pass the ammunition check. In creation, check your firearms, compatible ammunition and initial load.",
                    Ammunition: "Ammunition could not be verified for these suggestions. Review ammunition manually in creation."),
                (Name: "de-AT",
                    Weapon: "Diese Vorschläge enthalten keine überprüfte Waffe. Prüfe deine Waffenwahl manuell in der Charaktererschaffung.",
                    AmmunitionBlocked: "Diese Vorschläge haben die Munitionsprüfung nicht bestanden. Prüfe in der Charaktererschaffung deine Schusswaffen, passende Munition und die anfängliche Ladung.",
                    Ammunition: "Die Munition dieser Vorschläge konnte nicht überprüft werden. Prüfe sie manuell in der Charaktererschaffung."),
                (Name: "es-ES",
                    Weapon: "Estas sugerencias no incluyen un arma verificada. Revisa tu elección de arma manualmente en la creación.",
                    AmmunitionBlocked: "Estas sugerencias no superaron la comprobación de munición. En la creación, revisa tus armas de fuego, la munición compatible y la carga inicial.",
                    Ammunition: "No se pudo verificar la munición de estas sugerencias. Revísala manualmente en la creación.")
            })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture.Name);
                Require(CreationCompletionPage.Copy("Coverage.WeaponsMissing", "missing-weapon-guidance") == culture.Weapon
                    && CreationCompletionPage.Copy("Coverage.AmmunitionBlocked", "missing-ammunition-blocked-guidance") == culture.AmmunitionBlocked
                    && CreationCompletionPage.Copy("Coverage.AmmunitionUnavailable", "missing-ammunition-guidance") == culture.Ammunition,
                    "Missing evaluated equipment must have specific manual-review guidance in " + culture.Name);
                string fallback = CreationCompletionPage.Copy("Blocked", "missing-fallback");
                AssertMessages([weapon], culture.Weapon);
                AssertMessages([ammunition], culture.Ammunition);
                AssertMessages([ammunitionBlocked], culture.AmmunitionBlocked);
                AssertMessages([weapon, weapon, ammunition, ammunition], culture.Weapon, culture.Ammunition);
                AssertMessages([ammunitionBlocked, ammunitionBlocked, ammunition], culture.AmmunitionBlocked, culture.Ammunition);
                AssertMessages([]);

                // Only exact public findings receive equipment-specific guidance.
                foreach (string? unknown in new[]
                {
                    null, "", " \t ", "completion.ooda.coverage.weapons.private-detail",
                    "completion.ooda.coverage.ammunition.private-detail", weapon + ": private diagnostic",
                    ammunition + ".private-detail", weapon.ToUpperInvariant(), "private: player data",
                    ammunitionBlocked + ".private-detail", ammunitionBlocked + ": private diagnostic",
                    ammunitionBlocked.ToUpperInvariant()
                })
                    AssertMessages([unknown!], fallback);
                AssertMessages([weapon, "private: player data", ammunition], culture.Weapon, fallback, culture.Ammunition);
                AssertMessages([ammunitionBlocked, "private: player data"], culture.AmmunitionBlocked, fallback);

                // Coverage feedback must leave original-request recovery guidance intact.
                AssertMessages([weapon, "completion.android.pending-original", ammunition,
                    "completion.android.original-recovery-required"], culture.Weapon,
                    CreationCompletionPage.Copy("Ai.Pending", "missing-pending"), culture.Ammunition,
                    CreationCompletionPage.Copy("Ai.RecoveryRequired", "missing-recovery"));
                AssertMessages([ammunitionBlocked, "completion.android.pending-original",
                    "completion.android.original-recovery-required"], culture.AmmunitionBlocked,
                    CreationCompletionPage.Copy("Ai.Pending", "missing-pending"),
                    CreationCompletionPage.Copy("Ai.RecoveryRequired", "missing-recovery"));
            }
        }
        finally { CultureInfo.CurrentUICulture = previousCulture; }

        void AssertMessages(string[] codes, params string[] expected)
        {
            var page = new CreationCompletionPage(coordinator);
            var body = (VerticalStackLayout)typeof(CreationCompletionPage)
                .GetField("_body", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            var footer = (VerticalStackLayout)typeof(CreationCompletionPage)
                .GetField("_footer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            body.Clear();
            typeof(CreationCompletionPage).GetMethod("AddBlockers", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(page, [codes]);
            Require(body.Children.Count == expected.Length && footer.Children.Count == 0
                && body.Children.OfType<Label>().Select(label => label.Text).SequenceEqual(expected),
                "Coverage findings must show only localized review text, without private codes or new actions, in "
                    + CultureInfo.CurrentUICulture.Name);
        }
    }

    private static void AssertCompletionFinalReviewDisplay(CharacterCreationCompletionReviewInputs inputs,
        CharacterCreationCompletionPlan plan, CharacterCreationCompletionFinalizationProjection projection)
    {
        string originalInputs = CharacterCreationCompletionReviewRules.ComputeInputsDigest(inputs);
        string originalProjection = CharacterCreationCompletionFinalizationRules.ComputeProjectionDigest(projection);
        CultureInfo culture = CultureInfo.CurrentUICulture;
        CultureInfo numberCulture = CultureInfo.CurrentCulture;
        try
        {
            foreach (string language in new[] { "en-US", "de-AT", "es-ES" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture;
                var rows = CreationCompletionPage.FinalReviewRows(projection.OrderedDeltas, inputs, plan);
                Require(rows.Count == projection.OrderedDeltas.Count,
                    "The compact display must account for every reviewed delta, including retained/setup details.");
                Require(rows.Any(row => row.Retained) && rows.Any(row => !row.Retained && !row.Setup),
                    "Final review must distinguish retained assignments from changes.");
                string text = string.Join("\n", rows.Select(row => row.Area + ": " + row.Label + ": " + row.Value));
                Require(!System.Text.RegularExpressions.Regex.IsMatch(text, @"(?i)[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}")
                    && !text.Contains("Character change", StringComparison.Ordinal),
                    "Review copy must not expose identities or generic change rows in any covered language.");

                var assignment = inputs.Skills.PrerequisiteDraft.Assignments.FirstOrDefault()
                    ?? throw new InvalidOperationException("SETUP: final display needs a saved priority assignment.");
                var priority = new CharacterCreationFinalizationDelta(1, "priority:" + assignment.CategoryId,
                    CharacterCreationFinalizationDeltaKinds.Build, assignment.CategoryId, null,
                    string.Create(CultureInfo.InvariantCulture, $"{assignment.Rank},{assignment.SumToTenValue}"), 0, 0, []);
                foreach (string method in new[] { CharacterCreationBuildMethods.Priority, CharacterCreationBuildMethods.SumToTen, CharacterCreationBuildMethods.Karma })
                {
                    var observation = inputs with { Skills = inputs.Skills with
                        { PrerequisiteDraft = inputs.Skills.PrerequisiteDraft with { BuildMethod = method } } };
                    var row = CreationCompletionPage.FinalReviewRows([priority], observation, plan).Single();
                    Require(row.Retained && !row.Value.Contains(priority.AfterValue!, StringComparison.Ordinal),
                        "Baseline assignments must not become changes or expose internal Priority tuples.");
                    if (method == CharacterCreationBuildMethods.SumToTen)
                        Require(row.Value.Contains(assignment.SumToTenValue.ToString(CultureInfo.CurrentCulture), StringComparison.Ordinal)
                            && row.Value.Contains(assignment.Rank, StringComparison.Ordinal),
                            "Sum-to-Ten review must retain both the rank and its point value.");
                    if (method == CharacterCreationBuildMethods.Karma)
                        Require(row.Value.Contains(CreationCompletionPage.Copy("Review.Unknown", "Choice details unavailable"), StringComparison.Ordinal),
                            "An unsupported method must not be described as Priority.");
                }

                var attribute = inputs.Skills.Attributes.Attributes.FirstOrDefault()
                    ?? throw new InvalidOperationException("SETUP: final display needs an actual baseline attribute.");
                var rating = new CharacterCreationFinalizationDelta(1, "attribute:" + attribute.AttributeId,
                    CharacterCreationFinalizationDeltaKinds.Attribute, attribute.AttributeId, null,
                    attribute.Current.ToString(CultureInfo.InvariantCulture), 0, 0, []);
                Require(CreationCompletionPage.FinalReviewRows([rating], inputs, plan).Single().Retained,
                    "An unchanged baseline attribute must be retained even when the serialized delta has no before value.");
                var changed = CreationCompletionPage.FinalReviewRows([rating with
                    { AfterValue = (attribute.Current + 1).ToString(CultureInfo.InvariantCulture) }], inputs, plan).Single();
                Require(!changed.Retained && changed.Value == CreationFlowStrings.Format(
                    "Completion.Review.BeforeAfter", "before {0} → after {1}",
                    attribute.Current.ToString(CultureInfo.CurrentCulture), (attribute.Current + 1).ToString(CultureInfo.CurrentCulture)),
                    "Attribute changes must keep actual original and proposed ratings.");

                // This display-only example must also run for mundane runners whose
                // actual authority has no traditions. Never add it to the real review.
                var tradition = new CharacterCreationMagicResonanceCatalogOption(
                    CharacterCreationMagicResonanceSchemas.CatalogOptionV1,
                    new(CharacterCreationMagicResonanceKinds.Tradition, "c0405095-5304-4fbd-b955-203a11f88b73"),
                    "Dr. Singer School", string.Empty, 0m, 1, string.Empty, string.Empty, string.Empty, [], [], true);
                var traditionInputs = inputs with { Magic = inputs.Magic with
                {
                    Authority = inputs.Magic.Authority with { Traditions = [tradition] },
                    Selections = inputs.Magic.Selections with { Tradition = tradition.Identity }
                } };
                var traditionDelta = new CharacterCreationFinalizationDelta(1,
                    tradition.Identity.Kind + ":" + tradition.Identity.SourceId, CharacterCreationFinalizationDeltaKinds.MagicResonance,
                    tradition.Identity.SourceId, null, tradition.Name, 0, 0, []) { TargetName = tradition.Name };
                string traditionName = language == "de-AT" ? "Dr.-Singer-Schule" : "Dr. Singer School";
                var traditionRow = CreationCompletionPage.FinalReviewRows([traditionDelta], traditionInputs, plan).Single();
                Require(traditionRow.Retained && traditionRow.Value == CreationFlowStrings.Format(
                    "Completion.Review.Retained", "{0} · retained", traditionName),
                    "The real localized tradition name must survive punctuation filtering and retain its admitted status.");

                var purchases = plan.Review.Lifestyles ?? throw new InvalidOperationException("SETUP: no reviewed lifestyles.");
                // Core also admits starting cash without a purchased home. Give the
                // two-home formatting example its own rows on a copy of the plan.
                var firstHome = new CharacterCreationLifestyleProjection(
                    new(Guid.Parse("b27966ed-3bb4-4d92-a447-85f1ac25e031"), "low", "Dr.-Singer-Haus",
                        "standard", "month", 2, 100m, 0, false, false, 0, 0, 0, 0, "", "", "", []),
                    Guid.Parse("b27966ed-3bb4-4d92-a447-85f1ac25e030"), "Low", "", "",
                    new(18.5m, 37m, 0, 0, false, false, []), [], "");
                var secondHome = firstHome with { Configuration = firstHome.Configuration with
                    { LifestyleId = Guid.Parse("b27966ed-3bb4-4d92-a447-85f1ac25e032"), Name = "St.-Pauli-Haus" } };
                var homePlan = plan with { Review = plan.Review with { Lifestyles = purchases with { Lifestyles = [firstHome, secondHome] } } };
                var homeInputs = inputs with { Lifestyles = inputs.Lifestyles with { Lifestyles = [] } };
                var homeDeltas = new[] { firstHome, secondHome }.Select((home, index) => new CharacterCreationFinalizationDelta(
                    index + 1, "lifestyle:" + home.Configuration.LifestyleId.ToString("D"), "lifestyle", home.Configuration.LifestyleId.ToString("D"),
                    null, "2", 0, 37, []) { TargetName = home.Configuration.Name }).ToArray();
                var homeRows = CreationCompletionPage.FinalReviewRows(homeDeltas, homeInputs, homePlan);
                Require(homeRows.Select(row => row.Label).Distinct(StringComparer.Ordinal).Count() == 2
                    && homeRows.Select(row => row.Label).SequenceEqual(new[] { firstHome, secondHome }.Select(home =>
                        CreationFlowStrings.Format("Completion.Review.Increments", "{0} · periods",
                            home.Configuration.Name + " (" + home.BaseLifestyleName + ")")))
                    && homeRows.All(row => !row.Retained && !row.Setup && row.Value == "2" + ReviewedCost(0, 37)),
                    "Two admitted homes with the same base, periods and cost must retain their distinct punctuated configuration names.");
                var oldHomes = homeInputs with { Lifestyles = homeInputs.Lifestyles with
                    { Lifestyles = [firstHome.Configuration with { Increments = 1 }, secondHome.Configuration] } };
                var existingHomes = CreationCompletionPage.FinalReviewRows(homeDeltas, oldHomes, homePlan);
                Require(!existingHomes[0].Retained && existingHomes[0].Value == CreationFlowStrings.Format(
                        "Completion.Review.BeforeAfter", "before {0} → after {1}", "1", "2") + ReviewedCost(0, 37)
                    && existingHomes[1].Retained && existingHomes[1].Value == CreationFlowStrings.Format(
                        "Completion.Review.Retained", "{0} · retained", "2") + ReviewedCost(0, 37),
                    "Named homes must preserve actual before/after periods and retained configuration semantics.");

                const string machine = "future.choice:14b6417b-5c41-4eaf-a285-04d0ef7702ea";
                var unknown = new CharacterCreationFinalizationDelta(1, machine, "future-kind", machine,
                    machine, "internal.choice.key", 2, 3, []) { TargetName = machine };
                var fallback = CreationCompletionPage.FinalReviewRows([unknown], inputs, plan).Single();
                Require(!fallback.Retained && !fallback.Setup
                    && !fallback.Value.Contains(machine, StringComparison.Ordinal)
                    && !fallback.Value.Contains("internal.choice.key", StringComparison.Ordinal)
                    && !fallback.Label.Contains(machine, StringComparison.Ordinal),
                    "Unknown semantics must stay visible without exposing technical keys or claiming they are retained.");
                var numeric = CreationCompletionPage.FinalReviewRows([unknown with { BeforeValue = "17.25", AfterValue = "29.5" }], inputs, plan).Single();
                Require(numeric.Value == CreationFlowStrings.Format("Completion.Review.BeforeAfter", "before {0} → after {1}",
                    17.25m.ToString("0.##", CultureInfo.CurrentCulture), 29.5m.ToString("0.##", CultureInfo.CurrentCulture)) + ReviewedCost(2, 3),
                    "Safe unknown numeric before/after values must remain inspectable.");
                foreach (string identity in new[] { machine, "internal.choice.key", new string('a', 32), new string('b', 64) })
                {
                    var named = CreationCompletionPage.FinalReviewRows([unknown with
                        { Kind = CharacterCreationFinalizationDeltaKinds.Gear, AfterValue = "3", TargetName = "Item " + identity }], inputs, plan).Single();
                    Require(named.Label == CreationFlowStrings.Format("Completion.Review.Quantity", "{0} · quantity",
                            CreationCompletionPage.Copy("Review.Unknown", "Choice details unavailable"))
                        && named.Value == "3" + ReviewedCost(2, 3),
                        "Embedded GUIDs, hashes and internal identities must not leak or hide the numeric quantity.");
                }
                const string unknownKey = "unrecognized.choice.key";
                foreach (string kind in new[] { "future-kind", "lifestyle", CharacterCreationFinalizationDeltaKinds.MagicResonance })
                {
                    var unadmitted = CreationCompletionPage.FinalReviewRows([unknown with
                    {
                        Kind = kind, DeltaId = unknownKey, TargetId = unknownKey, TargetName = unknownKey,
                        BeforeValue = null, AfterValue = unknownKey, KarmaCost = 0, NuyenCost = 0
                    }], inputs, plan).Single();
                    string unavailable = CreationCompletionPage.Copy("Review.Unknown", "Choice details unavailable");
                    Require(!unadmitted.Retained && unadmitted.Value == unavailable
                        && unadmitted.Label == (kind == "lifestyle"
                            ? CreationFlowStrings.Format("Completion.Review.Increments", "{0} · periods", unavailable) : unavailable),
                        "Unknown identities without an admitted display name must fall back without exposing raw delta keys.");
                }
            }
        }
        finally { CultureInfo.CurrentUICulture = culture; CultureInfo.CurrentCulture = numberCulture; }
        Require(originalInputs == CharacterCreationCompletionReviewRules.ComputeInputsDigest(inputs)
            && originalProjection == CharacterCreationCompletionFinalizationRules.ComputeProjectionDigest(projection),
            "Display projection must not modify the original inputs or Core review.");

        static string ReviewedCost(decimal karma, decimal nuyen) => " · " + CreationFlowStrings.Format(
            "Completion.Review.Cost", "reviewed total: {0} Karma, {1} ¥",
            karma.ToString("0.##", CultureInfo.CurrentCulture), nuyen.ToString("0.##", CultureInfo.CurrentCulture));
    }

    private static void AssertCompletionSkillKarmaDisplay(CharacterCreationCompletionReviewInputs inputs,
        CharacterCreationCompletionPlan plan)
    {
        Require(inputs.Skills.KarmaPurchasePolicy is not null,
            "The completion reader must request Core's source-bound skill Karma policy.");
        string beforeInputs = JsonSerializer.Serialize(inputs), beforePlan = JsonSerializer.Serialize(plan);
        var selections = plan.Selections;
        var points = CharacterCreationSkillsService.PreviewCompletionPurchases(inputs.Skills,
            selections.AttributeAllocations, selections.SkillAllocations, selections.GroupAllocations, []).Value!;
        Require(points is { Blockers.Count: 0 }, "SETUP: the point/grant allocation must have a Core preview.");
        var sources = new[]
        {
            inputs.Skills.Authority.ActiveSkills.Single(row => row.SourceSkillId == "04e1eb3e-e82d-485b-a7fd-1e677df2a070"),
            inputs.Skills.Authority.KnowledgeSkills.Single(row => row.SourceSkillId == "0af06344-3637-4160-813b-a33dda2d16aa")
        };
        var originalCulture = CultureInfo.CurrentUICulture;
        var originalNumbers = CultureInfo.CurrentCulture;
        try
        {
            foreach (var source in sources)
            {
                var point = points.Skills.SingleOrDefault(row => row.Kind == source.Kind && row.SourceSkillId == source.SourceSkillId);
                int pointRating = point?.Rating ?? 0;
                string? specialization = source.Kind == CharacterCreationSkillKinds.Active
                    ? source.Specializations.First().OptionId : null;
                Require(specialization is null || pointRating > 0 && point?.SpecializationOptionId is null,
                    "SETUP: specialization-only coverage needs an existing point-funded skill without a specialization.");
                // Test choices only. All prices, levels and specialization flags below
                // come from the real future Core quote, not a synthetic pricing fixture.
                foreach (int increase in specialization is null ? new[] { 1 } : new[] { 1, 0 })
                {
                    var purchase = new CharacterCreationSkillKarmaPurchase(source.SourceSkillId, source.Kind,
                        source.SourceNodeDigest, pointRating + increase, specialization);
                    var quoted = CharacterCreationSkillsService.PreviewCompletionPurchases(inputs.Skills,
                        selections.AttributeAllocations, selections.SkillAllocations, selections.GroupAllocations, [purchase]);
                    Require(quoted is { Outcome: CharacterCreationFoundationOutcomes.Success, Value.Blockers.Count: 0 },
                        "SETUP: Core must quote the display test purchase: " + string.Join(",", quoted.Blockers));
                    var skill = quoted.Value!.Skills.Single(row => row.Kind == source.Kind && row.SourceSkillId == source.SourceSkillId);
                    // This detached display fixture does not claim full wallet admission.
                    var displayedPlan = plan with { Selections = selections with { SkillKarmaPurchases = [purchase] },
                        Review = plan.Review with { Skills = quoted.Value } };
                    var delta = new CharacterCreationFinalizationDelta(1, $"skill:{skill.Kind}:{skill.SourceSkillId}",
                        CharacterCreationFinalizationDeltaKinds.Skill, skill.SourceSkillId, null,
                        skill.EffectiveRating?.ToString(CultureInfo.InvariantCulture), skill.KarmaCost, 0, skill.SourceAnchorIds);
                    Require(JsonSerializer.Serialize(points.ActiveSkillPointBudget) == JsonSerializer.Serialize(quoted.Value.ActiveSkillPointBudget)
                        && skill.PointCost == (point?.PointCost ?? 0) && skill.GrantedRating == (point?.GrantedRating ?? 0)
                        && JsonSerializer.Serialize(points.KnowledgeSkillPointBudget) == JsonSerializer.Serialize(quoted.Value.KnowledgeSkillPointBudget)
                        && JsonSerializer.Serialize(points.SkillGroupPointBudget) == JsonSerializer.Serialize(quoted.Value.SkillGroupPointBudget)
                        && JsonSerializer.Serialize(points.Skills.Where(row => row.IsNativeLanguage))
                            == JsonSerializer.Serialize(quoted.Value.Skills.Where(row => row.IsNativeLanguage)),
                        "The purchase quote must preserve point pools, grants and native language.");
                    foreach (string locale in new[] { "en-US", "de-AT", "es-ES" })
                    {
                        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(locale);
                        var proposed = CreationCompletionPage.SkillKarmaPurchaseRows(inputs, displayedPlan).Single();
                        var final = CreationCompletionPage.FinalReviewRows([delta], inputs, displayedPlan).Single();
                        string rating = CreationFlowStrings.Format("Completion.Karma.SkillRating", "missing",
                            pointRating, skill.Rating, skill.KarmaLevels);
                        string funding = CreationFlowStrings.Format("Completion.Karma.SkillFunding", "missing", skill.GrantedRating, skill.PointCost);
                        string cost = CreationFlowStrings.Format("Completion.Karma.SkillCost", "missing", skill.KarmaCost);
                        string finalCost = CreationFlowStrings.Format("Completion.Review.Cost", "missing", skill.KarmaCost, 0);
                        string name = SkillCatalogStrings.SkillName(skill.Kind, skill.SourceSkillId, skill.Name);
                        Require(proposed.Label.Contains(name, StringComparison.Ordinal) && final.Label == proposed.Label
                            && proposed.Value.Contains(rating, StringComparison.Ordinal) && final.Value.Contains(rating, StringComparison.Ordinal)
                            && proposed.Value.Contains(funding, StringComparison.Ordinal) && proposed.Value.Contains(cost, StringComparison.Ordinal)
                            && final.Value.Contains(finalCost, StringComparison.Ordinal)
                            && !final.Retained && !proposed.Value.Contains(source.SourceSkillId, StringComparison.Ordinal),
                            "Proposal and final review must show named, quoted purchases separately from points/grants, including specialization-only purchases.");
                        if (specialization is not null)
                        {
                            string spec = CreationFlowStrings.Format("Completion.Karma.Specialization", "missing",
                                SkillCatalogStrings.SpecializationName(skill.Kind, skill.SourceSkillId, skill.Name, skill.SpecializationName!));
                            Require(proposed.Value.Contains(spec, StringComparison.Ordinal) && final.Value.Contains(spec, StringComparison.Ordinal),
                                "Both review surfaces must name the exact Karma specialization.");
                        }
                        string unavailable = CreationCompletionPage.Copy("Karma.PurchaseUnavailable", "missing");
                        var ambiguousAuthority = inputs.Skills.Authority with
                        {
                            ActiveSkills = source.Kind == CharacterCreationSkillKinds.Active
                                ? inputs.Skills.Authority.ActiveSkills.Concat([source]).ToArray() : inputs.Skills.Authority.ActiveSkills,
                            KnowledgeSkills = source.Kind == CharacterCreationSkillKinds.Knowledge
                                ? inputs.Skills.Authority.KnowledgeSkills.Concat([source]).ToArray() : inputs.Skills.Authority.KnowledgeSkills
                        };
                        Require(CreationCompletionPage.SkillKarmaPurchaseRows(inputs with
                            { Skills = inputs.Skills with { KarmaPurchasePolicy = null } }, displayedPlan).Single().Value == unavailable
                            && CreationCompletionPage.SkillKarmaPurchaseRows(inputs, displayedPlan with
                                { Review = displayedPlan.Review with { Skills = null } }).Single().Value == unavailable
                            && CreationCompletionPage.FinalReviewRows([delta with { KarmaCost = delta.KarmaCost + 1 }], inputs, displayedPlan)
                                .Single().Value.Contains(unavailable, StringComparison.Ordinal),
                            "Missing policy, missing quote and a mismatched final cost must not show an invented purchase.");
                        Require(CreationCompletionPage.SkillKarmaPurchaseRows(inputs with
                            { Skills = inputs.Skills with { Authority = ambiguousAuthority } }, displayedPlan).Single().Value == unavailable
                            && CreationCompletionPage.SkillKarmaPurchaseRows(inputs, displayedPlan with
                                { Review = displayedPlan.Review with
                                    { Skills = quoted.Value with { Skills = quoted.Value.Skills.Concat([skill]).ToArray() } } }).Single().Value == unavailable
                            && CreationCompletionPage.SkillKarmaPurchaseRows(inputs, displayedPlan with
                                { Selections = selections with { SkillKarmaPurchases = [purchase with { SourceNodeDigest = "wrong-source" }] } })
                                .Single().Value == unavailable,
                            "Ambiguous source/quote identity and a changed source digest must not display the first matching purchase.");
                    }
                }
            }
        }
        finally { CultureInfo.CurrentUICulture = originalCulture; CultureInfo.CurrentCulture = originalNumbers; }
        Require(beforeInputs == JsonSerializer.Serialize(inputs) && beforePlan == JsonSerializer.Serialize(plan),
            "Purchase rendering must preserve all manual selections and the original proposal.");
    }

    // Explicit filter only; keep the ordinary unfiltered scenario set unchanged.
    private const string InitialCompletionRefreshScenario = "initial-load-refresh-preview239";
    private const string InitialCompletionDepartureScenario = "initial-load-refresh-departure";
    private static void AssertMissingSkillPermissions(CharacterCreationCompletionReviewInputs inputs,
        IReadOnlyList<CharacterCreationSkillCompletionTarget> targets)
    {
        var skills = inputs.Skills;
        var locked = skills.Allocations.Select(row => new CharacterCreationSkillCompletionTarget(row.Kind, row.SourceSkillId))
            .Concat((skills.CompositeBaseline?.Selections.SkillKarmaPurchases ?? [])
                .Select(row => new CharacterCreationSkillCompletionTarget(row.Kind, row.SourceSkillId))).ToHashSet();
        var savedGroups = skills.GroupAllocations.Select(row => row.GroupId).ToHashSet(StringComparer.Ordinal);
        if (skills.PrerequisiteDraft.TalentSelection?.GrantPlan is { } grants)
        {
            foreach (var grant in grants.ActiveSkills)
                locked.Add(new(CharacterCreationSkillKinds.Active, grant.SourceId));
            foreach (var member in grants.SkillGroups.SelectMany(group => group.MemberSkillSourceIds))
                locked.Add(new(CharacterCreationSkillKinds.Active, member));
        }
        foreach (var group in skills.Authority.SkillGroups.Where(row => savedGroups.Contains(row.GroupId)))
            foreach (var member in group.MemberSkillSourceIds)
                locked.Add(new(CharacterCreationSkillKinds.Active, member));
        Require(!targets.Any(locked.Contains), "Hosted suggestions unlocked an existing skill or native language.");
        foreach (var group in targets.Where(row => row.Kind == CharacterCreationSkillCompletionKinds.Group))
        {
            var members = skills.Authority.SkillGroups.Single(row => row.GroupId == group.SourceId).MemberSkillSourceIds;
            Require(!savedGroups.Contains(group.SourceId)
                && members.All(id => targets.Contains(new CharacterCreationSkillCompletionTarget(CharacterCreationSkillKinds.Active, id))),
                "Hosted suggestions unlocked a saved group or a group with a locked member.");
        }
    }

    private const string InitialCompletionCancelScenario = "initial-load-refresh-cancel";
    private const string InitialCompletionOwnerAbaScenario = "initial-load-refresh-owner-aba";
    private const string InitialCompletionRetryBoundScenario = "initial-load-refresh-retry-bound";

    private static bool IsInitialCompletionRefreshScenario(string scenario)
        => scenario is InitialCompletionRefreshScenario or InitialCompletionDepartureScenario
            or InitialCompletionCancelScenario or InitialCompletionOwnerAbaScenario or InitialCompletionRetryBoundScenario;

    internal static async Task RunCreationCompletionPageAsync(string contentRoot, string? scenarioFilter = null)
    {
        if (scenarioFilter?.StartsWith("cold-", StringComparison.Ordinal) == true)
        {
            await RunCreationCompletionColdAsync(contentRoot, scenarioFilter);
            return;
        }
        if (scenarioFilter?.StartsWith("draft-", StringComparison.Ordinal) == true)
        {
            await RunCreationCompletionDraftPageAsync(contentRoot, scenarioFilter);
            return;
        }

        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousApp = Application.Current;
            var previousCulture = CultureInfo.CurrentUICulture;
            var app = new ReviewRouteApplication();
            Application.Current = app;
            var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
            try
            {
                foreach (string scenario in scenarioFilter is null
                    ? new[] { "coverage-guidance", "progress-guards", "prerequisite", "cash-read-throws", "busy-cancel", "starter-local-owner", "starter-visibility", "starter-live-no", "cancel", "unlink-before-open", "magic-choice-cancel", "talent-style-mystic-adept", "talent-style-adept", "talent-style-technomancer", "loss-decline", "loss-owner-aba", "loss-departure", "discard-owner-aba", "apply-double-tap", "apply", "lost-reply", "unknown", "career-fallback", "career-fallback-retry", "career-fallback-owner", "career-fallback-owner-during", "optional-karma", "manual-weapon", "manual-armor", "manual-both", "manual-lost-reply", "manual-refresh-fault", "manual-cancel", ExactPartialManualScenario }
                    : new[] { scenarioFilter })
                {
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(scenario switch
                    {
                        "apply" => "de-AT",
                        "cancel" or "starter-visibility" or "starter-live-no" => "es-ES",
                        _ => "en-GB"
                    });
                    var owners = new ControlledLinkedOwner();
                    string? distinctTalent = scenario switch
                    {
                        "talent-style-mystic-adept" => CharacterCreationMagicResonanceKinds.MysticAdept,
                        "talent-style-adept" => CharacterCreationMagicResonanceKinds.Adept,
                        "talent-style-technomancer" => CharacterCreationMagicResonanceKinds.Technomancer,
                        _ => null
                    };
                    using var reviewPause = scenario == "busy-cancel" ? new CompletionReviewPause() : null;
                    CompletionServiceProbe? service = null;
                    CompletionReadProbe? completionReader = null;
                    FinalizationThreadProbe? finalizationReader = null;
                    ThrowingCompletionCashService? throwingCash = null;
                    ManualLoadoutServiceProbe? loadoutService = null;
                    var account = CreationPageAccount.For(AndroidAccountLinkStatus.Linked);
                    await using var dashboardRuntime = new NativeRewardRuntime(contentRoot, linkedOwners: owners, accountService: account,
                        creationCompletion: true, creationFinalization: true, creationPrerequisite: true,
                        productionCreationOverview: true,
                        completionReaderDecorator: actual => completionReader = new(actual, ui),
                        finalizationDecorator: scenario == InitialCompletionRetryBoundScenario
                            ? actual => finalizationReader = new(actual, ui) : null,
                        loadoutDecorator: actual => loadoutService = new(actual, ui)
                        { LoseReply = scenario == "manual-lost-reply", FailRefresh = scenario == "manual-refresh-fault" },
                        completionServiceDecorator: actual =>
                        {
                            service = new(actual, ui)
                            {
                                ThrowAfterApply = scenario == "lost-reply",
                                ThrowBeforeApply = scenario == "unknown"
                            };
                            if (scenario == "cash-read-throws") return throwingCash = new(service);
                            return reviewPause is null ? service : new PausedCompletionReviewService(service, reviewPause);
                        });
                    var runtime = dashboardRuntime;
                    if (scenario == CapturedPartialManualScenario)
                    {
                        await RunCapturedPartialManualCompletionAsync(ui, runtime, owners, window, service!, loadoutService!);
                        continue;
                    }
                    await runtime.Coordinator.InitializeAsync();
                    await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                    if (scenario is "preflight-guidance" or "coverage-guidance")
                    {
                        if (scenario == "coverage-guidance") AssertCompletionCoverageBlockerGuidance(runtime.Coordinator);
                        else AssertCompletionPreflightBlockerGuidance(runtime.Coordinator);
                        Require(service!.ReviewCalls == 0 && service.ApplyCalls == 0 && owners.ActiveLeases == 0,
                            "Localized completion guidance dispatched a mutation or retained authority.");
                        ui.AssertHealthy();
                        Console.WriteLine("PASS completion " + scenario + ": English, German and Spanish");
                        continue;
                    }
                    var before = scenario == "prerequisite"
                        ? PreparePrerequisiteOwnerFixture(runtime, CharacterCreationBuildMethods.Priority)
                        : scenario == ExactPartialManualScenario
                            ? PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true, exactPartialManual: true)
                        : scenario.StartsWith("manual-", StringComparison.Ordinal)
                            ? PrepareActualFinalizationReadyContext(runtime, stopBeforeGear: true, omitSkillsBeforeGear: true)
                        : scenario == "magic-choice-cancel"
                            ? PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true,
                                attributeTalent: "Magician", attributeTalentRank: "B", completionMagic: true)
                        : distinctTalent is not null
                            ? PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true,
                                attributeTalent: distinctTalent == CharacterCreationMagicResonanceKinds.MysticAdept
                                    ? "Mystic Adept" : distinctTalent, attributeTalentRank: "C")
                        : PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: scenario is not ("cancel" or "starter-visibility" or "starter-live-no" or "starter-local-owner"));
                    if (scenario is "progress-guards" or "prerequisite" or "starter-visibility" or "starter-live-no" or "cancel" or "unlink-before-open"
                        || IsInitialCompletionRefreshScenario(scenario))
                    {
                        // A linked account needs a matching non-local persistence owner
                        // before the first appearance can read completion custody.
                        CloneFinalizationRecordFixture(runtime, ContactsOwnerA, before);
                        owners.Set(ContactsOwnerA);
                    }
                    await HydrateFinalizationOwnerAsync(runtime, owners, before, contentFreeFailure: scenario == ExactPartialManualScenario);
                    if (scenario == "prerequisite")
                    {
                        Require(runtime.Coordinator.IsCreationCompletionRecoveryOwnerCurrent(runtime.Coordinator.State),
                            "SETUP: linked Priority requires a current owner for Starter recovery.");
                        var prerequisite = await runtime.Coordinator.LoadCreationPrerequisiteAsync();
                        Require(prerequisite is { Outcome: CharacterCreationFoundationOutcomes.Success,
                                Value: { CanEnterAttributes: false, PendingDraft: null } }
                            && runtime.Coordinator.IsCreationPrerequisiteStateCurrent(prerequisite.Value),
                            "SETUP: fresh Priority must have genuine unconfirmed prerequisite authority.");
                    }
                    var files = CompletionFiles(runtime);
                    int readsBeforeDashboard = completionReader!.Calls;
                    var coordinator = runtime.Coordinator;
                    var root = !scenario.StartsWith("manual-", StringComparison.Ordinal) ? new BuildPage(coordinator) : new BuildPage(coordinator,
                        new CharacterCreationResourcesInteractionPresenter(
                            runtime.Services.GetRequiredService<ICharacterCreationResourcesService>(),
                            runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationResourcesService>()),
                        runtime.Presenter, new CharacterCreationGearInteractionPresenter(
                            runtime.Services.GetRequiredService<ICharacterCreationGearService>(),
                            runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationGearService>()));
                    var rootScroll = (IScrollViewController)(ScrollView)root.Content!;
                    rootScroll.ScrollToRequested += (_, _) => rootScroll.SendScrollFinished();
                    var shell = new Shell();
                    shell.Items.Add(new ShellContent { Content = root });
                    window.Page = shell;
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(ReferenceEquals(Shell.Current?.CurrentPage, root),
                        "SETUP: the actual Shell must display the creation dashboard.");
                    IssuedPageLifecycle(root, "OnDisappearing");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(root, "OnAppearing")));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    var navigation = root.Navigation;
                    CharacterCreationLoadoutDraft? manualLoadout = null;
                    if (scenario.StartsWith("manual-", StringComparison.Ordinal))
                    {
                        before = await PurchaseManualLoadoutThroughGearAsync(ui, runtime, owners, root, before, scenario, loadoutService!);
                        manualLoadout = before.Document.AuxiliaryState.CharacterCreationLoadoutDraft!;
                        files = CompletionFiles(runtime);
                    }
                    if (scenario == ExactPartialManualScenario)
                    {
                        await RunExactPartialManualCompletionAsync(ui, runtime, owners, root, window, before, files, service!);
                        continue;
                    }
                    if (IsInitialCompletionRefreshScenario(scenario))
                    {
                        await RunInitialCompletionRefreshAsync(ui, runtime, owners, root, window, before, files,
                            completionReader!, service!, loadoutService!, scenario, finalizationReader);
                        continue;
                    }
                    static bool IsManualAction(Button button) =>
                        button.AutomationId?.StartsWith("creation-next-", StringComparison.Ordinal) == true
                        || button.AutomationId == "creation-finalization-open-review";

                    // On re-entry a partial projection can offer the editors directly while
                    // the legal next-step shortcut and final review have no current authority.
                    static bool IsManualRoute(Button button) =>
                        button.IsEnabled && (IsManualAction(button)
                            || button.AutomationId is "creation-stage-qualities"
                                or "creation-stage-magic-resonance" or "creation-stage-lifestyles");

                    if (scenario == "starter-local-owner")
                    {
                        await root.JoinPageWorkAsync();
                        await ui.DrainDispatchedAsyncVoidAsync();
                        var visible = MinimalVisible(root).ToList();
                        Require(coordinator.Account.IsLinked && owners.Current.IsLocalSingleUser
                            && !coordinator.IsCreationCompletionRecoveryOwnerCurrent(coordinator.State),
                            "SETUP: linked account must still have a local-only runner.");
                        Require(!visible.Any(x => x.AutomationId is "creation-completion-open"
                                or "creation-completion-check-account" or "creation-completion-checking-account"
                                or "creation-completion-original-open"),
                            "A local-only runner exposed an account-specific suggestion control.");
                        Require(visible.OfType<Button>().Any(button => button.IsEnabled
                                && (IsManualAction(button) || button.AutomationId?.StartsWith("creation-stage-", StringComparison.Ordinal) == true)),
                            "Waiting for the runner owner hid manual creation. Controls: "
                                + string.Join(",", visible.OfType<Button>().Select(button => button.AutomationId)));
                        Require(((CreationPageAccount)(object)account).AiReads == 0,
                            "The dashboard read account preferences before runner ownership resolved.");
                        Require(completionReader.Calls == readsBeforeDashboard && service!.ReviewCalls == 0 && service.ApplyCalls == 0,
                            "The dashboard started completion work for a local-only runner.");
                        AssertCompletionFilesUnchanged(runtime, files);
                        ui.AssertHealthy();
                        Console.WriteLine("PASS actual Core/MAUI completion page: starter-local-owner");
                        continue;
                    }
                    Button open = CompletionPageControl<Button>(root, "creation-completion-open");
                    Require(open.IsEnabled, "SETUP: the unfinished Priority runner has no completion entry.");
                    if (scenario is "cancel" or "starter-visibility" or "starter-live-no")
                    {
                        var link = (CreationPageAccount)(object)account;
                        int beforeOpen = root.Navigation.NavigationStack.Count;
                        link.Status = AndroidAccountLinkStatus.Unlinked;
                        await ClickCompletionControlAsync(ui, open);
                        Require(root.Navigation.NavigationStack.Count == beforeOpen && ReferenceEquals(Shell.Current?.CurrentPage, root),
                            "A stale Starter suggestions button must not open after unlinking.");
                        foreach (var status in new[] { AndroidAccountLinkStatus.Unlinked, AndroidAccountLinkStatus.Pending,
                            AndroidAccountLinkStatus.Loading, AndroidAccountLinkStatus.Error })
                        {
                            link.Status = status;
                            IssuedPageLifecycle(root, "Refresh");
                            var unlinkedDashboard = MinimalVisible(root).ToList();
                            Require(!unlinkedDashboard.Any(x => x.AutomationId == "creation-completion-open"),
                                "Only a linked device may display Starter suggestions.");
                            Require(unlinkedDashboard.OfType<Button>().Any(IsManualAction),
                                "Hiding Starter suggestions must preserve manual creation or final review.");
                        }
                        link.AiRead = new("unavailable");
                        link.Status = AndroidAccountLinkStatus.Linked;
                        int reads = link.AiReads;
                        var roster = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
                            .GetField("_linkedAccountReadGate", BindingFlags.Instance | BindingFlags.NonPublic)!
                            .GetValue(runtime.Coordinator)!;
                        Require(roster.Wait(0), "SETUP: linked roster gate is already busy.");
                        try
                        {
                            IssuedPageLifecycle(root, "Refresh");
                            IssuedPageLifecycle(root, "Refresh");
                            var waiting = MinimalVisible(root).ToList();
                            Require(link.AiReads == reads
                                && waiting.Any(x => x.AutomationId == "creation-completion-checking-account")
                                && !waiting.Any(x => x.AutomationId is "creation-completion-open"
                                    or "creation-completion-check-account" or "creation-completion-original-open")
                                && waiting.OfType<Button>().Any(button => button.IsEnabled && IsManualAction(button)),
                                "Roster loading must defer the AI preference check and leave manual creation available.");
                        }
                        finally { roster.Release(); }
                        await root.JoinPageWorkAsync();
                        Require(link.AiReads == reads + 1
                            && !MinimalVisible(root).Any(x => x.AutomationId == "creation-completion-open"),
                            "A failed account read must not be interpreted as default Yes.");
                        var retry = CompletionPageControl<Button>(root, "creation-completion-check-account");
                        link.AiRead = new("ready", new(false, 1, Guid.NewGuid()));
                        ((IButtonController)retry).SendClicked();
                        await root.JoinPageWorkAsync();
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(link.AiReads == reads + 2
                            && !MinimalVisible(root).Any(x => x.AutomationId is "creation-completion-open"
                                or "creation-completion-check-account" or "creation-completion-original-open")
                            && MinimalVisible(root).OfType<Button>().Any(IsManualAction),
                            "A saved No must remove Starter suggestions while leaving manual creation usable.");
                        await ClickCompletionControlAsync(ui, open);
                        Require(root.Navigation.NavigationStack.Count == beforeOpen,
                            "The detached Starter action reopened after opting out.");
                        link.AiRead = new("unavailable");
                        IssuedPageLifecycle(root, "OnDisappearing");
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(root, "OnAppearing")));
                        await root.JoinPageWorkAsync();
                        Require(link.AiReads == reads + 3 && coordinator.IsAccountAiDisabled
                            && !MinimalVisible(root).Any(x => x.AutomationId is "creation-completion-open"
                                or "creation-completion-checking-account" or "creation-completion-check-account"),
                            "A failed refresh after opting out must keep the Starter row and retry hidden.");
                        Require(MinimalVisible(root).OfType<Button>().Any(IsManualRoute),
                            "A failed account refresh after opt-out also hid manual creation.");
                        link.AiRead = new("ready", new(true, 2, Guid.NewGuid()));
                        IssuedPageLifecycle(root, "OnDisappearing");
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(root, "OnAppearing")));
                        await root.JoinPageWorkAsync();
                        await ui.DrainDispatchedAsyncVoidAsync();
                        open = CompletionPageControl<Button>(root, "creation-completion-open");
                        Require(link.AiReads == reads + 4 && open.IsEnabled && root.Navigation.NavigationStack.Count == beforeOpen,
                            "A fresh affirmative revision must restore a single entry without launching it.");
                        if (scenario == "starter-live-no")
                        {
                            var privacy = coordinator.CreateAiPreferenceSession(() => true)!;
                            var earlier = coordinator.CreateAiPreferenceSession(() => true)!;
                            var oldYes = link.AiRead;
                            link.AiRead = new("ready", new(false, 3, Guid.NewGuid()));
                            Require(roster.Wait(0), "SETUP: linked read gate busy before live opt-out.");
                            try
                            {
                                await privacy.ReadAsync();
                                Require(coordinator.IsAccountAiDisabled
                                    && !MinimalVisible(root).Any(x => x.AutomationId is "creation-completion-open"
                                        or "creation-completion-checking-account" or "creation-completion-check-account")
                                    && MinimalVisible(root).OfType<Button>().Any(IsManualRoute),
                                    "Live opt-out must hide Starter even while the next account read is queued.");
                            }
                            finally { roster.Release(); }
                            await root.JoinPageWorkAsync();
                            Require(privacy.Preference is { Enabled: false }
                                && !MinimalVisible(root).Any(x => x.AutomationId == "creation-completion-open")
                                && MinimalVisible(root).OfType<Button>().Any(IsManualRoute),
                                "Another view's signed No must hide a previously visible Yes without navigating away.");
                            link.AiRead = oldYes;
                            Require((await earlier.ReadAsync()).Status == "stale" && earlier.Preference is null,
                                "An older affirmative response must not supersede a signed No.");
                            await ClickCompletionControlAsync(ui, open);
                            Require(root.Navigation.NavigationStack.Count == beforeOpen && coordinator.IsAccountAiDisabled,
                                "An old row remained usable after a privacy change.");
                            link.AiRead = new("ready", new(true, 4, Guid.NewGuid()));
                            await privacy.ReadAsync();
                            await root.JoinPageWorkAsync();
                            Require(privacy.Preference is { Enabled: true } && !coordinator.IsAccountAiDisabled
                                && root.Navigation.NavigationStack.Count == beforeOpen,
                                "A fresh signed Yes should restore the entry in place without opening it.");
                            open = CompletionPageControl<Button>(root, "creation-completion-open");
                        }
                    }
                    var dashboardControls = MinimalVisible(root).ToList();
                    var manualActions = dashboardControls.OfType<Button>().Where(button => IsManualAction(button) || IsManualRoute(button)).ToList();
                    if (scenario is "cancel" or "starter-visibility" or "starter-live-no")
                        Require(manualActions.Any(IsManualRoute), "Restoring suggestions lost the manual creation route.");
                    foreach (var manual in manualActions)
                        Require(dashboardControls.IndexOf(manual) < dashboardControls.IndexOf(open),
                            "Optional starter suggestions displaced the legal manual continuation or final review.");

                    // Keep the controllable dashboard-account checks above. Hosted Send
                    // requires the real linked account, synchronized sources and signed
                    // in-process campaign transport, isolated to the Cancel journey.
                    ContinuationAccountFixture? cancelAccountReference = null;
                    int cancelCampaignReads = 0;
                    using var cancelAccount = scenario == "cancel" ? new ContinuationAccountFixture(() =>
                        new AndroidNativeCampaignHttpTransport(new Native1154SignedHandler(cancelAccountReference!, (request, _) =>
                        {
                            Require(CompletionNativeCampaignProtocol.ValidResultRequest(request),
                                "Unexpected Cancel campaign protocol.");
                            cancelCampaignReads++;
                            return Native564Json(Native551Response(request) with { Schema = CompletionNativeCampaignProtocol.ResultSchema });
                        })), productionDeadlines: true) { EnableStarterAi = true } : null;
                    cancelAccountReference = cancelAccount;
                    if (cancelAccount is not null) await cancelAccount.LinkAsync("subject", "completion-page-cancel");
                    var cancelOwners = cancelAccount?.Owner;
                    bool CancelOwnerReleased() => cancelOwners is null
                        || typeof(AndroidAccountOwnerContextAccessor).GetField("_activeLease", BindingFlags.Instance | BindingFlags.NonPublic)!
                            .GetValue(cancelOwners) is null;
                    WorkspaceRuleEnvironmentClient? cancelRuleEnvironments = null;
                    await using var cancelRuntime = cancelAccount is null ? null : new NativeRewardRuntime(contentRoot,
                        linkedOwners: cancelOwners, accountService: cancelAccount.Account, retainedRuleSources: true,
                        creationCompletion: true, creationFinalization: true, creationPrerequisite: true,
                        productionCreationOverview: true,
                        completionReaderDecorator: actual => completionReader = new(actual, ui),
                        completionServiceDecorator: actual => service = new HostedCampaignServiceProbe(actual, ui),
                        ruleEnvironmentsFactory: services => cancelRuleEnvironments = new WorkspaceRuleEnvironmentClient(
                            services.GetRequiredService<IWorkspaceStore>(), services.GetRequiredService<IOwnerContextAccessor>(),
                            services.GetRequiredService<ICharacterSourceDataResolver>(), services.GetRequiredService<ICharacterFileQueries>()));
                    if (cancelRuntime is not null)
                    {
                        await root.JoinPageWorkAsync();
                        AssertCompletionFilesUnchanged(runtime, files);
                        IssuedPageLifecycle(root, "OnDisappearing");
                        runtime = cancelRuntime;
                        coordinator = runtime.Coordinator;
                        await coordinator.InitializeAsync();
                        await AccountStartupTask(coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                        before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: false);
                        var owner = cancelOwners!.Capture();
                        CloneFinalizationRecordFixture(runtime, owner.Owner, before);
                        await runtime.Shell.InitializeAsync(default);
                        await runtime.Presenter.InitializeAsync(default);
                        await runtime.Presenter.LoadAsync(runtime.Id, default);
                        var state = coordinator.State;
                        Require(state.WorkspaceId == before.Id && state.Session.ActiveWorkspaceId == before.Id
                            && state.Profile?.Created == false && state.Error is null && !state.IsBusy
                            && state.DisplayOwnerContext == owner && state.Session.OwnerContext == owner
                            && runtime.Shell.State.OwnerContext == owner && cancelOwners.Capture() == owner
                            && state.ContentRevision == before.ContentRevision && state.SavedRevision == before.SavedRevision,
                            "SETUP: hosted Cancel must hydrate the exact saved runner and linked owner.");
                        using (var bundle = await cancelRuleEnvironments!.ExportAsync(owner, runtime.Id, default))
                        {
                            var exported = new WorkspaceContinuationExportService(
                                runtime.Services.GetRequiredService<IWorkspaceStore>(), cancelOwners).Export(owner, runtime.Id);
                            Require(exported.Success && exported.Value?.SnapshotDigest == bundle.Continuation.SnapshotDigest,
                                "SETUP: Cancel synchronized sources must match the linked runner.");
                            var row = JsonSerializer.SerializeToNode(
                                WorkspaceRoamingRuleEnvironmentSnapshot.From(bundle.Continuation, bundle.Transfer), RoundTestJson)!.AsObject();
                            row["remoteRevision"] = 1;
                            row["serverToken"] = new string('b', 64);
                            cancelAccount!.ListRows = new JsonArray(row);
                        }
                        files = CompletionFiles(runtime);
                        root = new BuildPage(coordinator);
                        var cancelScroll = (IScrollViewController)(ScrollView)root.Content!;
                        cancelScroll.ScrollToRequested += (_, _) => cancelScroll.SendScrollFinished();
                        shell = new Shell();
                        shell.Items.Add(new ShellContent { Content = root });
                        window.Page = shell;
                        await ui.DrainDispatchedAsyncVoidAsync();
                        IssuedPageLifecycle(root, "OnDisappearing");
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(root, "OnAppearing")));
                        await root.JoinPageWorkAsync();
                        await ui.DrainDispatchedAsyncVoidAsync();
                        navigation = root.Navigation;
                        open = CompletionPageControl<Button>(root, "creation-completion-open");
                        Require(open.IsEnabled && ReferenceEquals(Shell.Current?.CurrentPage, root),
                            "SETUP: the linked Cancel runner must expose the actual Build entry.");
                    }
                    await ClickCompletionControlAsync(ui, open);
                    Require(navigation.NavigationStack.Last() is CreationCompletionPage,
                        "The real Build entry did not open the completion assistant.");
                    var page = (CreationCompletionPage)navigation.NavigationStack.Last();
                    IssuedPageLifecycle(root, "OnDisappearing");
                    int lossConfirmations = 0;
                    int sendConsents = 0;
                    var consentAccepted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    var hostedOpened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    using var alerts = new IssuedPageAlerts(page, window, confirmation =>
                    {
                        if (cancelAccount is not null)
                        {
                            Require(confirmation.Title == CreationCompletionPage.Copy("Ai.ConsentTitle", "Send this Finish request?")
                                && confirmation.Accept == CreationCompletionPage.Copy("Ai.ConsentSend", "Send this request")
                                && confirmation.Cancel == CreationCompletionPage.Copy("Ai.ConsentCancel", "Cancel")
                                && sendConsents == 0 && service!.ApplyCalls == 0 && service.DraftApplyCalls == 0,
                                "Cancel must accept exactly one hosted Send consent and no loss confirmation.");
                            sendConsents++;
                            confirmation.SetResult(true); // Explicit synthetic Send consent only.
                            consentAccepted.SetResult();
                            return;
                        }
                        var reviewed = (CharacterCreationCompletionApplyReview?)typeof(CreationCompletionPage)
                            .GetField("_review", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)
                            ?? throw new InvalidOperationException("A loss confirmation has no actual Core review.");
                        Require(confirmation.Title == CreationCompletionPage.Copy("Loss.Title", "missing")
                            && confirmation.Accept == CreationCompletionPage.Copy("Loss.Continue", "missing")
                            && confirmation.Cancel == CreationCompletionPage.Copy("Loss.Back", "missing")
                            && confirmation.Message == ExpectedCompletionLossMessage(reviewed.Projection)
                            && service!.ApplyCalls == 0 && lossConfirmations == 0,
                            "Unexpected or repeated confirmation reached the completion handler.");
                        lossConfirmations++;
                        if (scenario == "apply-double-tap")
                            ((IButtonController)CompletionPageControl<Button>(page, "creation-completion-apply")).SendClicked();
                        if (scenario == "loss-owner-aba")
                        {
                            var originalOwner = owners.Capture();
                            owners.Set(ContactsOwnerB);
                            owners.Set(originalOwner.Owner);
                            Require(owners.Capture() != originalOwner,
                                "SETUP: the real owner stamp must change through A→B→A.");
                        }
                        else if (scenario == "loss-departure") IssuedPageLifecycle(page, "OnDisappearing");
                        confirmation.SetResult(scenario != "loss-decline"); // Explicit synthetic user choice only.
                    });
                    await alerts.PreflightAsync();
                    if (scenario == "unlink-before-open")
                        ((CreationPageAccount)(object)account).Status = AndroidAccountLinkStatus.Unlinked;
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    AssertCompletionHasNoAllocationSettings(page);

                    if (scenario == "unlink-before-open")
                    {
                        var back = CompletionPageControl<Button>(page, "creation-completion-return");
                        Require(back.IsEnabled && !MinimalVisible(page).OfType<Button>().Any(b => b != back),
                            "A page opened after unlinking must allow return without offering suggestions.");
                        IssuedPageLifecycle(page, "Refresh");
                        ((IButtonController)back).SendClicked();
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(ReferenceEquals(navigation.NavigationStack.Last(), page),
                            "A detached Return button navigated after refresh.");
                        await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-return"));
                        Require(navigation.NavigationStack.Count == 1 && ReferenceEquals(Shell.Current?.CurrentPage, root)
                            && service!.ReviewCalls == 0 && service.ApplyCalls == 0 && owners.ActiveLeases == 0
                            && alerts.Titles.Count == 0, "Return after unlinking must leave without review or save.");
                        AssertCompletionFilesUnchanged(runtime, files);
                        IssuedPageLifecycle(page, "OnDisappearing");
                        ui.AssertHealthy();
                        Console.WriteLine("PASS actual Core/MAUI completion page: unlink-before-open");
                        continue;
                    }

                    if (scenario == "prerequisite")
                    {
                        string guidance = CreationCompletionPage.Copy("LoadBlocked",
                            "Complete Build method first, then reopen these suggestions. Your existing choices are unchanged.");
                        string downstream = CreationFlowStrings.FinalizationBlocker("creation-finalization-skills-draft-required");
                        Require(MinimalVisible(page).OfType<Label>().Count(label => label.Text == guidance) == 1
                            && !MinimalVisibleText(page).Contains(downstream, StringComparison.Ordinal),
                            "Fresh Priority must show one prerequisite instruction, not an unreachable Skills instruction.");
                        Require(!MinimalVisible(page).Any(element => element.AutomationId is
                                "creation-completion-archetype" or "creation-completion-preview"
                                or "creation-completion-ai-request"
                                or "creation-completion-review" or "creation-completion-apply"),
                            "Unconfirmed prerequisites exposed suggestion or mutation controls.");
                        MinimalRequireNoMachineValues(page);
                        AssertCompletionFilesUnchanged(runtime, files);
                        await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-cancel"));
                        Require(navigation.NavigationStack.Count == 1
                            && ReferenceEquals(Shell.Current?.CurrentPage, root)
                            && coordinator.State.Profile?.Created == false
                            && service!.ReviewCalls == 0 && service.ApplyCalls == 0,
                            "Cancel from prerequisite guidance must return to creation without review or Apply.");
                        AssertCompletionFilesUnchanged(runtime, files);
                        Require(owners.ActiveLeases == 0 && alerts.Titles.Count == 0,
                            "Prerequisite guidance leaked an owner lease or hid a callback error.");
                        IssuedPageLifecycle(page, "OnDisappearing");
                        ui.AssertHealthy();
                        Console.WriteLine("PASS actual Core/MAUI completion page: prerequisite");
                        continue;
                    }

                    Require(!MinimalVisible(page).Any(x => x.AutomationId == "creation-completion-apply"),
                        "An unreviewed proposal offered Apply.");
                    var inputs = (CharacterCreationCompletionReviewInputs?)typeof(CreationCompletionPage)
                        .GetField("_inputs", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)
                        ?? throw new InvalidOperationException("SETUP: the actual completion input read is missing.");
                    string inputsDigest = CharacterCreationCompletionReviewRules.ComputeInputsDigest(inputs);
                    NativeQualityPeerCounters? cancelPeer = null;
                    CharacterCreationSkillCompletionTarget[]? preparedSkills = null;
                    if (cancelAccount is not null)
                    {
                        var policyRead = await coordinator.LoadCreationCompletionPolicyInputsAsync();
                        inputs = policyRead.Value ?? throw new InvalidOperationException(
                            "SETUP: hosted Cancel policy inputs unavailable: " + string.Join(",", policyRead.Blockers));
                        inputsDigest = CharacterCreationCompletionReviewRules.ComputeInputsDigest(inputs);
                        Require(inputs is { RuleSourceExecutionSchema: CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4,
                                SourcebookSelection: not null }, "SETUP: hosted Cancel requires retained rule inputs.");
                        cancelPeer = InstallNativeQualityPeer(cancelAccount, runtime, inputs,
                            suggestNewQuality: false, equipCandidate: true,
                            onPrepared: prepared =>
                            {
                                Require(prepared.Inputs.SnapshotDigest == inputs.SnapshotDigest
                                    && prepared.Intent.Permissions.AttributeIds.Count == 0
                                    && prepared.AuthorizedBaseline.Attributes.PermittedAttributeOrder.Count == 0,
                                    "Hosted preparation detached the runner or unlocked saved attributes.");
                                var targets = prepared.AuthorizedBaseline.Skills.PermittedTargetOrder;
                                Require(preparedSkills is null && targets.Count > 0
                                    && prepared.Intent.Permissions.SkillTargets.SequenceEqual(targets)
                                    && CharacterCreationSkillCompletionPermissionRules.TrySnapshot(
                                        inputs.Skills.Authority, targets, out _),
                                    "Expected one prepared, unique inventory of available skill choices.");
                                preparedSkills = targets.ToArray();
                            },
                            onRoute: (route, _) => { if (route == "open") hostedOpened.TrySetResult(); });
                    }
                    if (scenario == "starter-live-no")
                    {
                        var detachedPreview = CompletionPageControl<Button>(page, "creation-completion-ai-request");
                        var link = (CreationPageAccount)(object)account;
                        var inputVersion = typeof(CreationCompletionPage)
                            .GetField("_inputVersion", BindingFlags.Instance | BindingFlags.NonPublic)!;
                        long beforeOptOut = (long)inputVersion.GetValue(page)!;
                        // Simulate missing feedback without issuing any provider request.
                        typeof(CreationCompletionPage).GetField("_blockers", BindingFlags.Instance | BindingFlags.NonPublic)!
                            .SetValue(page, new[] { "completion-ui-request-result-unavailable" });
                        link.AiRead = new("ready", new(false, 5, Guid.NewGuid()));
                        await coordinator.CreateAiPreferenceSession(() => true)!.ReadAsync();
                        Require(page.OriginalRequestOnly && (long)inputVersion.GetValue(page)! != beforeOptOut
                            && page.Title == CreationCompletionPage.Copy("Ai.DisabledTitle", "Account AI is off")
                            && !MinimalVisible(page).Any(x => x.AutomationId is "creation-completion-ai-request"
                                or "creation-completion-archetype" or "creation-completion-apply"),
                            "A live opt-out left suggestions visible on the open page.");
                        Require(MinimalVisible(page).OfType<Label>().Any(label => label.Text ==
                            CreationCompletionPage.Copy("Ai.RequestResultUnavailable", "missing")),
                            "Opt-out hid unresolved original-request feedback.");
                        await ClickCompletionControlAsync(ui, detachedPreview);
                        await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-return"));
                        Require(ReferenceEquals(Shell.Current?.CurrentPage, root)
                            && alerts.Titles.Count == 0 && service!.ReviewCalls == 0 && service.ApplyCalls == 0
                            && owners.ActiveLeases == 0, "A stale Preview prompted, dispatched or mutated after opt-out.");
                        AssertCompletionFilesUnchanged(runtime, files);
                        IssuedPageLifecycle(page, "OnDisappearing");
                        ui.AssertHealthy();
                        Console.WriteLine("PASS actual Core/MAUI completion page: starter-live-no");
                        continue;
                    }
                    if (scenario == "starter-visibility")
                    {
                        Require(CompletionPageControl<Button>(page, "creation-completion-ai-request").IsEnabled,
                            "The confirmed default must open the hosted Preview without sending.");
                        await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-cancel"));
                        Require(ReferenceEquals(Shell.Current?.CurrentPage, root)
                            && alerts.Titles.Count == 0 && service!.ReviewCalls == 0 && service.ApplyCalls == 0
                            && owners.ActiveLeases == 0, "Leaving before Preview must return without prompting or mutating.");
                        AssertCompletionFilesUnchanged(runtime, files);
                        IssuedPageLifecycle(page, "OnDisappearing");
                        ui.AssertHealthy();
                        Console.WriteLine("PASS actual Core/MAUI completion page: starter-visibility");
                        continue;
                    }
                    if (scenario == "progress-guards")
                    {
                        AssertCompletionPreflightBlockerGuidance(coordinator);
                        await AssertCompletionCareerSaveConfirmationAsync(ui, coordinator);
                        await AssertCompletionProgressGuardsAsync(ui, runtime, page, owners);
                        AssertCompletionFilesUnchanged(runtime, files);
                        Require(service!.ReviewCalls == 0 && service.ApplyCalls == 0 && owners.ActiveLeases == 0,
                            "Progress interaction dispatched a mutation or retained authority.");
                        IssuedPageLifecycle(page, "OnDisappearing");
                        ui.AssertHealthy();
                        Console.WriteLine("PASS completion stage progress: controls, generation, cancellation and locales");
                        continue;
                    }
                    if (distinctTalent is not null)
                    {
                        await AssertCompletionDistinctTalentPickerAsync(ui, runtime, page, inputs, files, distinctTalent);
                        await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-cancel"));
                        Require(navigation.NavigationStack.Count == 1 && ReferenceEquals(Shell.Current?.CurrentPage, root)
                            && coordinator.State.Profile?.Created == false && service!.ReviewCalls == 0 && service.ApplyCalls == 0
                            && owners.ActiveLeases == 0 && alerts.Titles.Count == 0,
                            "Cancel after changing suggestion styles must return to unchanged creation without review or Apply.");
                        AssertCompletionFilesUnchanged(runtime, files);
                        IssuedPageLifecycle(page, "OnDisappearing");
                        ui.AssertHealthy();
                        Console.WriteLine("PASS actual Core/MAUI completion page: " + scenario);
                        continue;
                    }
                    if (scenario == "magic-choice-cancel")
                    {
                        var choices = CompletionRecommendationBuilder.GetMagicIdentityChoices(
                            inputs, CharacterCreationMagicResonanceKinds.Tradition).ToArray();
                        Picker tradition = CompletionPageControl<Picker>(page, "creation-completion-tradition");
                        Require(inputs.Magic.SelectedTalent.Kind == CharacterCreationMagicResonanceKinds.Magician
                            && inputs.Magic.Selections.Tradition is null && inputs.Magic.Selections.Spells.Count == 0
                            && choices.Length > 1 && tradition.SelectedIndex == 0
                            && (string)tradition.ItemsSource[0]! == MagicCatalogStrings.OptionName(
                                choices[0].Identity.Kind, choices[0].Identity.SourceId, choices[0].Name),
                            "SETUP: a genuine unfinished Magician must show its initial admitted tradition before Preview.");
                        int shamanic = Array.FindIndex(choices,
                            row => row.Identity.SourceId == "8d185e0e-5f49-4992-babd-d1ac9c848f68");
                        Require(shamanic > 0, "SETUP: the actual Shamanic identity must be an editable non-default choice.");
                        tradition.SelectedIndex = shamanic;
                    }
                    Picker archetype = CompletionPageControl<Picker>(page, "creation-completion-archetype");
                    string general = CreationCompletionPage.Copy("Archetype.General", "General survivor");
                    archetype.SelectedIndex = archetype.ItemsSource.Cast<string>().ToList().IndexOf(general);
                    Require(archetype.SelectedIndex >= 0, "SETUP: editable general-survivor archetype is missing.");
                    var language = MinimalVisible(page).OfType<Picker>()
                        .SingleOrDefault(x => x.AutomationId == "creation-completion-native-language");
                    if (language is not null)
                    {
                        Require(language.ItemsSource.Count > 0, "SETUP: no actual source-backed native language available.");
                        language.SelectedIndex = 0;
                    }
                    CharacterCreationStartingNuyenSource? originalCashSource = null;
                    if (scenario == "cash-read-throws")
                    {
                        var originalSources = (CharacterCreationStartingNuyenSource[])typeof(CreationCompletionPage)
                            .GetField("_cashSources", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
                        string? originalDigest = (string?)typeof(CreationCompletionPage)
                            .GetField("_cashDigest", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);
                        originalCashSource = originalSources.SingleOrDefault(row => row.AuthorityDigest == originalDigest);
                        Require(originalCashSource is not null && throwingCash!.CashReads == 0,
                            "SETUP: the page must retain real original cash terms before its proposed-home read fails.");
                    }
                    Button preview = CompletionPageControl<Button>(page, cancelAccount is null
                        ? "creation-completion-preview" : "creation-completion-ai-request");
                    Button? cancelQualityConfirm = null;
                    Action<CompletionAnalysisProgress>? previousAnalysis = null;
                    if (cancelAccount is not null)
                    {
                        // Consent is a local interaction. The synthetic peer then performs real Core quotes.
                        Task send = ui.BeginAsyncVoid(() => ((IButtonController)preview).SendClicked());
                        bool sawProgress = false;
                        try
                        {
                            await JoinIssuedPageAsync(Task.WhenAny(consentAccepted.Task, send));
                            if (consentAccepted.Task.IsCompletedSuccessfully)
                            {
                                await JoinHostedCancelActionAsync(Task.WhenAny(hostedOpened.Task, send));
                                sawProgress = hostedOpened.Task.IsCompletedSuccessfully && !send.IsCompleted
                                    && MinimalVisible(page).Any(x => x.AutomationId == "creation-completion-read-busy");
                            }
                        }
                        finally { await JoinHostedCancelActionAsync(send); }
                        Require(sawProgress, "The page did not show progress during the signed request.");
                        cancelQualityConfirm = CompletionPageControl<Button>(page, "completion-quality-confirm");
                        Require(cancelQualityConfirm.IsEnabled && sendConsents == 1 && alerts.Titles.Count == 1
                            && cancelPeer!.OpenCalls == 1 && cancelPeer.RoundCalls == 2 && cancelPeer.QualityConfirmCalls == 0
                            && service!.ApplyCalls == 0 && service.DraftApplyCalls == 0
                            && typeof(CreationCompletionPage).GetField("_proposal", BindingFlags.Instance | BindingFlags.NonPublic)!
                                .GetValue(page) is null,
                            "Hosted Send must stop at quality review before producing a proposal or saving.");
                        AssertCompletionFilesUnchanged(runtime, files);
                        await JoinHostedCancelActionAsync(ui.BeginAsyncVoid(
                            () => ((IButtonController)cancelQualityConfirm).SendClicked()));
                        Require(cancelPeer.QualityConfirmCalls == 1 && service.ApplyCalls == 0 && service.DraftApplyCalls == 0
                            && !MinimalVisible(page).Any(element => element.AutomationId == "creation-completion-read-busy"),
                            "Confirming the quality review must finish read-only without saving the runner.");
                    }
                    else
                        previousAnalysis = await ClickCompletionPreviewWithProgressAsync(ui, runtime, page, preview,
                            expectFailure: scenario == "cash-read-throws");
                    AssertCompletionHasNoAllocationSettings(page);
                    var proposal = (CompletionAssistantProposal?)typeof(CreationCompletionPage)
                        .GetField("_proposal", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)
                        ?? throw new InvalidOperationException("The real Preview handler did not produce a proposal.");
                    if (cancelAccount is null)
                        Require(proposal.AllocationPolicy == CompletionAllocationPolicy.MissingOnly
                            && proposal.Intent.Permissions.SkillTargets.Count == 0,
                            "Local suggestions lost the missing-only policy or granted skill edits.");
                    else
                    {
                        // The hosted missing-only preparation expands unchosen skills into
                        // eligible catalog identities. Never unlock a saved or granted skill.
                        Require(preparedSkills is not null
                            && proposal.Intent.Permissions.SkillTargets.SequenceEqual(preparedSkills)
                            && proposal.Request.Skills.PermittedTargetOrder.SequenceEqual(preparedSkills),
                            "Quality confirmation changed the prepared skill permissions.");
                        AssertMissingSkillPermissions(inputs, proposal.Intent.Permissions.SkillTargets);
                        Require(proposal.AllocationPolicy == CompletionAllocationPolicy.ExplicitAdditive
                            && proposal.RemoteQualityAdvice is { RetainedCandidateRound: 1, SelectionRound: 2 }
                            && proposal.ProposalDigest == CompletionAssistantRules.ComputeProposalDigest(proposal),
                            "The hosted proposal lost its confirmed Quality selection or digest.");
                    }
                    Require(proposal.Intent.Permissions.AttributeIds.Count == 0,
                        "Suggestions must not unlock saved attributes.");
                    Require(proposal.Intent.InputsSnapshotDigest == inputs.SnapshotDigest
                        && proposal.Request.InputsSnapshotDigest == inputs.SnapshotDigest,
                        "Suggestions no longer refer to the prepared runner.");
                    Require(CharacterCreationCompletionReviewRules.ComputeInputsDigest(inputs) == inputsDigest,
                        "Suggestions changed the original inputs.");
                    if (manualLoadout is not null) AssertManualLoadoutProposal(inputs, proposal, manualLoadout);
                    if (scenario == "cash-read-throws")
                    {
                        var retainedSources = (CharacterCreationStartingNuyenSource[])typeof(CreationCompletionPage)
                            .GetField("_cashSources", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
                        var retainedDigest = typeof(CreationCompletionPage)
                            .GetField("_cashDigest", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);
                        Require(throwingCash!.CashReads == 1 && retainedSources.Length == 0 && retainedDigest is null
                            && !MinimalVisible(page).Any(element => element.AutomationId is
                                "creation-completion-cash-roll" or "creation-completion-cash-source"
                                or "creation-completion-review" or "creation-completion-apply")
                            && !MinimalVisible(page).OfType<Label>().Any(label => label.Text ==
                                CreationKarmaCopy.StartingCash(originalCashSource!.Name,
                                    originalCashSource.Dice, originalCashSource.Multiplier))
                            && MinimalVisible(page).OfType<Label>().Any(label => label.Text ==
                                CreationCompletionPage.Copy("CashUnavailable", "missing-cash-unavailable"))
                            && service!.ReviewCalls == 0 && service.ApplyCalls == 0,
                            "A failed proposal cash read retained stale original cash terms or exposed Review/Apply.");
                        MinimalRequireNoMachineValues(page);
                        AssertCompletionFilesUnchanged(runtime, files);
                        await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-cancel"));
                        ((IButtonController)preview).SendClicked();
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(navigation.NavigationStack.Count == 1
                            && ReferenceEquals(Shell.Current?.CurrentPage, root)
                            && coordinator.State.Profile?.Created == false
                            && throwingCash.CashReads == 1 && service.ReviewCalls == 0 && service.ApplyCalls == 0
                            && owners.ActiveLeases == 0 && alerts.Titles.Count == 0,
                            "Cancel after a failed cash read must leave creation unchanged without replay or leaked authority.");
                        AssertCompletionFilesUnchanged(runtime, files);
                        IssuedPageLifecycle(page, "OnDisappearing");
                        ui.AssertHealthy();
                        Console.WriteLine("PASS actual Core/MAUI completion page: cash-read-throws");
                        continue;
                    }
                    if (scenario == "magic-choice-cancel")
                    {
                        var plan = proposal.Evaluation.Value
                            ?? throw new InvalidOperationException("The Magician preview has no actual Core plan.");
                        var magic = plan.Selections.MagicSelections;
                        var choices = CompletionRecommendationBuilder.GetMagicIdentityChoices(
                            inputs, CharacterCreationMagicResonanceKinds.Tradition).ToArray();
                        var shamanic = choices.Single(row => row.Identity.SourceId == "8d185e0e-5f49-4992-babd-d1ac9c848f68");
                        var expectedSpells = magic.Spells.Where(identity => !inputs.Magic.Selections.Spells.Contains(identity))
                            .Select(identity => inputs.Magic.Authority.Spells.Single(row => row.Identity == identity))
                            .Select(row => CreationCompletionPage.Copy("MagicSpell", "missing-spell") + ": "
                                + MagicCatalogStrings.OptionName(row.Identity.Kind, row.Identity.SourceId, row.Name))
                            .OrderBy(value => value, StringComparer.Ordinal).ToArray();
                        Require(proposal.Intent.PreferredTradition == shamanic.Identity
                            && magic.Tradition == shamanic.Identity && plan.Magic is { IsMagicComplete: true }
                            && expectedSpells.Length > 0
                            && MinimalVisible(page).OfType<Label>()
                                .Where(row => row.AutomationId == "creation-completion-proposed-spell")
                                .Select(row => row.Text).OrderBy(value => value, StringComparer.Ordinal).SequenceEqual(expectedSpells)
                            && CompletionPageControl<Label>(page, "creation-completion-proposed-tradition").Text
                                == CreationCompletionPage.Copy("MagicTradition", "missing-tradition") + ": "
                                    + MagicCatalogStrings.OptionName(shamanic.Identity.Kind, shamanic.Identity.SourceId, shamanic.Name),
                            "The actual page must preserve the edited tradition across refreshes and show exactly Core's new named spells.");
                        MinimalRequireNoMachineValues(page);
                        AssertCompletionFilesUnchanged(runtime, files);

                        var cashSources = (CharacterCreationStartingNuyenSource[])typeof(CreationCompletionPage)
                            .GetField("_cashSources", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
                        var cashDigest = (string?)typeof(CreationCompletionPage)
                            .GetField("_cashDigest", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);
                        var magicCashSource = cashSources.Single(row => row.AuthorityDigest == cashDigest);
                        CompletionPageControl<Entry>(page, "creation-completion-cash-roll").Text =
                            (magicCashSource.Dice * 3).ToString(CultureInfo.InvariantCulture);
                        Button retiredReview = CompletionPageControl<Button>(page, "creation-completion-review");
                        Require(retiredReview.IsEnabled, "SETUP: explicit legal cash must make the old proposal reviewable.");
                        Picker change = CompletionPageControl<Picker>(page, "creation-completion-tradition");
                        int hermetic = Array.FindIndex(choices,
                            row => row.Identity.SourceId == "19320625-bc1a-492f-8904-da6a847e5700");
                        Require(hermetic >= 0 && change.SelectedIndex != hermetic,
                            "SETUP: the actual Hermetic identity must differ from the reviewed Shamanic suggestion.");
                        change.SelectedIndex = hermetic;
                        Require(typeof(CreationCompletionPage).GetField("_proposal", BindingFlags.Instance | BindingFlags.NonPublic)!
                                .GetValue(page) is null
                            && typeof(CreationCompletionPage).GetField("_review", BindingFlags.Instance | BindingFlags.NonPublic)!
                                .GetValue(page) is null
                            && (string?)typeof(CreationCompletionPage).GetField("_roll", BindingFlags.Instance | BindingFlags.NonPublic)!
                                .GetValue(page) == string.Empty
                            && !MinimalVisible(page).Any(row => row.AutomationId is
                                "creation-completion-review" or "creation-completion-apply" or "creation-completion-cash-roll"),
                            "Changing the visible tradition must retire the old proposal, review controls and cash input.");
                        ((IButtonController)retiredReview).SendClicked();
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(service!.ReviewCalls == 0 && service.ApplyCalls == 0,
                            "A stale review button dispatched after the tradition changed.");
                        await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-preview"));
                        var rebuilt = (CompletionAssistantProposal?)typeof(CreationCompletionPage)
                            .GetField("_proposal", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);
                        Require(rebuilt is { } rebuiltProposal && rebuiltProposal.Intent.PreferredTradition == choices[hermetic].Identity
                            && rebuiltProposal.Evaluation.Value?.Selections.MagicSelections.Tradition == choices[hermetic].Identity
                            && rebuiltProposal.ProposalDigest != proposal.ProposalDigest
                            && CompletionPageControl<Picker>(page, "creation-completion-tradition").SelectedIndex == hermetic,
                            "Rebuilding must use and visibly retain the newly selected exact tradition.");
                        await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-cancel"));
                        Require(navigation.NavigationStack.Count == 1 && ReferenceEquals(Shell.Current?.CurrentPage, root)
                            && coordinator.State.Profile?.Created == false && service.ReviewCalls == 0 && service.ApplyCalls == 0
                            && owners.ActiveLeases == 0 && alerts.Titles.Count == 0,
                            "Cancel after editing magic must return to unchanged creation without review, Apply or leaked authority.");
                        AssertCompletionFilesUnchanged(runtime, files);
                        IssuedPageLifecycle(page, "OnDisappearing");
                        ui.AssertHealthy();
                        Console.WriteLine("PASS actual Core/MAUI completion page: magic-choice-cancel");
                        continue;
                    }
                    if (scenario == "cancel")
                    {
                        var savedAttributes = inputs.Skills.Attributes.PendingDraft
                            ?? throw new InvalidOperationException("SETUP: Cancel must use actual saved Attributes.");
                        Require(savedAttributes.Allocations.Count > 0
                            && savedAttributes.Allocations.All(row => row.PriorityPoints == 0 && row.KarmaLevels == 0)
                            && inputs.Skills.Allocations.Any(row => row.IsNativeLanguage),
                            "SETUP: saved baseline must retain actual zero attribute rows and a selected native language.");
                        var selections = proposal.Evaluation.Value?.Selections
                            ?? throw new InvalidOperationException("Saved-baseline suggestions have no Core-evaluated selections.");
                        Require(proposal.Request.Attributes.PermittedAttributeOrder.Count == 0
                            && selections.AttributeAllocations.OrderBy(row => row.AttributeId, StringComparer.Ordinal)
                                .SequenceEqual(savedAttributes.Allocations.OrderBy(row => row.AttributeId, StringComparer.Ordinal))
                            && inputs.Skills.Allocations.All(original => selections.SkillAllocations.Count(row =>
                                row.Kind == original.Kind && row.SourceSkillId == original.SourceSkillId) == 1
                                && selections.SkillAllocations.Any(row => row == original))
                            && inputs.Skills.GroupAllocations.All(original => selections.GroupAllocations.Count(row =>
                                row.GroupId == original.GroupId) == 1
                                && selections.GroupAllocations.Any(row => row == original))
                            && selections.SkillAllocations.Count(row => row.IsNativeLanguage)
                                == inputs.Skills.Allocations.Count(row => row.IsNativeLanguage),
                            "Missing-only suggestions changed saved attribute/skill choices or replaced the native language.");
                        string guidance = CreationCompletionPage.Copy("AttributeChoiceIntent", "missing-attribute-choice-intent");
                        Require(savedAttributes.PlayerChosenAttributeIds is null
                            && proposal.Request.Attributes.PermittedAttributeOrder.Count == 0
                            && guidance != "missing-attribute-choice-intent"
                            && MinimalVisible(page).OfType<Label>().Any(label => label.Text == guidance),
                            "Saved under-target attributes must remain unchanged with visible localized choice-intent guidance.");
                    }
                    MinimalRequireNoMachineValues(page);
                    Entry cash = CompletionPageControl<Entry>(page, "creation-completion-cash-roll");
                    Button check = CompletionPageControl<Button>(page, "creation-completion-review");
                    Require(string.IsNullOrEmpty(cash.Text) && !check.IsEnabled && service!.ApplyCalls == 0,
                        "The assistant fabricated a cash roll or enabled completion without explicit starting cash.");
                    AssertCompletionFilesUnchanged(runtime, files);

                    // The test enters a legal roll explicitly; production must not
                    // invent a roll or silently use this fixture's deterministic value.
                    var proposedCash = await coordinator.LoadCreationCompletionStartingCashAsync(proposal);
                    Require(proposedCash is { Outcome: CharacterCreationFoundationOutcomes.Success,
                            Value: not null, Blockers.Count: 0 },
                        "The admitted proposal did not resolve its actual starting-cash authority: "
                        + string.Join(", ", proposedCash.Blockers));
                    var cashSource = proposedCash.Value!;
                    var pageCashSources = (CharacterCreationStartingNuyenSource[])typeof(CreationCompletionPage)
                        .GetField("_cashSources", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
                    string? pageCashDigest = (string?)typeof(CreationCompletionPage)
                        .GetField("_cashDigest", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);
                    Require(pageCashDigest == cashSource.AuthorityDigest
                        && pageCashSources.Count(row => row.AuthorityDigest == pageCashDigest) == 1
                        && CharacterCreationFinalizationDigest.Compute(pageCashSources.Single(row =>
                            row.AuthorityDigest == pageCashDigest)) == CharacterCreationFinalizationDigest.Compute(cashSource)
                        && MinimalVisible(page).OfType<Label>().Any(label => label.Text ==
                            CreationKarmaCopy.StartingCash(cashSource.Name, cashSource.Dice, cashSource.Multiplier)),
                        "The page's selected and displayed cash terms must match the exact admitted proposal source.");
                    if (scenario == "apply") AssertCompletionRichProposal(page, inputs, proposal, cashSource);
                    if (scenario == "optional-karma")
                    {
                        AssertBoundedKarmaProposal(page, proposal);
                        await AssertExplicitOptionalAttributeKarmaAsync(runtime, owners, ui, inputs, proposal);
                    }
                    AssertCompletionFilesUnchanged(runtime, files);
                    cash.Text = (cashSource.Dice * 3).ToString(CultureInfo.InvariantCulture);
                    Require(check.IsEnabled, "A valid explicit cash total did not enable the Core review.");
                    if (reviewPause is not null)
                    {
                        Task pending = ui.BeginAsyncVoid(() => ((IButtonController)check).SendClicked());
                        try
                        {
                            await reviewPause.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                            AssertCompletionReadProgress(page);
                            var activeAnalysis = CaptureCompletionProgress(page);
                            var activeBar = CompletionPageControl<ProgressBar>(page, "creation-completion-stage-progress");
                            var activeStatus = CompletionPageControl<Label>(page, "creation-completion-read-status");
                            string activeText = activeStatus.Text;
                            await DispatchCompletionProgressAsync(ui, previousAnalysis!,
                                new(CompletionAnalysisStage.FinalReview, 1, 1));
                            Require(activeBar.Progress == 0 && activeStatus.Text == activeText
                                && ReferenceEquals(activeStatus, CompletionPageControl<Label>(page, "creation-completion-read-status")),
                                "A callback from the previous operation changed the current review or rebuilt its controls.");
                            AssertCompletionFilesUnchanged(runtime, files);
                            // Join both actual callbacks through the in-flight
                            // UI operation; do not start a second harness gate.
                            ((IButtonController)CompletionPageControl<Button>(page, "creation-completion-cancel")).SendClicked();
                            await JoinIssuedPageAsync(pending);
                            await DispatchCompletionProgressAsync(ui, activeAnalysis,
                                new(CompletionAnalysisStage.FinalReview, 1, 1));
                            Require(activeBar.Progress == 0 && activeStatus.Text == activeText
                                && !MinimalVisible(page).Any(element => element.AutomationId == "creation-completion-read-busy"),
                                "A canceled/departed review accepted delayed completion progress.");
                        }
                        finally
                        {
                            reviewPause.Release.Set();
                            await JoinIssuedPageAsync(pending);
                        }
                        ((IButtonController)check).SendClicked();
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(navigation.NavigationStack.Count == 1
                            && ReferenceEquals(Shell.Current?.CurrentPage, root)
                            && coordinator.State.Profile?.Created == false
                            && service!.ReviewCalls == 0 && service.ApplyCalls == 0
                            && !MinimalVisible(page).Any(element => element.AutomationId == "creation-completion-apply"),
                            "Cancel during a held read-only review must return without publishing or replaying completion.");
                        AssertCompletionFilesUnchanged(runtime, files);
                        Require(owners.ActiveLeases == 0 && alerts.Titles.Count == 0,
                            "Cancel during read-only progress leaked a lease or hid a callback error.");
                        IssuedPageLifecycle(page, "OnDisappearing");
                        ui.AssertHealthy();
                        Console.WriteLine("PASS actual Core/MAUI completion page: busy-cancel");
                        continue;
                    }
                    if (scenario == "optional-karma") CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-AT");
                    if (cancelAccount is not null)
                        await JoinHostedCancelActionAsync(ui.BeginAsyncVoid(() => ((IButtonController)check).SendClicked()));
                    else
                        await ClickCompletionControlAsync(ui, check);
                    Button apply = CompletionPageControl<Button>(page, "creation-completion-apply");
                    Require(apply.IsEnabled && service!.ReviewCalls == 1 && service.ApplyCalls == 0,
                        "The explicit final review was not produced read-only by Core.");
                    Require(service!.LastReviewProposal is { Selections.Loadout: { } reviewedLoadout } request
                        && request.InputsSnapshotDigest == inputs.SnapshotDigest
                        && CharacterCreationFinalizationDigest.Compute(reviewedLoadout)
                            == CharacterCreationFinalizationDigest.Compute(proposal.Loadout!.Selections),
                        "The actual Review handler did not send the exact typed loadout shown in the summary to Core.");
                    AssertCompletionHasNoAllocationSettings(page);
                    MinimalRequireNoMachineValues(page);
                    AssertCompletionFilesUnchanged(runtime, files);
                    Require(!MinimalVisible(page).Any(element => element.AutomationId == "creation-completion-read-busy"),
                        "Read-only progress remained visible after review completed.");
                    var reviewed = (CharacterCreationCompletionApplyReview)typeof(CreationCompletionPage)
                        .GetField("_review", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
                    Require(service.LastReviewProposal is { } sent
                        && CharacterCreationFinalizationDigest.Compute(sent)
                            == CharacterCreationFinalizationDigest.Compute(reviewed.Proposal),
                        "The displayed review must bind the full request sent to Core.");
                    AssertCompletionLossDisclosure(page, reviewed.Projection);
                    AssertCompletionAvailableActionLabels(page);
                    AssertCompletionFinalReviewDisplay(inputs, proposal.Evaluation.Value!, reviewed.Projection);
                    int disclosureReads = completionReader!.Calls;
                    var disclosureState = coordinator.State;
                    var (retained, retainedDetails) = await AssertCompletionRetainedDetailsAsync(ui, page);
                    Require(completionReader.Calls == disclosureReads && ReferenceEquals(coordinator.State, disclosureState)
                        && service.ReviewCalls == 1 && service.ApplyCalls == 0,
                        "Review disclosure must not reload inputs, change runner state, review or apply completion.");
                    // The helper deliberately renders again to retire old controls.
                    apply = CompletionPageControl<Button>(page, "creation-completion-apply");
                    AssertCompletionFilesUnchanged(runtime, files);
                    if (scenario == "optional-karma")
                    {
                        AssertBoundedKarmaProposal(page, proposal);
                        AssertCompletionSkillKarmaDisplay(inputs, proposal.Evaluation.Value!);
                    }
                    int expectedLossConfirmations = CreationCompletionPage.LossItems(reviewed.Projection).Count > 0 ? 1 : 0;

                    if (scenario.StartsWith("career-fallback", StringComparison.Ordinal))
                        InstallCompletionReturnProbe(page, failures: 1);

                    if (scenario == "discard-owner-aba")
                    {
                        var originalOwner = owners.Capture();
                        owners.Set(ContactsOwnerB);
                        owners.Set(originalOwner.Owner);
                        Button cancel = CompletionPageControl<Button>(page, "creation-completion-cancel");
                        await ClickCompletionControlAsync(ui, cancel);
                        ((IButtonController)apply).SendClicked();
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(ReferenceEquals(navigation.NavigationStack.Last(), page)
                            && service.ApplyCalls == 0 && lossConfirmations == 0,
                            "An owner-stale Discard or Apply changed navigation or dispatched a save.");
                        AssertCompletionFilesUnchanged(runtime, files);
                    }
                    else if (scenario is "cancel" or "manual-cancel")
                    {
                        Button cancel = CompletionPageControl<Button>(page, "creation-completion-cancel");
                        await ClickCompletionControlAsync(ui, cancel);
                        Require(navigation.NavigationStack.Count == 1
                            && ReferenceEquals(Shell.Current?.CurrentPage, root),
                            "Cancel did not return to the original creation page.");
                        if (cancelPeer is not null)
                            Require(cancelPeer.OpenCalls == 1 && cancelPeer.RoundCalls == 2 && cancelPeer.QualityConfirmCalls == 1
                                && service!.ApplyCalls == 0 && service.DraftApplyCalls == 0 && CancelOwnerReleased(),
                                "Cancel replayed hosted suggestions, saved a draft/Career runner or retained an owner lease.");
                        var cancelTraffic = cancelAccount is null ? default : (cancelAccount.CompletionRequests, cancelCampaignReads,
                            cancelPeer!.OpenCalls, cancelPeer.RoundCalls, cancelPeer.QualityReads, cancelPeer.Reviews,
                            cancelPeer.QualityConfirmCalls, cancelPeer.ConfirmedQualityReads);
                        var cancelReads = (completionReader.Calls, service!.CashCalls, service.ReviewCalls, service.DraftReviewCalls);
                        await ClickCompletionDisclosureAsync(ui, retained);
                        Require(!retainedDetails.IsVisible
                            && retained.Text == CreationCompletionPage.Copy("Review.ShowRetained", "Show retained choices and Career setup")
                            && completionReader.Calls == disclosureReads && service.ReviewCalls == 1,
                            "A retained disclosure control reacted after leaving the completion page.");
                        if (cancelQualityConfirm is not null)
                        {
                            ((IButtonController)preview).SendClicked();
                            ((IButtonController)cancelQualityConfirm).SendClicked();
                            ((IButtonController)check).SendClicked();
                        }
                        ((IButtonController)apply).SendClicked();
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(!coordinator.IsCreationCompletionProposalCurrent(proposal)
                            && !coordinator.IsCreationCompletionReviewCurrent(reviewed),
                            "Discard left the old proposal or final review current.");
                        int cashCalls = service!.CashCalls;
                        var discardedCash = await coordinator.LoadCreationCompletionStartingCashAsync(proposal);
                        var discardedApply = await coordinator.ApplyCreationCompletionAsync(reviewed,
                            "discarded-review-must-not-dispatch", explicitlyConfirmed: true);
                        Require(discardedCash.Value is null && discardedApply.Value is null
                            && service.CashCalls == cashCalls,
                            "A discarded review was reused through the coordinator instead of only a stale button.");
                        AssertCompletionFilesUnchanged(runtime, files);
                        Require(service!.ApplyCalls == 0 && coordinator.State.Profile?.Created == false,
                            "A retained Apply control saved after cancellation.");
                        if (cancelAccount is not null)
                            Require(service.DraftApplyCalls == 0 && CancelOwnerReleased() && sendConsents == 1
                                && alerts.Titles.Count == 1
                                && cancelReads == (completionReader.Calls, service.CashCalls, service.ReviewCalls, service.DraftReviewCalls)
                                && cancelTraffic == (cancelAccount.CompletionRequests, cancelCampaignReads,
                                    cancelPeer!.OpenCalls, cancelPeer.RoundCalls, cancelPeer.QualityReads, cancelPeer.Reviews,
                                    cancelPeer.QualityConfirmCalls, cancelPeer.ConfirmedQualityReads),
                                "Stale Send, quality confirmation, Review, Apply or coordinator calls replayed work after Cancel.");
                    }
                    else if (scenario.StartsWith("loss-", StringComparison.Ordinal))
                    {
                        Require(expectedLossConfirmations == 1, "SETUP: loss guards need a genuinely lossy Core projection.");
                        await ClickCompletionControlAsync(ui, apply);
                        Require(lossConfirmations == 1 && service!.ApplyCalls == 0
                            && coordinator.State.Profile?.Created == false
                            && (bool)typeof(CreationCompletionPage).GetField("_applyStarted",
                                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)! == false,
                            "Declined, departed or owner-stale loss acknowledgement dispatched a save.");
                        AssertCompletionFilesUnchanged(runtime, files);
                        if (scenario != "loss-decline")
                        {
                            ((IButtonController)apply).SendClicked();
                            await ui.DrainDispatchedAsyncVoidAsync();
                            Require(lossConfirmations == 1 && service.ApplyCalls == 0,
                                "A retained stale Apply control reopened confirmation or dispatched completion.");
                        }
                    }
                    else
                    {
                        await ClickCompletionControlAsync(ui, apply);
                        Require(service!.ApplyCalls == 1, "The explicit UI action did not dispatch exactly one Apply.");
                        if (scenario.StartsWith("career-fallback", StringComparison.Ordinal))
                        {
                            var fallback = navigation.NavigationStack.Last() as CreationFinalizationReceiptPage
                                ?? throw new InvalidOperationException("The failed direct exit did not open the actual receipt page.");
                            var receipt = DraftPageField<CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt>>(
                                page, "_completion").Value!;
                            object[] custody = CompletionCustody(coordinator);
                            Require(custody.Length == 1
                                && coordinator.TryGetPendingCreationCompletion(out _, out var pending, out var key)
                                && ReferenceEquals(pending, reviewed) && key == service.LastApplyRequest!.IdempotencyKey,
                                "The fallback lost the original completion operation.");
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(fallback, "OnAppearing")));
                            Button openCareer = CompletionPageControl<Button>(fallback, "creation-finalization-open-career");
                            Require(openCareer.IsEnabled && coordinator.IsCreationFinalizationReceiptCurrent(receipt),
                                "The actual fallback did not display the confirmed Career receipt.");
                            var committed = CompletionFiles(runtime);
                            var fallbackReturn = InstallCompletionReturnProbe(fallback,
                                failures: scenario == "career-fallback-retry" ? 1 : 0);
                            var originalOwner = owners.Capture();
                            if (scenario == "career-fallback-owner")
                            {
                                owners.Set(ContactsOwnerB);
                                await ClickCompletionControlAsync(ui, openCareer);
                                Require(fallbackReturn.Calls == 0
                                    && ReferenceEquals(navigation.NavigationStack.Last(), fallback),
                                    "An unrelated owner navigated from a retained receipt control.");
                            }
                            else
                            {
                                if (scenario == "career-fallback-owner-during")
                                    fallbackReturn.AfterReturn = () => owners.Set(ContactsOwnerB);
                                await ClickCompletionControlAsync(ui, openCareer);
                                if (scenario == "career-fallback-retry")
                                {
                                    Require(ReferenceEquals(navigation.NavigationStack.Last(), fallback)
                                        && SameCompletionCustody(custody, CompletionCustody(coordinator))
                                        && coordinator.RetainedCareerCompletion(reviewed)?.Value?.ReceiptDigest == receipt.ReceiptDigest
                                        && service.ApplyCalls == 1,
                                        "Failed fallback navigation erased custody or repeated Apply.");
                                    AssertCompletionFilesUnchanged(runtime, committed);
                                    await ClickCompletionControlAsync(ui, openCareer);
                                }
                                Require(navigation.NavigationStack.Count == 1
                                    && ReferenceEquals(Shell.Current?.CurrentPage, root),
                                    "The fallback handler did not actually navigate to Career.");
                            }
                            Require(service.ApplyCalls == 1
                                && DraftPageField<CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt>>(
                                    page, "_completion").Value?.ReceiptDigest == receipt.ReceiptDigest,
                                "Fallback navigation reapplied completion or replaced the receipt.");
                            AssertCompletionFilesUnchanged(runtime, committed);
                            if (scenario is "career-fallback-owner" or "career-fallback-owner-during")
                            {
                                Require(SameCompletionCustody(custody, CompletionCustody(coordinator))
                                    && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                                    && !coordinator.CanDisplayCreationFinalizationReceipt(receipt),
                                    "Owner-stale fallback disclosed or acknowledged the original operation.");
                                owners.Set(originalOwner.Owner);
                                coordinator.CompleteCreationCompletionNavigation(reviewed);
                                Require(owners.Capture() != originalOwner
                                    && SameCompletionCustody(custody, CompletionCustody(coordinator))
                                    && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _),
                                    "Returning to the account rebound the original completion stamp.");
                                ui.AssertHealthy();
                                continue;
                            }
                            Require(CompletionCustody(coordinator).Length == 0
                                && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _),
                                "Successful fallback navigation did not release completion custody.");
                        }
                        if (scenario == "unknown")
                        {
                            Button recover = CompletionPageControl<Button>(page, "creation-completion-check-result");
                            Require(recover.IsEnabled
                                && !MinimalVisible(page).Any(x => x.AutomationId == "creation-completion-apply"),
                                "An unknown outcome offered a fresh Apply instead of receipt-only recovery.");
                            await ClickCompletionControlAsync(ui, recover);
                            ((IButtonController)apply).SendClicked();
                            await ui.DrainDispatchedAsyncVoidAsync();
                            Require(service.ApplyCalls == 1
                                && lossConfirmations == expectedLossConfirmations
                                && ReferenceEquals(navigation.NavigationStack.Last(), page),
                                "Unknown-outcome recovery repeated Apply/acknowledgement or claimed a completed Career transition.");
                            AssertCompletionFilesUnchanged(runtime, files);
                            MinimalRequireNoMachineValues(page);
                        }
                        else
                        {
                            var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                            if (manualLoadout is not null) AssertFinalManualLoadout(saved, proposal, manualLoadout);
                            Require(saved.ContentRevision == before.ContentRevision + 1
                                && saved.SavedRevision == saved.ContentRevision
                                && saved.Document.AuxiliaryState.CharacterCreationFinalizationReceipts?.Count == 1
                                && coordinator.State.Profile?.Created == true
                                && coordinator.State.ContentRevision == saved.ContentRevision,
                                "Completion did not cold-read one atomic finalization into Career.");
                            Require(navigation.NavigationStack.Count == 1
                                && ReferenceEquals(Shell.Current?.CurrentPage, root),
                                "Completion required an extra Back click instead of entering Career directly.");
                            Require(!coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                                && CompletionCustody(coordinator).Length == 0,
                                "A successful direct or fallback Career exit leaked completion custody.");
                            var committed = CompletionFiles(runtime);
                            ((IButtonController)apply).SendClicked();
                            await ui.DrainDispatchedAsyncVoidAsync();
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(root, "OnAppearing")));
                            Require(MinimalVisible(root).Any(x => x.AutomationId == "build-sr5-career-wizard")
                                && !MinimalVisible(root).Any(x => x.AutomationId == "creation-completion-open"),
                                "The restored root did not expose the usable Career route.");
                            AssertCompletionFilesUnchanged(runtime, committed);
                            Require(service.ApplyCalls == 1, "Retained UI replayed a committed completion.");
                            IssuedPageLifecycle(root, "OnDisappearing");
                        }
                    }
                    Require(owners.ActiveLeases == 0 && CancelOwnerReleased()
                        && alerts.Titles.Count == lossConfirmations + sendConsents
                        && lossConfirmations == (scenario is "cancel" or "manual-cancel" or "discard-owner-aba" ? 0 : expectedLossConfirmations),
                        "Completion leaked an owner lease or hid a callback error in an alert.");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    ui.AssertHealthy();
                    Console.WriteLine("PASS actual Core/MAUI completion page: " + scenario);
                }
            }
            finally
            {
                app.CloseWindow(window);
                Application.Current = previousApp!;
                CultureInfo.CurrentUICulture = previousCulture;
            }
        });
    }

    private static CompletionReturnProbe InstallCompletionReturnProbe(Page page, int failures)
    {
        var proxy = page.Navigation;
        var inner = proxy.GetType().GetProperty("Inner",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("SETUP: actual MAUI navigation proxy has no Inner seam.");
        var probe = new CompletionReturnProbe((INavigation)inner.GetValue(proxy)!, failures);
        inner.SetValue(proxy, probe);
        return probe;
    }

    private sealed class CompletionReturnProbe(INavigation inner, int failures) : INavigation
    {
        public int Calls { get; private set; }
        public Action? AfterReturn { get; set; }
        public IReadOnlyList<Page> NavigationStack => inner.NavigationStack;
        public IReadOnlyList<Page> ModalStack => inner.ModalStack;
        public void InsertPageBefore(Page page, Page before) => inner.InsertPageBefore(page, before);
        public void RemovePage(Page page) => inner.RemovePage(page);
        public Task PushAsync(Page page) => inner.PushAsync(page);
        public Task PushAsync(Page page, bool animated) => inner.PushAsync(page, animated);
        public Task<Page> PopAsync() => inner.PopAsync();
        public Task<Page> PopAsync(bool animated) => inner.PopAsync(animated);
        public Task PushModalAsync(Page page) => inner.PushModalAsync(page);
        public Task PushModalAsync(Page page, bool animated) => inner.PushModalAsync(page, animated);
        public Task<Page> PopModalAsync() => inner.PopModalAsync();
        public Task<Page> PopModalAsync(bool animated) => inner.PopModalAsync(animated);
        public Task PopToRootAsync() => PopToRootAsync(true);
        public async Task PopToRootAsync(bool animated)
        {
            Calls++;
            if (failures > 0) { failures--; throw new IOException("Synthetic completion receipt navigation failure."); }
            await inner.PopToRootAsync(animated);
            AfterReturn?.Invoke();
        }
    }

    private static async Task AssertCompletionDistinctTalentPickerAsync(IssuedPageUiContext ui, NativeRewardRuntime runtime,
        CreationCompletionPage page, CharacterCreationCompletionReviewInputs inputs,
        IReadOnlyDictionary<string, string> files, string talentKind)
    {
        var inferred = Field<CompletionArchetypeSuggestion>("_archetype");
        string digest = CharacterCreationCompletionReviewRules.ComputeInputsDigest(inputs);
        Require(inputs.Magic.SelectedTalent.Kind == talentKind && inferred.ArchetypeId == talentKind,
            "SETUP: the actual Core talent must be the page's original distinct suggestion.");
        foreach (var (locale, mystic, adept, technomancer, artificialIntelligence, unknown) in new[]
        {
            ("en-GB", "Mystic adept", "Adept", "Technomancer", "Artificial intelligence", "Other suggestion style"),
            ("de-AT", "Mystischer Adept", "Adept", "Technomancer", "Künstliche Intelligenz", "Anderer Vorschlagsstil"),
            ("es-ES", "Adepto místico", "Adepto", "Tecnomante", "Inteligencia artificial", "Otro estilo de sugerencias")
        })
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
            RefreshPage();
            string talentName = talentKind switch
            {
                CharacterCreationMagicResonanceKinds.MysticAdept => mystic,
                CharacterCreationMagicResonanceKinds.Adept => adept,
                _ => technomancer
            };
            string general = CreationCompletionPage.Copy("Archetype.General", "missing-general");
            string mage = CreationCompletionPage.Copy("Archetype.Mage", "missing-mage");
            Picker original = AssertPicker(talentName, talentName);
            bool hasPack = CompletionRecommendationBuilder.GetRecommendationPack(talentKind) is not null;
            Require(CompletionPageControl<Button>(page, "creation-completion-preview").IsEnabled == hasPack
                && MinimalVisible(page).OfType<Label>().Any(row => row.Text == CreationCompletionPage.Copy("NoPack", "missing-no-pack")) == !hasPack,
                "A talent without a starter pack must retain manual guidance and disable Preview.");
            Require(DisplayLabel(CharacterCreationMagicResonanceKinds.ArtificialIntelligence) == artificialIntelligence
                && new[] { "internal.talent.unavailable", "future-talent", "d452a39b-7060-4e67-b03f-9b0b63b2f0fa" }
                    .All(id => DisplayLabel(id) == unknown),
                "Known distinct talents need localized names; unknown identifiers must never become visible labels.");

            original.SelectedIndex = Index(original, general);
            Picker changed = AssertPicker(general, talentName);
            Require(Field<string>("_archetypeId") == CompletionAssistantRules.GeneralSurvivor
                && ReferenceEquals(Field<CompletionArchetypeSuggestion>("_archetype"), inferred),
                "The player's suggestion style must change without replacing the original inference.");
            long version = Field<long>("_inputVersion");
            original.SelectedIndex = Index(original, mage);
            Require(ReferenceEquals(changed, CompletionPageControl<Picker>(page, "creation-completion-archetype"))
                && Field<long>("_inputVersion") == version && Field<string>("_archetypeId") == CompletionAssistantRules.GeneralSurvivor,
                "A retired picker event must not change the current style or invalidate current controls.");

            var body = Field<VerticalStackLayout>("_body");
            int position = body.Children.IndexOf(changed);
            body.Remove(changed);
            try
            {
                changed.SelectedIndex = Index(changed, mage);
                Require(Field<long>("_inputVersion") == version && Field<string>("_archetypeId") == CompletionAssistantRules.GeneralSurvivor,
                    "A detached picker must not accept a choice even within its original render.");
            }
            finally { body.Insert(position, changed); }
            RefreshPage();
            changed = AssertPicker(general, talentName);
            changed.SelectedIndex = Index(changed, talentName);
            AssertPicker(talentName, talentName);
            Require(Field<string>("_archetypeId") == talentKind,
                "The original distinct talent must remain selectable after changing suggestion styles.");
            if (talentKind == CharacterCreationMagicResonanceKinds.MysticAdept)
                Require(CompletionPageControl<Label>(page, "creation-completion-mystic-foundation").Text
                    == CreationAllocationStrings.Get("Completion.MysticFoundation", "missing-mystic-boundary"),
                    "Mystic advice must disclose its bounded foundation and manual adept-power choices.");
            RequireOriginalInputs();
            AssertCompletionFilesUnchanged(runtime, files);
        }

        // Exercise the actual Preview handler with the player's supported style,
        // then retire that proposal by returning to the original talent.
        Picker style = CompletionPageControl<Picker>(page, "creation-completion-archetype");
        style.SelectedIndex = Index(style, CreationCompletionPage.Copy("Archetype.General", "missing-general"));
        var language = MinimalVisible(page).OfType<Picker>()
            .SingleOrDefault(row => row.AutomationId == "creation-completion-native-language");
        if (language is not null)
        {
            Require(language.ItemsSource.Count > 0, "SETUP: an admitted native language is required for Preview.");
            language.SelectedIndex = 0;
        }
        Button retiredPreview = CompletionPageControl<Button>(page, "creation-completion-preview");
        await ClickCompletionControlAsync(ui, retiredPreview);
        var proposal = Field<CompletionAssistantProposal?>("_proposal");
        Require(proposal is not null && proposal.Intent.ArchetypeId == CompletionAssistantRules.GeneralSurvivor
            && proposal.Intent.InputsSnapshotDigest == inputs.SnapshotDigest,
            "Preview must retain the player's explicit suggestion style and original input authority.");
        var retiredReview = MinimalVisible(page).OfType<Button>()
            .SingleOrDefault(row => row.AutomationId == "creation-completion-review");
        style = CompletionPageControl<Picker>(page, "creation-completion-archetype");
        style.SelectedIndex = Index(style, DisplayLabel(talentKind));
        Require(Field<CompletionAssistantProposal?>("_proposal") is null
            && Field<CharacterCreationCompletionApplyReview?>("_review") is null && Field<string>("_roll") == string.Empty
            && !MinimalVisible(page).Any(row => row.AutomationId is "creation-completion-review" or "creation-completion-apply"),
            "Returning to the original talent must invalidate the proposal, review, and cash input.");
        ((IButtonController)retiredPreview).SendClicked();
        if (retiredReview is not null) ((IButtonController)retiredReview).SendClicked();
        await ui.DrainDispatchedAsyncVoidAsync();
        Require(Field<CompletionAssistantProposal?>("_proposal") is null && Field<string>("_archetypeId") == talentKind,
            "Retired action controls must not restore a proposal for a previous style.");
        RequireOriginalInputs();
        AssertCompletionFilesUnchanged(runtime, files);

        T Field<T>(string name) => (T)typeof(CreationCompletionPage)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
        void RefreshPage() => typeof(CreationCompletionPage)
            .GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
        static string DisplayLabel(string id) => (string)typeof(CreationCompletionPage)
            .GetMethod("ArchetypeLabel", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [id])!;
        static int Index(Picker picker, string label)
        {
            int index = picker.ItemsSource.Cast<string>().ToList().IndexOf(label);
            Require(index >= 0, "The actual suggestion-style picker lost a localized choice: " + label);
            return index;
        }
        Picker AssertPicker(string selected, string retained)
        {
            Picker picker = CompletionPageControl<Picker>(page, "creation-completion-archetype");
            var labels = picker.ItemsSource.Cast<string>().ToArray();
            Require(labels.Length == 7 && labels.Distinct(StringComparer.Ordinal).Count() == labels.Length
                && labels.Contains(retained, StringComparer.Ordinal) && picker.SelectedItem is string actual && actual == selected,
                "The rendered picker must retain one localized talent choice alongside the six distinct ordinary styles.");
            return picker;
        }
        void RequireOriginalInputs() => Require(ReferenceEquals(Field<CharacterCreationCompletionReviewInputs>("_inputs"), inputs)
            && inputs.Magic.SelectedTalent.Kind == talentKind
            && CharacterCreationCompletionReviewRules.ComputeInputsDigest(inputs) == digest
            && runtime.Coordinator.IsCreationCompletionInputsCurrent(inputs),
            "Suggestion-style display and handlers must not change the current saved talent or input authority.");
    }

    private static async Task RunInitialCompletionRefreshAsync(IssuedPageUiContext ui, NativeRewardRuntime runtime,
        ControlledLinkedOwner owners, BuildPage root, Window window, WorkspaceStoredDocument saved,
        IReadOnlyDictionary<string, string> files, CompletionReadProbe reader, CompletionServiceProbe service,
        ManualLoadoutServiceProbe purchases, string scenario, FinalizationThreadProbe? finalizationReader)
    {
        var coordinator = runtime.Coordinator;
        var timeout = TimeSpan.FromSeconds(30);
        var retryCashStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseRetryCash = new ManualResetEventSlim(false);
        bool retryCashArmed = false;
        var entry = coordinator.State;
        var entryOwner = owners.Capture();
        Require(coordinator.Account.IsLinked && entryOwner.IsValid && !entryOwner.Owner.IsLocalSingleUser
            && entry.DisplayOwnerContext == entryOwner && entry.Session.OwnerContext == entryOwner
            && entry.WorkspaceId == saved.Id && entry.Session.ActiveWorkspaceId == saved.Id
            && runtime.Shell.State.OwnerContext == entryOwner && runtime.Shell.State.ActiveWorkspaceId == saved.Id
            && coordinator.IsCreationCompletionRecoveryOwnerCurrent(entry),
            "stage=initial-refresh-entry; linked persistence owner and active runner must be current before appearance");
        var initialNavigation = root.Navigation.NavigationStack.ToArray();
        var open = CompletionPageControl<Button>(root, "creation-completion-open");
        Require(open.IsEnabled, "stage=initial-refresh-entry; unfinished Priority entry-disabled");
        await ClickCompletionControlAsync(ui, open);
        Require(root.Navigation.NavigationStack.Last() is CreationCompletionPage,
            "stage=initial-refresh-entry; real completion page-missing");
        var page = (CreationCompletionPage)root.Navigation.NavigationStack.Last();
        IssuedPageLifecycle(root, "OnDisappearing");
        await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
        using var alerts = new IssuedPageAlerts(page, window);
        var original = coordinator.State;
        var originalOwner = owners.Capture();
        var expectedOwner = originalOwner;
        long appearanceGeneration = 0;
        int refreshChanges = 0;
        EventHandler changed = (_, _) => Interlocked.Increment(ref refreshChanges);
        try
        {
            var setup = new
            {
                Unfinished = original.Profile?.Created == false,
                Priority = original.CreationWizard?.BuildMethod == CharacterCreationBuildMethods.Priority,
                WorkspaceMatches = original.WorkspaceId == saved.Id,
                ActiveWorkspaceMatches = original.Session.ActiveWorkspaceId == saved.Id,
                DisplayOwnerMatches = original.DisplayOwnerContext == originalOwner,
                SessionOwnerMatches = original.Session.OwnerContext == originalOwner,
                RecoveryOwnerCurrent = coordinator.IsCreationCompletionRecoveryOwnerCurrent(original),
                ContentRevisionMatches = original.ContentRevision == saved.ContentRevision,
                SavedRevisionMatches = original.SavedRevision == saved.SavedRevision,
                DisplayUntouched = PageField<CharacterOverviewState?>("_display") is null,
                LoadUntouched = page.LoadObservations.Count == 0,
                NavigationAppearanceStarted = IssuedPageField<long>(page, "_appearanceGeneration") > 0,
                Visible = PageField<bool>("_visible"),
                Busy = PageField<bool>("_busy")
            };
            string setupTrace = JsonSerializer.Serialize(setup);
            Console.WriteLine("TRACE " + scenario + "; stage=initial-refresh-setup; checks=" + setupTrace);
            Require(setup.Unfinished && setup.Priority && setup.WorkspaceMatches && setup.ActiveWorkspaceMatches
                && setup.DisplayOwnerMatches && setup.SessionOwnerMatches && setup.RecoveryOwnerCurrent
                && setup.ContentRevisionMatches && setup.SavedRevisionMatches,
                "stage=initial-refresh-setup; real unfinished Priority authority mismatch; checks=" + setupTrace);

            // PushAsync may already have delivered a real appearance. Join it above,
            // then pair its departure before controlling the next appearance's first read.
            // Never reset page fields or pretend that the navigation load did not happen.
            if (setup.NavigationAppearanceStarted)
            {
                Require(!setup.DisplayUntouched && !setup.LoadUntouched && setup.Visible && !setup.Busy
                    && IssuedPageField<int>(page, "_subscribed") != 0,
                    "stage=initial-refresh-setup; navigation appearance did not settle; checks=" + setupTrace);
                IssuedPageLifecycle(page, "OnDisappearing");
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                Require(!PageField<bool>("_visible") && IssuedPageField<int>(page, "_subscribed") == 0,
                    "stage=initial-refresh-setup; navigation appearance did not depart");
            }
            else
            {
                Require(setup.DisplayUntouched && setup.LoadUntouched && !setup.Visible && !setup.Busy,
                    "stage=initial-refresh-setup; unappeared page was not untouched; checks=" + setupTrace);
            }

            // Retain real issued inputs/proposal without Review, Apply or purchases.
            var loaded = await coordinator.LoadCreationCompletionInputsAsync().WaitAsync(timeout);
            string inputsTrace = JsonSerializer.Serialize(new { loaded.Outcome, loaded.Blockers });
            Console.WriteLine("TRACE " + scenario + "; stage=initial-refresh-inputs; checks=" + inputsTrace);
            Require(loaded is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: not null },
                "stage=initial-refresh-setup; real original inputs unavailable; checks=" + inputsTrace);
            var originalInputs = loaded.Value!;
            var built = await coordinator.BuildCreationCompletionProposalAsync(originalInputs,
                CompletionIntent(originalOwner, originalInputs)).WaitAsync(timeout);
            var authority = new
            {
                built.Outcome,
                built.Blockers,
                DisplayCurrent = coordinator.IsCreationFinalizationDisplayCurrent(original),
                InputsCurrent = coordinator.IsCreationCompletionInputsCurrent(originalInputs),
                ProposalPresent = built.Value is not null,
                ProposalCurrent = built.Value is { } proposal && coordinator.IsCreationCompletionProposalCurrent(proposal),
                CanReview = built.Value?.CanReview,
                ProfileReferenceChanged = !ReferenceEquals(original.Profile, coordinator.State.Profile)
            };
            string authorityTrace = JsonSerializer.Serialize(authority);
            Console.WriteLine("TRACE " + scenario + "; stage=initial-refresh-authority; checks=" + authorityTrace);
            // CompletionIntent authorizes no additional purchases. Core may still
            // require choices; this read-recovery test needs issued/current proposal
            // authority, not a successful plan or permission to Review/Apply.
            Require(authority.ProposalPresent && authority.DisplayCurrent && authority.InputsCurrent && authority.ProposalCurrent,
                "stage=initial-refresh-setup; original authority was not genuinely issued/current; checks=" + authorityTrace);
            var originalProposal = built.Value!;
            int originalReads = reader.Calls;
            AssertCompletionFilesUnchanged(runtime, files);

            var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_workspaceActivationGate",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(coordinator)!;
            Require(await gate.WaitAsync(timeout), "stage=initial-refresh-gate; acquisition timed out");
            Task? appearance = null;
            Task? hydration = null;
            coordinator.Changed += changed;
            try
            {
                var previousRead = page.LoadObservations;
                appearance = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                appearanceGeneration = IssuedPageField<long>(page, "_appearanceGeneration");
                // Custody may suspend before the new appearance reaches its input read.
                // Yield the UI pump until that actual read checkpoint, with no delay assumption.
                using (var readCheckpointTimeout = new CancellationTokenSource(timeout))
                {
                    while (!appearance.IsCompleted && (ReferenceEquals(page.LoadObservations, previousRead)
                        || page.LoadObservations.Count == 0))
                    {
                        readCheckpointTimeout.Token.ThrowIfCancellationRequested();
                        await Task.Yield();
                    }
                }
                Require(!appearance.IsCompleted && reader.Calls == originalReads
                    && ReferenceEquals(PageField<CharacterOverviewState?>("_display"), original)
                    && PageField<CharacterCreationCompletionReviewInputs?>("_inputs") is null
                    && PageField<bool>("_busy") && PageField<bool>("_visible")
                    && page.LoadObservations.Count == 1
                    && page.LoadObservations[0] is { Stage: "completion-inputs", Outcome: null,
                        AppearanceCurrent: true, DisplayCurrent: true, InputsCurrent: null },
                    "stage=initial-refresh-gate; initial display/read did not wait at the real activation gate");

                // Hydration calls the real Shell/Presenter directly, not the coordinator's
                // gated activation API. Their StateChanged events publish the replacement.
                var staleProgress = CaptureCompletionProgress(page);
                var staleBar = CompletionPageControl<ProgressBar>(page, "creation-completion-stage-progress");
                var staleStatus = CompletionPageControl<Label>(page, "creation-completion-read-status");
                string staleText = staleStatus.Text;
                hydration = HydrateFinalizationOwnerAsync(runtime, owners, saved, contentFreeFailure: true);
                await hydration.WaitAsync(timeout);
                RequireSameSavedAuthority();
                Console.WriteLine("TRACE " + scenario + "; stage=initial-refresh-hydration; checks="
                    + JsonSerializer.Serialize(new
                    {
                        ProfileReferenceChanged = !ReferenceEquals(original.Profile, coordinator.State.Profile),
                        DisplayCurrent = coordinator.IsCreationFinalizationDisplayCurrent(original),
                        InputsCurrent = coordinator.IsCreationCompletionInputsCurrent(originalInputs),
                        ProposalCurrent = coordinator.IsCreationCompletionProposalCurrent(originalProposal)
                    }));
                Require(Volatile.Read(ref refreshChanges) > 0 && !appearance.IsCompleted
                    && reader.Calls == originalReads
                    && !ReferenceEquals(original.Profile, coordinator.State.Profile)
                    && !coordinator.IsCreationFinalizationDisplayCurrent(original)
                    && !coordinator.IsCreationCompletionInputsCurrent(originalInputs)
                    && !coordinator.IsCreationCompletionProposalCurrent(originalProposal),
                    "stage=initial-refresh-hydration; real refresh failed to retire original display/authority while read waited");
                AssertCompletionFilesUnchanged(runtime, files);
                if (scenario == InitialCompletionOwnerAbaScenario)
                {
                    owners.Set(ContactsOwnerB);
                    owners.Set(originalOwner.Owner);
                    expectedOwner = owners.Capture();
                    Require(expectedOwner.Owner == originalOwner.Owner && expectedOwner != originalOwner,
                        "stage=initial-refresh-aba; real owner transition did not advance its stamp");
                    Require(!coordinator.IsCreationCompletionRecoveryOwnerCurrent(original),
                        "stage=initial-refresh-aba; persistence accepted the retired owner stamp before hydration");
                    hydration = HydrateFinalizationOwnerAsync(runtime, owners, saved, contentFreeFailure: true);
                    await hydration.WaitAsync(timeout);
                    RequireSameSavedAuthority();
                }
                else if (scenario == InitialCompletionDepartureScenario)
                    IssuedPageLifecycle(page, "OnDisappearing");
                else if (scenario == InitialCompletionCancelScenario)
                {
                    var cancel = CompletionPageControl<Button>(page, "creation-completion-cancel");
                    Require(cancel.IsEnabled && !appearance.IsCompleted && reader.Calls == originalReads,
                        "stage=initial-refresh-cancel; Cancel must enter while the initial input read is gated");
                    // Keep the pending appearance as the UI completion owner. Its operation
                    // count joins both actual callbacks, including any navigation appearance.
                    int starts = ui.AsyncVoidStarts;
                    ((IButtonController)cancel).SendClicked();
                    Require(ui.AsyncVoidStarts > starts,
                        "stage=initial-refresh-cancel; actual async-void Cancel handler did not start");
                }
                else if (scenario == InitialCompletionRetryBoundScenario)
                {
                    retryCashArmed = true;
                    finalizationReader!.AfterLoad = () =>
                    {
                        // Pause the real retried preparation before inputs are published.
                        // Disarm first so hydration's own reads are never gated here.
                        finalizationReader.AfterLoad = null;
                        retryCashStarted.TrySetResult(true);
                        Require(releaseRetryCash.Wait(timeout), "stage=initial-refresh-bound; cash gate timed out");
                    };
                }
                await DispatchCompletionProgressAsync(ui, staleProgress, new(CompletionAnalysisStage.StartingCash, 2, 3));
                Require(staleBar.Progress == 0 && staleStatus.Text == staleText,
                    "A delayed callback survived display hydration, owner ABA, cancellation or departure.");
            }
            finally
            {
                gate.Release();
                try
                {
                    if (retryCashArmed)
                    {
                        try
                        {
                            await retryCashStarted.Task.WaitAsync(timeout);
                            var retryDisplay = coordinator.State;
                            Require(reader.Calls == originalReads + 1
                                && ReferenceEquals(PageField<CharacterOverviewState?>("_display")?.Profile, retryDisplay.Profile)
                                && PageField<CharacterCreationCompletionReviewInputs?>("_inputs") is null,
                                "stage=initial-refresh-bound; fresh retry did not reach pre-publication cash read");
                            hydration = HydrateFinalizationOwnerAsync(runtime, owners, saved, contentFreeFailure: true);
                            await hydration.WaitAsync(timeout);
                            RequireSameSavedAuthority();
                            Require(!ReferenceEquals(retryDisplay.Profile, coordinator.State.Profile)
                                && !coordinator.IsCreationFinalizationDisplayCurrent(retryDisplay),
                                "stage=initial-refresh-bound; second real hydration did not retire retry display");
                        }
                        finally
                        {
                            finalizationReader!.AfterLoad = null;
                            releaseRetryCash.Set();
                        }
                    }
                    if (appearance is not null) await JoinIssuedPageAsync(appearance);
                    if (hydration is not null) await hydration.WaitAsync(timeout);
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                }
                finally
                {
                    Console.WriteLine("TRACE " + scenario + "; native-load="
                        + JsonSerializer.Serialize(page.LoadObservations));
                }
            }

            string trace = JsonSerializer.Serialize(page.LoadObservations);
            RequireSameSavedAuthority();
            AssertCompletionFilesUnchanged(runtime, files);
            RequireNoMutations();
            Require(!coordinator.IsCreationFinalizationDisplayCurrent(original)
                && !coordinator.IsCreationCompletionInputsCurrent(originalInputs)
                && !coordinator.IsCreationCompletionProposalCurrent(originalProposal),
                "stage=initial-refresh-stale; original authority became current again");
            var staleBuild = await coordinator.BuildCreationCompletionProposalAsync(originalInputs,
                originalProposal.Intent).WaitAsync(timeout);
            var staleCash = await coordinator.LoadCreationCompletionStartingCashAsync(originalProposal).WaitAsync(timeout);
            Require(staleBuild.Value is null && staleBuild.Outcome != CharacterCreationFoundationOutcomes.Success
                && staleCash.Value is null && staleCash.Outcome != CharacterCreationFoundationOutcomes.Success
                && coordinator.LoadCreationFinalization(original).Value is null,
                "stage=initial-refresh-stale; original issued actions borrowed replacement display authority");
            AssertCompletionFilesUnchanged(runtime, files);
            RequireNoMutations();
            Require(owners.ActiveLeases == 0 && alerts.Titles.Count == 0,
                "stage=initial-refresh-read-only; leaked owner lease or hidden callback error");
            Console.WriteLine("TRACE " + scenario
                + "; stage=initial-refresh-checks; saved-revisions-unchanged=true; files-unchanged=true"
                + "; original-authority-retired=true; stale-actions-rejected=true"
                + "; review-apply-purchase-free=true; leases-clear=true; alerts-clear=true");

            var inputs = PageField<CharacterCreationCompletionReviewInputs?>("_inputs");
            var display = PageField<CharacterOverviewState?>("_display");
            var visible = MinimalVisible(page).ToArray();
            if (scenario != InitialCompletionRefreshScenario)
            {
                int expectedRetries = scenario == InitialCompletionRetryBoundScenario ? 1 : 0;
                Require(inputs is null && reader.Calls == originalReads + expectedRetries
                    && page.LoadObservations.Count(row => row.Stage == "completion-inputs-retry" && row.Outcome is null) == expectedRetries
                    && page.LoadObservations.All(row => row.Stage != "choices-ready")
                    && !visible.Any(x => x.AutomationId is "creation-completion-archetype"
                        or "creation-completion-preview" or "creation-completion-ai-request"),
                    "stage=initial-refresh-refused; invalidated appearance/authority published inputs or exceeded retry bound; native-load=" + trace);
                if (scenario == InitialCompletionDepartureScenario)
                    Require(!PageField<bool>("_visible")
                        && IssuedPageField<long>(page, "_appearanceGeneration") != appearanceGeneration,
                        "stage=initial-refresh-departure; departed appearance remained current");
                if (scenario == InitialCompletionCancelScenario)
                    Require(root.Navigation.NavigationStack.Count == initialNavigation.Length
                        && root.Navigation.NavigationStack.Zip(initialNavigation).All(pair => ReferenceEquals(pair.First, pair.Second))
                        && ReferenceEquals(Shell.Current?.CurrentPage, root)
                        && !root.Navigation.NavigationStack.Any(entry => ReferenceEquals(entry, page)),
                        "stage=initial-refresh-cancel; actual cancel did not leave the completion page");
                if (scenario == InitialCompletionOwnerAbaScenario)
                {
                    // Linked, empty custody reaches AddCancel, not the separate unlinked/history Return.
                    Require(ReferenceEquals(display, original) && !coordinator.CanReturnFromCreationCompletion(original)
                        && coordinator.Account.IsLinked
                        && coordinator.ReadColdCompletionCustodyState() == RunnerSessionCoordinator.CompletionColdCustodyState.Empty
                        && !PageField<bool>("_localHistoryUnavailable") && !PageField<bool>("_applyStarted")
                        && PageField<bool>("_visible") && !PageField<bool>("_busy")
                        && IssuedPageField<long>(page, "_appearanceGeneration") == appearanceGeneration
                        && ReferenceEquals(root.Navigation.NavigationStack.Last(), page)
                        && ReferenceEquals(Shell.Current?.CurrentPage, page),
                        "stage=initial-refresh-return; actual top page did not retain the retired owner for AddCancel Return");
                    var returnNavigation = root.Navigation.NavigationStack.ToArray();
                    var returnFiles = ReadReturnFiles();
                    long recoveryReads = page.Suggestions.ReadVersion;
                    var staleReturn = CompletionPageControl<Button>(page, "creation-completion-return");
                    Require(staleReturn.IsEnabled
                        && staleReturn.Text == CreationCompletionPage.Copy("Quality.ReturnToCreation", "Return to manual Creation"),
                        "stage=initial-refresh-return; navigation-only Return was not enabled");
                    RequireReturnUnchanged();

                    IssuedPageLifecycle(page, "Refresh");
                    var currentReturn = CompletionPageControl<Button>(page, "creation-completion-return");
                    Require(currentReturn.IsEnabled && !ReferenceEquals(currentReturn, staleReturn)
                        && !MinimalVisible(page).Contains(staleReturn),
                        "stage=initial-refresh-return; refresh did not detach the retained Return control");
                    await ClickCompletionControlAsync(ui, staleReturn);
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                    Require(root.Navigation.NavigationStack.SequenceEqual(returnNavigation)
                        && ReferenceEquals(Shell.Current?.CurrentPage, page)
                        && ReferenceEquals(CompletionPageControl<Button>(page, "creation-completion-return"), currentReturn),
                        "stage=initial-refresh-return; detached Return navigated or replaced the current control");
                    RequireReturnUnchanged();

                    await ClickCompletionControlAsync(ui, currentReturn);
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                    Require(root.Navigation.NavigationStack.SequenceEqual(initialNavigation)
                        && ReferenceEquals(Shell.Current?.CurrentPage, root)
                        && !root.Navigation.NavigationStack.Any(entry => ReferenceEquals(entry, page)),
                        "stage=initial-refresh-return; current navigation-only Return failed to pop after owner ABA");
                    RequireReturnUnchanged();

                    Dictionary<string, byte[]> ReadReturnFiles() => Directory.EnumerateFiles(runtime.StateDirectory,
                            "*", SearchOption.AllDirectories)
                        .Where(path => path != Path.Combine(runtime.StateDirectory, "workspaces", runtime.Id.Value + ".json.lock"))
                        .ToDictionary(path => path, File.ReadAllBytes, StringComparer.Ordinal);

                    void RequireReturnUnchanged()
                    {
                        RequireSameSavedAuthority();
                        AssertCompletionFilesUnchanged(runtime, files);
                        RequireNoMutations();
                        // Include private custody, which the ordinary workspace snapshot excludes.
                        var currentFiles = ReadReturnFiles();
                        Require(currentFiles.Count == returnFiles.Count && returnFiles.All(pair =>
                                currentFiles.TryGetValue(pair.Key, out var bytes) && bytes.SequenceEqual(pair.Value)),
                            "stage=initial-refresh-return; Return changed workspace or private custody files");
                        Require(service.DraftReviewCalls == 0 && service.DraftApplyCalls == 0
                            && reader.Calls == originalReads && page.Suggestions.ReadVersion == recoveryReads
                            && ReferenceEquals(PageField<CharacterOverviewState?>("_display"), original)
                            && !coordinator.CanReturnFromCreationCompletion(original)
                            && PageField<CharacterCreationCompletionReviewInputs?>("_inputs") is null
                            && PageField<CompletionAssistantProposal?>("_proposal") is null
                            && PageField<CharacterCreationCompletionDraftReview?>("_draftReview") is null
                            && page.Suggestions.Pending?.Attempt is null && page.PreviewObservations.Count == 0
                            && !PageField<bool>("_discarding") && !PageField<bool>("_applyStarted")
                            && page.Suggestions.Pending is null && !PageField<bool>("_confirming")
                            && !MinimalVisible(page).Any(control => control.AutomationId is "creation-completion-cancel"
                                or "creation-completion-ai-request" or "creation-completion-preview" or "creation-completion-archetype")
                            && owners.ActiveLeases == 0 && alerts.Titles.Count == 0,
                            "stage=initial-refresh-return; Return exposed or entered discard, Apply, request or a fresh input/custody read");
                    }
                }
                ui.AssertHealthy();
                Console.WriteLine("PASS actual Core/MAUI completion page: " + scenario);
                return;
            }
            Require(reader.Calls == originalReads + 1
                && page.LoadObservations.Count(row => row.Stage == "completion-inputs" && row.Outcome is null) == 1
                && page.LoadObservations.Count(row => row.Stage == "completion-inputs-retry" && row.Outcome is null) == 1,
                "stage=initial-refresh-bound; expected one rejected initial attempt and exactly one fresh read; native-load=" + trace);
            var archetype = visible.OfType<Picker>().SingleOrDefault(x => x.AutomationId == "creation-completion-archetype");
            string genericFailure = CreationFlowStrings.FinalizationBlocker("completion-ui-load-failed");
            if (genericFailure == "completion-ui-load-failed")
                genericFailure = CreationCompletionPage.Copy("Blocked",
                    "The app could not verify the information needed for suggestions. You can continue editing manually.");
            Require(inputs is not null && coordinator.IsCreationCompletionInputsCurrent(inputs)
                && display is not null && !ReferenceEquals(display.Profile, original.Profile)
                && coordinator.IsCreationFinalizationDisplayCurrent(display)
                && PageField<bool>("_visible") && !PageField<bool>("_busy")
                && IssuedPageField<long>(page, "_appearanceGeneration") == appearanceGeneration
                && ReferenceEquals(root.Navigation.NavigationStack.Last(), page)
                && archetype is { IsEnabled: true, SelectedIndex: >= 0 } && archetype.ItemsSource.Count > 1
                && !visible.OfType<Label>().Any(label => label.Text == genericFailure)
                && !visible.Any(x => x.AutomationId is "creation-completion-read-busy" or "creation-completion-read-progress")
                && page.LoadObservations.LastOrDefault() is { Stage: "choices-ready", AppearanceCurrent: true,
                    DisplayCurrent: true, InputsCurrent: true },
                "stage=initial-refresh-choices; same appearance did not recover fresh inputs/selectable choices; native-load=" + trace);
            AssertHostedRequestAdmission();

            string nextArchetype = PageField<string>("_archetypeId") == CompletionAssistantRules.GeneralSurvivor
                ? CompletionAssistantRules.StreetSamurai : CompletionAssistantRules.GeneralSurvivor;
            string nextLabel = (string)typeof(CreationCompletionPage)
                .GetMethod("ArchetypeLabel", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [nextArchetype])!;
            int nextIndex = archetype!.ItemsSource.Cast<string>().ToList().IndexOf(nextLabel);
            Require(nextIndex >= 0 && nextIndex != archetype.SelectedIndex
                && CompletionRecommendationBuilder.GetRecommendationPack(nextArchetype) is not null,
                "stage=initial-refresh-choices; recovered picker has no different supported suggestion choice");
            long version = PageField<long>("_inputVersion");
            archetype.SelectedIndex = nextIndex;
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            var selected = CompletionPageControl<Picker>(page, "creation-completion-archetype");
            Require(PageField<long>("_inputVersion") > version
                && PageField<string>("_archetypeId") == nextArchetype
                && selected is { IsEnabled: true, SelectedIndex: >= 0 } && selected.SelectedItem is string actual && actual == nextLabel
                && coordinator.IsCreationCompletionInputsCurrent(inputs!) && reader.Calls == originalReads + 1,
                "stage=initial-refresh-choices; recovered picker did not retain an enabled supported selection without replaying inputs");
            AssertHostedRequestAdmission();
            RequireSameSavedAuthority();
            AssertCompletionFilesUnchanged(runtime, files);
            RequireNoMutations();
            Require(owners.ActiveLeases == 0 && alerts.Titles.Count == 0,
                "stage=initial-refresh-cleanup; leaked owner lease or hidden callback error");
            ui.AssertHealthy();
            Console.WriteLine("PASS actual Core/MAUI completion page: " + scenario);
        }
        finally
        {
            coordinator.Changed -= changed;
            IssuedPageLifecycle(page, "OnDisappearing");
        }

        T PageField<T>(string name) => (T)typeof(CreationCompletionPage)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;

        void AssertHostedRequestAdmission()
        {
            bool admitted = (bool)typeof(CreationCompletionPage)
                .GetMethod("CanStartHostedRequest", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null)!;
            var request = MinimalVisible(page).OfType<Button>()
                .SingleOrDefault(control => control.AutomationId == "creation-completion-ai-request");
            Require(admitted ? request is { IsEnabled: true } : request is null,
                "stage=initial-refresh-request; actual request control did not match production admission; admitted=" + admitted);
            Console.WriteLine("TRACE " + scenario + "; stage=initial-refresh-request; checks="
                + JsonSerializer.Serialize(new { Admitted = admitted, Visible = request is not null, Enabled = request?.IsEnabled }));
        }

        void RequireSameSavedAuthority()
        {
            var current = coordinator.State;
            Require(owners.Capture() == expectedOwner && current.DisplayOwnerContext == expectedOwner
                && current.Session.OwnerContext == expectedOwner
                && runtime.Shell.State.OwnerContext == expectedOwner
                && coordinator.IsCreationCompletionRecoveryOwnerCurrent(current)
                && current.WorkspaceId == original.WorkspaceId && current.Session.ActiveWorkspaceId == saved.Id
                && current.ContentRevision == original.ContentRevision && current.SavedRevision == original.SavedRevision
                && current.ActiveTabId == original.ActiveTabId && current.ActiveActionId == original.ActiveActionId
                && current.ActiveSectionId == original.ActiveSectionId
                && current.Profile?.Created == false && current.Error is null && !current.IsBusy && current.ConflictState is null,
                "stage=initial-refresh-invariants; hydration changed owner/workspace/revisions/selection or failed to settle");
        }

        void RequireNoMutations() => Require(service.ReviewCalls == 0 && service.ApplyCalls == 0
            && purchases.ConfirmCalls == 0 && PageField<CharacterCreationCompletionApplyReview?>("_review") is null
            && !MinimalVisible(page).Any(x => x.AutomationId is "creation-completion-review" or "creation-completion-apply"),
            "stage=initial-refresh-read-only; Review/Apply/purchase authority was invoked or exposed");
    }

    private static async Task RunExactPartialManualCompletionAsync(IssuedPageUiContext ui, NativeRewardRuntime runtime,
        ControlledLinkedOwner owners, BuildPage root, Window window, WorkspaceStoredDocument saved,
        IReadOnlyDictionary<string, string> files, CompletionServiceProbe service,
        string scenario = ExactPartialManualScenario)
    {
        var coordinator = runtime.Coordinator;
        var open = ExactPartialManualControl<Button>(root, "creation-completion-open", "finish-entry");
        Require(open.IsEnabled, "stage=finish-entry; entry-disabled");
        await ClickCompletionControlAsync(ui, open);
        Require(root.Navigation.NavigationStack.Last() is CreationCompletionPage, "stage=finish-entry; page-missing");
        var page = (CreationCompletionPage)root.Navigation.NavigationStack.Last();
        IssuedPageLifecycle(root, "OnDisappearing");
        using var alerts = new IssuedPageAlerts(page, window);
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        // Even a failed pre-choice read must leave the exact saved checkpoint alone.
        AssertCompletionFilesUnchanged(runtime, files);
        string trace = JsonSerializer.Serialize(page.LoadObservations);
        if (scenario == CapturedPartialManualScenario)
            Console.WriteLine("TRACE " + scenario + "; stage=finish-pre-choice; native-load=" + trace);
        var inputs = (CharacterCreationCompletionReviewInputs?)typeof(CreationCompletionPage)
            .GetField("_inputs", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)
            ?? throw new InvalidOperationException("stage=finish-pre-choice; inputs-missing; native-load=" + trace);
        Require(coordinator.IsCreationCompletionInputsCurrent(inputs)
            && page.LoadObservations.Any(row => row.Stage == "completion-inputs" && row.Outcome == CharacterCreationFoundationOutcomes.Success)
            && page.LoadObservations.Any(row => row.Stage == "archetype" && row.Outcome is not null)
            && page.LoadObservations.Any(row => row.Stage == "finalization-cash" && row.Outcome is not null)
            && page.LoadObservations.LastOrDefault() is { Stage: "choices-ready", DisplayCurrent: true, InputsCurrent: true }
            && page.LoadObservations.All(row => row.ExceptionType is null),
            "stage=finish-pre-choice; native-load=" + trace);
        var manual = saved.Document.AuxiliaryState.CharacterCreationLoadoutDraft!;
        var receipt = saved.Document.AuxiliaryState.CharacterCreationLoadoutReceipts!.Single();
        Require(inputs.Skills.Attributes.PendingDraft is null && inputs.Skills.Allocations.Count == 0
            && inputs.Skills.GroupAllocations.Count == 0 && inputs.Loadout is { } loadout
            && loadout.Binding.ContentRevision == 4 && loadout.Binding.SavedRevision == 4
            && JsonSerializer.Serialize(loadout.PendingDraft) == JsonSerializer.Serialize(manual)
            && loadout.Receipts?.Count == 1 && JsonSerializer.Serialize(loadout.Receipts.Single()) == JsonSerializer.Serialize(receipt),
            "stage=finish-inputs; exact-partial-manual-authority-not-retained; native-load=" + trace);
        string inputsDigest = CharacterCreationCompletionReviewRules.ComputeInputsDigest(inputs);
        AssertCompletionHasNoAllocationSettings(page);
        Require(!MinimalVisible(page).Any(row => row.AutomationId is "creation-completion-review" or "creation-completion-apply"),
            "stage=finish-choices; unpreviewed-mutation-controls");
        var archetype = ExactPartialManualControl<Picker>(page, "creation-completion-archetype", "finish-choices");
        archetype.SelectedIndex = archetype.ItemsSource.Cast<string>().ToList()
            .IndexOf(CreationCompletionPage.Copy("Archetype.General", "General survivor"));
        Require(archetype.SelectedIndex >= 0, "stage=finish-choices; general-archetype-missing");
        var language = ExactPartialManualControl<Picker>(page, "creation-completion-native-language", "finish-choices");
        Require(language.ItemsSource.Count > 0, "stage=finish-choices; native-language-authority-missing");
        language.SelectedIndex = 0;
        var preview = ExactPartialManualControl<Button>(page, "creation-completion-preview", "proposal-preview");
        Require(preview.IsEnabled, "stage=proposal-preview; preview-disabled; native-load=" + trace);
        await ClickCompletionControlAsync(ui, preview);
        AssertCompletionFilesUnchanged(runtime, files);
        var builtProposal = (CompletionAssistantProposal?)typeof(CreationCompletionPage)
            .GetField("_proposal", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);
        var blockers = (IReadOnlyList<string>)typeof(CreationCompletionPage)
            .GetField("_blockers", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
        Require(builtProposal?.Evaluation.Value is not null,
            "stage=proposal-preview; outcome=" + builtProposal?.Evaluation.Outcome + "; blockers=" + string.Join(",", blockers)
            + "; evaluation-blockers=" + string.Join(",", builtProposal?.Evaluation.Blockers ?? []) + "; native-load=" + trace);
        var proposal = builtProposal!;
        Require(proposal.AllocationPolicy == CompletionAllocationPolicy.MissingOnly
            && proposal.Intent.Permissions.AttributeIds.Count == 0 && proposal.Intent.Permissions.SkillTargets.Count == 0
            && proposal.Intent.InputsSnapshotDigest == inputs.SnapshotDigest
            && CharacterCreationCompletionReviewRules.ComputeInputsDigest(inputs) == inputsDigest,
            "stage=proposal-preview; original-inputs-or-missing-only-policy-changed");
        AssertManualLoadoutProposal(inputs, proposal, manual);
        Require(proposal.Loadout!.Selections.Weapons.SequenceEqual(manual.Selections.Weapons)
            && proposal.Loadout.Selections.Armor.SequenceEqual(manual.Selections.Armor)
            && JsonSerializer.Serialize(proposal.Loadout.RetainedInstances) == JsonSerializer.Serialize(manual.Instances),
            "stage=proposal-preview; exact-manual-quantities-identities-or-instances-changed");
        // The actual Preview handler must also resolve proposed-home cash terms.
        // No roll, Review, Apply or invented cash authority is supplied by this case.
        var cashSources = (CharacterCreationStartingNuyenSource[])typeof(CreationCompletionPage)
            .GetField("_cashSources", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
        var cashDigest = (string?)typeof(CreationCompletionPage)
            .GetField("_cashDigest", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);
        Require(cashDigest is not null && cashSources.Count(row => row.AuthorityDigest == cashDigest) == 1
            && string.IsNullOrEmpty(ExactPartialManualControl<Entry>(page, "creation-completion-cash-roll", "proposal-cash").Text)
            && !ExactPartialManualControl<Button>(page, "creation-completion-review", "proposal-cash").IsEnabled
            && service.ReviewCalls == 0 && service.ApplyCalls == 0,
            "stage=proposal-cash; real-cash-authority-or-explicit-review-gate-missing; blockers=" + string.Join(",", blockers));
        AssertCompletionFilesUnchanged(runtime, files);
        AssertExactPartialManualCheckpoint(new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!, purchased: true);
        if (scenario == CapturedPartialManualScenario)
            Console.WriteLine("TRACE " + scenario + "; stage=cancel-before-click; native-preview="
                + JsonSerializer.Serialize(page.PreviewObservations));
        var cancelTimer = System.Diagnostics.Stopwatch.StartNew();
        long previousCancelElapsedMilliseconds = 0;
        TraceCancelPhase("cancel-before-click");
        await ClickCompletionControlAsync(ui, ExactPartialManualControl<Button>(page, "creation-completion-cancel", "cancel"));
        TraceCancelPhase("cancel-click-joined");
        await JoinIssuedPageAsync(ui.DrainDispatchedAsyncVoidAsync());
        TraceCancelPhase("cancel-navigation-drained");
        Require(root.Navigation.NavigationStack.Count == 1 && ReferenceEquals(Shell.Current?.CurrentPage, root)
            && coordinator.State.Profile?.Created == false && service.ReviewCalls == 0 && service.ApplyCalls == 0
            && owners.ActiveLeases == 0 && alerts.Titles.Count == 0,
            "stage=cancel; unexpected-navigation-mutation-lease-or-alert; checks=" + CancelChecks());
        AssertCompletionFilesUnchanged(runtime, files);
        IssuedPageLifecycle(page, "OnDisappearing");
        ui.AssertHealthy();
        if (scenario != CapturedPartialManualScenario)
            Console.WriteLine("PASS actual Core/MAUI completion page: " + scenario);

        string CancelChecks() => JsonSerializer.Serialize(new
        {
            SinglePage = root.Navigation.NavigationStack.Count == 1,
            RootCurrent = ReferenceEquals(Shell.Current?.CurrentPage, root),
            Unfinished = coordinator.State.Profile?.Created == false,
            NoReview = service.ReviewCalls == 0,
            NoApply = service.ApplyCalls == 0,
            LeasesClear = owners.ActiveLeases == 0,
            AlertsClear = alerts.Titles.Count == 0,
            NavigationCount = root.Navigation.NavigationStack.Count,
            service.ReviewCalls,
            service.ApplyCalls,
            owners.ActiveLeases,
            AlertCount = alerts.Titles.Count
        });

        void TraceCancelPhase(string stage)
        {
            if (scenario != CapturedPartialManualScenario) return;
            long elapsed = cancelTimer.ElapsedMilliseconds;
            Console.WriteLine("TRACE " + scenario + "; stage=" + stage
                + "; elapsed-ms=" + elapsed + "; phase-ms=" + (elapsed - previousCancelElapsedMilliseconds)
                + "; checks=" + CancelChecks());
            previousCancelElapsedMilliseconds = elapsed;
        }
    }

    private static void AssertBoundedKarmaProposal(CreationCompletionPage page, CompletionAssistantProposal proposal)
    {
        string diagnostics = OptionalKarmaDiagnostics(proposal.Request, proposal.Evaluation);
        // The recommendation may retain unspent special points. That is an
        // honest partial plan, not a failed final review or an unmet Karma goal.
        // Keep every other planner finding disqualifying in this fixture.
        Require(proposal.Evaluation.Value is { Review.Blockers.Count: 0 } plan
            && (proposal.Evaluation.Outcome == CharacterCreationFoundationOutcomes.Success
                    && proposal.Evaluation.Blockers.Count == 0 && plan.Blockers.Count == 0
                || proposal.Evaluation.Outcome == CharacterCreationFoundationOutcomes.Blocked
                    && proposal.Evaluation.Blockers.Count > 0
                    && proposal.Evaluation.Blockers.All(code =>
                        code == CharacterCreationAttributeCompletionBlockers.SpecialPointsUnallocated)
                    && plan.Blockers.SequenceEqual(proposal.Evaluation.Blockers)),
            "Bounded Karma suggestions must keep a legal whole review, with only unspent special points permitted. " + diagnostics);
        var attributes = proposal.Evaluation.Value!.Review.Skills!.Attributes.Attributes;
        Require(proposal.Request.Attributes.KarmaTargets?.All(goal => attributes.Single(row =>
                row.AttributeId == goal.AttributeId).UnaugmentedCurrent >= goal.TargetUnaugmentedRating) != false
            && CreationCompletionPage.OptionalAttributeKarmaShortfalls(proposal).Count == 0
            && !MinimalVisible(page).Any(element => element.AutomationId?.StartsWith(
                "creation-completion-optional-karma", StringComparison.Ordinal) == true),
            "Reached bounded Karma goals must not render an optional shortfall before or after review. " + diagnostics);
    }

    private static string OptionalKarmaDiagnostics(CharacterCreationCompletionPlanRequest request,
        CharacterCreationFoundationResult<CharacterCreationCompletionPlan> evaluated)
    {
        // Synthetic fixture only: report rule codes and numeric budgets/ratings,
        // never serialize the proposal, owner, bindings or runner document.
        var plan = evaluated.Value;
        var attributes = plan?.Review.Skills?.Attributes;
        var balances = plan?.Review.Balances;
        return "optional-karma=" + JsonSerializer.Serialize(new
        {
            evaluated.Outcome,
            RequestResultBlockers = evaluated.Blockers,
            PlanBlockers = plan?.Blockers,
            ReviewBlockers = plan?.Review.Blockers,
            AttributePlanBlockers = plan?.Attributes?.Blockers,
            AttributeReviewBlockers = attributes?.Blockers,
            SkillPlanBlockers = plan?.Skills?.Blockers,
            MagicPlanBlockers = plan?.Magic?.Blockers,
            PurchasePlanBlockers = plan?.Purchases?.Blockers,
            request.AllocateRemainingAttributeKarma,
            Karma = new
            {
                Retained = balances?.RemainingCreationKarma,
                Reserved = request.KarmaToReserve,
                MagicReserved = request.Magic.KarmaToReserve,
                request.Attributes.MaximumAdditionalKarmaSpend,
                Total = balances?.CreationKarmaTotal,
                AfterAttributesAndQualities = balances?.KarmaAfterAttributesAndQualities,
                SkillsCost = balances?.SkillsKarmaCost,
                PowerPointsCost = balances?.MysticAdeptPowerPointKarmaCost,
                ResourcesInvestment = balances?.ResourcesKarmaInvestment,
                ContactsCost = balances?.ContactsKarmaCost,
                Overspend = balances?.KarmaOverspend
            },
            NormalPointsRemaining = attributes?.NormalPointBudget.Remaining,
            SpecialPointsRemaining = attributes?.SpecialPointBudget.Remaining,
            request.Attributes.NormalPointsToReserve,
            request.Attributes.SpecialPointsToReserve,
            Targets = request.Attributes.KarmaTargets?.Select(goal => new
            {
                goal.AttributeId,
                Target = goal.TargetUnaugmentedRating,
                Actual = attributes?.Attributes.FirstOrDefault(row => row.AttributeId == goal.AttributeId)?.UnaugmentedCurrent,
                RetainedKarmaLevels = plan?.Selections.AttributeAllocations
                    .FirstOrDefault(row => row.AttributeId == goal.AttributeId)?.KarmaLevels
            }).ToArray()
        });
    }

    private static async Task AssertExplicitOptionalAttributeKarmaAsync(NativeRewardRuntime runtime,
        ControlledLinkedOwner owners, IssuedPageUiContext ui, CharacterCreationCompletionReviewInputs inputs,
        CompletionAssistantProposal issuedProposal)
    {
        // Exercise partial-plan disclosure with explicit goals independently of
        // the issued recommendation. Keep the existing saved-quality selection;
        // the assertions below must establish legality and an actual shortfall.
        var request = issuedProposal.Request with
        {
            QualityOptionIds = inputs.Lifestyles.Qualities.SelectedOptionIds,
            AllocateRemainingAttributeKarma = true,
            Attributes = issuedProposal.Request.Attributes with
            {
                KarmaTargets = [new("BOD", 5), new("REA", 5)],
                MaximumAdditionalKarmaSpend = int.MaxValue
            }
        };
        var evaluated = await Task.Run(() => CharacterCreationCompletionPlanner.Plan(inputs, request));
        string diagnostics = OptionalKarmaDiagnostics(request, evaluated);
        Require(evaluated.Value is not null,
            "SETUP: explicit optional goals need a real Core plan. " + diagnostics);
        var proposal = issuedProposal with { Request = request, Evaluation = evaluated, ProposalDigest = string.Empty };
        proposal = proposal with { ProposalDigest = CompletionAssistantRules.ComputeProposalDigest(proposal) };

        var actual = runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationCompletionService>();
        var reviewRequest = new CharacterCreationCompletionReviewRequest(inputs.SnapshotDigest, evaluated.Value!.Selections);
        var cash = await Task.Run(() => actual.LoadStartingCash(owners.Capture(), runtime.Id, reviewRequest));
        Require(cash is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: not null, Blockers.Count: 0 },
            "SETUP: the partial plan must resolve its own real starting-cash authority. cashOutcome=" + cash.Outcome
            + "; cashRequestBlockers=[" + string.Join(",", cash.Blockers) + "]; " + diagnostics);
        var reviewed = await Task.Run(() => actual.Review(owners.Capture(), runtime.Id, reviewRequest,
            new(cash.Value!.AuthorityDigest, cash.Value.Dice * 3)));
        Require(reviewed is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: not null, Blockers.Count: 0 },
            "Unmet optional goals must retain selections accepted by the actual owner-bound final review. reviewOutcome="
            + reviewed.Outcome + "; ownerReviewBlockers=[" + string.Join(",", reviewed.Blockers) + "]; " + diagnostics);

        CultureInfo previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            foreach (string locale in new[] { "en-GB", "de-AT" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
                // Exercise the native disclosure renderer without forging the
                // coordinator's issued-proposal admission or replacing its live
                // page. The original preview continues through Review and Apply.
                var disclosure = new CreationCompletionPage(runtime.Coordinator);
                typeof(CreationCompletionPage).GetField("_proposal", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(disclosure, proposal);
                typeof(CreationCompletionPage).GetMethod("RenderOptionalAttributeKarmaGoals",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(disclosure, null);
                AssertOptionalAttributeKarmaDisclosure(disclosure, proposal);
                if (locale == "en-GB")
                    await AssertOptionalAttributeKarmaRejectionsAsync(disclosure, runtime, owners, ui, inputs, proposal, cash.Value!);
            }
        }
        finally { CultureInfo.CurrentUICulture = previousCulture; }
    }

    private static void AssertOptionalAttributeKarmaDisclosure(CreationCompletionPage page, CompletionAssistantProposal proposal)
    {
        string diagnostics = OptionalKarmaDiagnostics(proposal.Request, proposal.Evaluation);
        var plan = proposal.Evaluation.Value!;
        Require(proposal.Request.AllocateRemainingAttributeKarma
            && proposal.Evaluation.Outcome == CharacterCreationFoundationOutcomes.Blocked
            && plan.Review.Blockers.Count == 0
            && plan.Blockers.Contains(CharacterCreationAttributeCompletionBlockers.KarmaTargetsUnfulfilled),
            "SETUP: this scenario needs an actual blocked plan with a legal complete review and unmet Karma goals. " + diagnostics);
        var expected = proposal.Request.Attributes.KarmaTargets!
            .Select(goal => (Goal: goal, Actual: plan.Review.Skills!.Attributes.Attributes
                .Single(row => row.AttributeId == goal.AttributeId).UnaugmentedCurrent))
            .Where(row => row.Actual < row.Goal.TargetUnaugmentedRating).ToArray();
        Require(expected.Length > 0 && plan.Selections.AttributeAllocations.Any(row => row.KarmaLevels > 0),
            "SETUP: the real proposal must retain an affordable Karma increase and leave optional goals unmet. " + diagnostics);
        Require(!CreationCompletionPage.RequiredProposalBlockers(proposal, plan.Blockers)
                .Contains(CharacterCreationAttributeCompletionBlockers.KarmaTargetsUnfulfilled),
            "A legal optional-goal shortfall still produces generic failure copy.");
        var rows = MinimalVisible(page).OfType<Label>().Where(label => label.AutomationId?.StartsWith(
            "creation-completion-optional-karma-", StringComparison.Ordinal) == true).ToArray();
        Require(rows.Length == expected.Length, "Disclosure included met goals or omitted an actual optional shortfall.");
        foreach (var row in expected)
        {
            string text = CreationFlowStrings.Format("Completion.OptionalKarmaRating", "missing",
                CreationAllocationStrings.AttributeName(row.Goal.AttributeId), row.Actual, row.Goal.TargetUnaugmentedRating);
            Require(CompletionPageControl<Label>(page, "creation-completion-optional-karma-" + row.Goal.AttributeId).Text == text,
                "The page must show the accepted complete review's proposed rating and the actual requested goal.");
        }
        Require(CompletionPageControl<Label>(page, "creation-completion-optional-karma").Text
                == CreationCompletionPage.Copy("OptionalKarmaFunding", "missing"),
            "The funded baseline must explain preserved choices/reserves without claiming the missing goals were applied.");
        foreach (string key in new[] { "Completion.OptionalKarmaFunding", "Completion.OptionalKarmaGoals", "Completion.OptionalKarmaRating" })
        {
            string english = CreationFlowStrings.Get(key, "missing", CultureInfo.GetCultureInfo("en-GB"));
            Require(english != "missing"
                && CreationFlowStrings.Get(key, "missing", CultureInfo.GetCultureInfo("de-AT")) is var german
                && german != "missing" && german != english
                && CreationFlowStrings.Get(key, "missing", CultureInfo.GetCultureInfo("es-MX")) == english,
                "Optional-goal copy must use English/German resources and the existing English fallback for Spanish.");
        }
        MinimalRequireNoMachineValues(page);
    }

    private static async Task AssertOptionalAttributeKarmaRejectionsAsync(CreationCompletionPage page,
        NativeRewardRuntime runtime, ControlledLinkedOwner owners, IssuedPageUiContext ui,
        CharacterCreationCompletionReviewInputs inputs, CompletionAssistantProposal proposal,
        CharacterCreationStartingNuyenSource cashSource)
    {
        var plan = proposal.Evaluation.Value!;
        string[] optionalFindings = [CharacterCreationAttributeCompletionBlockers.KarmaTargetsUnfulfilled,
            CharacterCreationFinalizationBlockers.GlobalKarmaExceeded];
        var selections = plan.Selections;
        CharacterCreationCompletionSelections[] invalidChoices =
        [
            selections with { AttributeAllocations = selections.AttributeAllocations.Select(row =>
                row.AttributeId == "BOD" ? row with { KarmaLevels = 100 } : row).ToArray() },
            selections with { MagicSelections = selections.MagicSelections with { MysticAdeptPowerPoints = int.MaxValue } }
        ];
        var cash = new CharacterCreationStartingCashChoice(cashSource.AuthorityDigest, cashSource.Dice * 3);
        var actual = runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationCompletionService>();
        for (int index = 0; index < invalidChoices.Length; index++)
        {
            var request = new CharacterCreationCompletionReviewRequest(inputs.SnapshotDigest, invalidChoices[index]);
            var rejected = await Task.Run(() => CharacterCreationCompletionReviewService.Review(inputs, request));
            Require(rejected.Outcome != CharacterCreationFoundationOutcomes.Success && rejected.Blockers.Count > 0,
                "Actual Core accepted an illegal or unpriceable selection.");
            if (index == 1)
                Require(rejected.Value?.Balances.RemainingCreationKarma is null,
                    "Unpriceable selections must not turn into a known zero-cost budget.");
            var invalid = proposal with { Evaluation = proposal.Evaluation with { Value = rejected.Value is null ? null : plan with
            {
                Selections = invalidChoices[index],
                Review = rejected.Value
            } } };
            Require(CreationCompletionPage.OptionalAttributeKarmaShortfalls(invalid).Count == 0
                && CreationCompletionPage.RequiredProposalBlockers(invalid, optionalFindings).SequenceEqual(optionalFindings),
                "A rejected complete review was relabeled as optional because of a blocker name.");
            var refused = await Task.Run(() => actual.Review(owners.Capture(), runtime.Id, request, cash));
            Require(refused.Outcome != CharacterCreationFoundationOutcomes.Success && refused.Value is null,
                "Real owner-bound Core review admitted invalid choices for Apply.");
            var nativeRefusal = await runtime.Coordinator.ReviewCreationCompletionAsync(invalid, cash);
            Require(nativeRefusal.Value is null && nativeRefusal.Outcome != CharacterCreationFoundationOutcomes.Success,
                "The native gate admitted a substituted invalid proposal.");
        }

        // Same accepted Core review, different actual reserve request: a reserve
        // name alone cannot tell whether a failed candidate or retained plan broke it.
        foreach (var request in new[]
        {
            proposal.Request with { KarmaToReserve = plan.Review.Balances.RemainingCreationKarma!.Value + 1 },
            proposal.Request with { NuyenToReserve = plan.Review.Balances.RemainingNuyen!.Value + 1m },
            proposal.Request with { Attributes = proposal.Request.Attributes with
                { NormalPointsToReserve = (int)plan.Review.Skills!.Attributes.NormalPointBudget.Remaining + 1 } },
            proposal.Request with { AllocateRemainingAttributeKarma = false },
            proposal.Request with { Attributes = proposal.Request.Attributes with { KarmaTargets = [] } }
        })
        {
            var differentRequest = proposal with { Request = request };
            Require(CreationCompletionPage.OptionalAttributeKarmaShortfalls(differentRequest).Count == 0
                && CreationCompletionPage.RequiredProposalBlockers(differentRequest, optionalFindings).SequenceEqual(optionalFindings),
                "Violated requested reserves or absent optional goals were described as preserved optional advice.");
        }
        await ui.DrainDispatchedAsyncVoidAsync();
        Require(!MinimalVisible(page).Any(element => element.AutomationId == "creation-completion-apply"),
            "Negative review probes exposed Apply before the user's actual Core review.");
    }

    private static T CompletionPageControl<T>(NativePageBase page, string id) where T : VisualElement
        => MinimalVisible(page).OfType<T>().SingleOrDefault(x => x.AutomationId == id)
           ?? throw new InvalidOperationException("Missing completion control: " + id + "\n" + MinimalVisibleText(page));

    private static async Task JoinHostedCancelActionAsync(Task callback)
    {
        try { await callback.WaitAsync(TimeSpan.FromSeconds(CompletionRoundLimits.MaximumCompleteSeconds)); }
        catch (TimeoutException error)
        {
            throw new IssuedPageUnjoinedException("The hosted Cancel scenario did not finish in the allowed time.", error);
        }
    }

    private static Task ClickCompletionControlAsync(IssuedPageUiContext ui, Button button)
        => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));

    private static async Task ClickCompletionDisclosureAsync(IssuedPageUiContext ui, Button button)
    {
        // Disclosure is deliberately synchronous, unlike the admitted read/save actions.
        ((IButtonController)button).SendClicked();
        await ui.DrainDispatchedAsyncVoidAsync();
    }

    private static async Task<(Button Toggle, VerticalStackLayout Details)> AssertCompletionRetainedDetailsAsync(
        IssuedPageUiContext ui, CreationCompletionPage page)
    {
        string show = CreationCompletionPage.Copy("Review.ShowRetained", "Show retained choices and Career setup");
        string hide = CreationCompletionPage.Copy("Review.HideRetained", "Hide retained choices and Career setup");
        Button retained = CompletionPageControl<Button>(page, "creation-completion-retained-toggle");
        var body = (VerticalStackLayout)retained.Parent!;
        var details = body.Children.OfType<VerticalStackLayout>().Single(
            child => child.AutomationId == "creation-completion-retained-details");
        var controls = body.Children.ToArray();
        var apply = CompletionPageControl<Button>(page, "creation-completion-apply");
        var cancel = CompletionPageControl<Button>(page, "creation-completion-cancel");
        Require(!details.IsVisible && !MinimalVisible(page).Contains(details) && retained.Text == show
            && retained.IsEnabled && retained.LineBreakMode == LineBreakMode.WordWrap
            && retained.HeightRequest == -1 && retained.MinimumHeightRequest >= 50,
            "Retained details must start collapsed behind a readable, wrapping disclosure button.");

        await ClickCompletionDisclosureAsync(ui, retained);
        Require(CompletionPageControl<VerticalStackLayout>(page, "creation-completion-retained-details").IsVisible,
            "Retained choices must remain inspectable in the final review.");
        var detailLabels = MinimalVisible(details).OfType<Label>().ToArray();
        Require(retained.Text == hide && detailLabels.Length > 0
            && detailLabels.All(label => MinimalVisible(page).Contains(label)),
            "Expanding retained details must expose their actual labels with a localized collapse action.");
        MinimalRequireNoMachineValues(page);
        await ClickCompletionDisclosureAsync(ui, retained);
        Require(!details.IsVisible && !MinimalVisible(page).Contains(details)
            && detailLabels.All(label => !MinimalVisible(page).Contains(label)) && retained.Text == show
            && body.Children.SequenceEqual(controls)
            && ReferenceEquals(CompletionPageControl<Button>(page, "creation-completion-apply"), apply)
            && ReferenceEquals(CompletionPageControl<Button>(page, "creation-completion-cancel"), cancel),
            "Collapsing retained details must hide their labels without replacing the review or its actions.");

        int toggleIndex = body.Children.IndexOf(retained);
        body.Remove(retained);
        try
        {
            await ClickCompletionDisclosureAsync(ui, retained);
            Require(!details.IsVisible && retained.Text == show,
                "A detached disclosure control changed retained details in the current review.");
        }
        finally { body.Insert(toggleIndex, retained); }

        typeof(CreationCompletionPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
        Button current = CompletionPageControl<Button>(page, "creation-completion-retained-toggle");
        var currentDetails = body.Children.OfType<VerticalStackLayout>().Single(
            child => child.AutomationId == "creation-completion-retained-details");
        Require(!ReferenceEquals(current, retained), "SETUP: refreshing the review did not retire its disclosure control.");
        await ClickCompletionDisclosureAsync(ui, retained);
        Require(!details.IsVisible && retained.Text == show && !currentDetails.IsVisible && current.Text == show
            && ReferenceEquals(CompletionPageControl<Button>(page, "creation-completion-retained-toggle"), current),
            "A stale disclosure click changed old or current details, or refreshed the current review.");
        return (current, currentDetails);
    }

    private static void AssertCompletionHasNoAllocationSettings(NativePageBase page)
    {
        var visible = MinimalVisible(page).ToArray();
        Require(!visible.OfType<CheckBox>().Any()
            && !visible.Any(element => element.AutomationId?.StartsWith(
                "creation-completion-allow-", StringComparison.Ordinal) == true),
            "Missing-only completion must not expose allocation opt-ins or a configurable replacement policy.");
    }

    private static void AssertCompletionRichProposal(CreationCompletionPage page,
        CharacterCreationCompletionReviewInputs inputs, CompletionAssistantProposal proposal,
        CharacterCreationStartingNuyenSource cashSource)
    {
        var plan = proposal.Evaluation.Value
            ?? throw new InvalidOperationException("The rich proposal has no actual Core evaluation.");
        var purchases = plan.Review.Lifestyles
            ?? throw new InvalidOperationException("The rich proposal has no evaluated purchases.");
        Require(inputs.Lifestyles.Lifestyles.Count == 0 && purchases.StartingLifestyleId is not null,
            "SETUP: the positive page route must propose a starting home that has not been saved.");
        var home = purchases.Lifestyles.Single(row =>
            row.Configuration.LifestyleId == purchases.StartingLifestyleId);
        var homeOption = purchases.Authority.LifestyleOptions.Single(row =>
            row.OptionId == home.Configuration.BaseLifestyleOptionId);
        Require(cashSource.SourceId == homeOption.SourceId.ToString("D")
            && CharacterCreationFinalizationStartingCashRules.SourcesMatch(cashSource, purchases.Authority),
            "Starting cash came from the old fallback rather than the proposed home's exact source authority.");

        var contacts = plan.Selections.Contacts.Where(row =>
            !inputs.Contacts.Contacts.Any(original => original.ContactId == row.ContactId)).ToArray();
        var homes = purchases.Lifestyles.Where(row =>
            !inputs.Lifestyles.Lifestyles.Any(original => original.LifestyleId == row.Configuration.LifestyleId)).ToArray();
        var equipment = purchases.Gear.Lines.Where(row =>
            inputs.Lifestyles.Gear.State.PendingDraft?.Lines.Any(original => original.OptionId == row.OptionId) != true).ToArray();
        Require(contacts.Length > 0 && homes.Length > 0 && equipment.Length > 0
            && homes.All(row => row.Economics.TotalCost > 0) && equipment.All(row => row.TotalCost > 0),
            "SETUP: the real rich proposal must include contacts, a priced home and priced equipment.");
        Require(VisibleRows("creation-completion-proposed-contact").SequenceEqual(contacts.Select(row =>
                    CreationFlowStrings.Format("Completion.ContactAddition", "{0} · Connection {1}, Loyalty {2}",
                        row.Identity.Name, row.Connection, row.Loyalty)).OrderBy(value => value, StringComparer.Ordinal))
            && VisibleRows("creation-completion-proposed-lifestyle").SequenceEqual(homes.Select(row =>
                    row.BaseLifestyleName + ": " + row.Economics.TotalCost.ToString("0.##", CultureInfo.CurrentCulture) + " ¥")
                .OrderBy(value => value, StringComparer.Ordinal))
            && VisibleRows("creation-completion-proposed-equipment").SequenceEqual(equipment.Select(row =>
                    row.Name + " × " + row.Quantity.ToString(CultureInfo.CurrentCulture) + ": "
                    + row.TotalCost.ToString("0.##", CultureInfo.CurrentCulture) + " ¥")
                .OrderBy(value => value, StringComparer.Ordinal)),
            "Visible proposed contacts, home and equipment must show the actual selections, quantities and Core-evaluated costs.");

        var loadoutInputs = inputs.Loadout
            ?? throw new InvalidOperationException("The actual page did not opt into Core's owner-bound loadout reader.");
        var loadout = proposal.Loadout
            ?? throw new InvalidOperationException("The actual proposal has no Core-priced typed loadout summary.");
        Require(loadout.Blockers.Count == 0
            && loadout.Lines.Any(row => row.Kind == CharacterCreationLoadoutKinds.Weapon)
            && loadout.Lines.Any(row => row.Kind == CharacterCreationLoadoutKinds.Armor)
            && loadout.Lines.All(row => !string.IsNullOrWhiteSpace(row.Name) && row.Quantity > 0 && row.TotalCost > 0)
            && CharacterCreationFinalizationDigest.Compute(plan.Selections.Loadout!)
                == CharacterCreationFinalizationDigest.Compute(loadout.Selections)
            && loadoutInputs.OriginalSelections.Weapons.All(loadout.Selections.Weapons.Contains)
            && loadoutInputs.OriginalSelections.Armor.All(loadout.Selections.Armor.Contains),
            "The actual proposal must retain manual choices and summarize the same typed weapon/armor selections Core evaluated.");
        Require(VisibleRows("creation-completion-proposed-loadout").SequenceEqual(loadout.Lines.Select(row =>
                    CreationFlowStrings.Format("Completion.LoadoutLine", "{0} × {1}: {2} ¥",
                        row.Name, row.Quantity.ToString(CultureInfo.CurrentCulture),
                        row.TotalCost.ToString("0.##", CultureInfo.CurrentCulture)))
                .OrderBy(value => value, StringComparer.Ordinal))
            && proposal.RemainingTasks.Contains("completion.remaining.ammo-binding-loading-modifications")
            && proposal.RemainingTasks.Contains("completion.remaining.commlinks-rated-gear-child-graphs")
            && MinimalVisible(page).OfType<Label>().Any(label => label.Text == CreationCompletionPage.Copy("Loadout", "missing-loadout"))
            && MinimalVisible(page).OfType<Label>().Any(label => label.Text == CreationCompletionPage.Copy("AmmoExtras", "missing-ammo-extras"))
            && MinimalVisible(page).OfType<Label>().Any(label => label.Text == CreationCompletionPage.Copy("AdvancedGear", "missing-advanced-gear")),
            "The summary must show Core's names, quantities and costs while distinguishing loose ammo from unsupported loading, modifications and advanced gear.");

        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            foreach (string locale in new[] { "en-GB", "de-AT", "es-ES" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
                foreach (string key in new[] { "AmmoExtras", "AdvancedGear" })
                    Require(CreationCompletionPage.Copy(key, "missing-coverage") != "missing-coverage",
                        "Completion equipment limitations must remain readable in every shipping language.");
            }
        }
        finally { CultureInfo.CurrentUICulture = previousCulture; }

        IEnumerable<string?> VisibleRows(string id) => MinimalVisible(page).OfType<Label>()
            .Where(row => row.AutomationId == id).Select(row => row.Text)
            .OrderBy(value => value, StringComparer.Ordinal);
    }

    private static Action<CompletionAnalysisProgress> CaptureCompletionProgress(CreationCompletionPage page)
    {
        object analysis = typeof(CreationCompletionPage).GetField("_analysis", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(page) ?? throw new InvalidOperationException("No active completion analysis.");
        return (Action<CompletionAnalysisProgress>)analysis.GetType().GetProperty("Report")!.GetValue(analysis)!;
    }

    private static async Task DispatchCompletionProgressAsync(IssuedPageUiContext ui,
        Action<CompletionAnalysisProgress> report, CompletionAnalysisProgress status)
    {
        var dispatched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Task.Run(() =>
        {
            report(status);
            ui.Dispatch(() => dispatched.SetResult()); // FIFO marker, no delay or timer
        });
        await dispatched.Task;
    }

    private static Action<CompletionRoundProgress> CaptureCompletionRoundProgress(CreationCompletionPage page)
    {
        object analysis = typeof(CreationCompletionPage).GetField("_analysis", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(page) ?? throw new InvalidOperationException("No active completion analysis.");
        return (Action<CompletionRoundProgress>)analysis.GetType().GetProperty("ReportRound")!.GetValue(analysis)!;
    }

    private static async Task DispatchCompletionRoundProgressAsync(IssuedPageUiContext ui,
        Action<CompletionRoundProgress> report, CompletionRoundProgress status)
    {
        var dispatched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Task.Run(() =>
        {
            report(status);
            ui.Dispatch(() => dispatched.SetResult());
        });
        await dispatched.Task;
    }

    private static IReadOnlyDictionary<string, string> ReadCompletionRoundLocaleResources(string resourceLocale)
    {
        // Use a fresh manager: a prior fallback lookup must not cache the neutral
        // set under a missing locale. Inspect the exact shipped language, not its parents.
        var resources = new ResourceManager("Chummer.Android.Resources.Localization.CreationAllocationStrings",
            typeof(CreationAllocationStrings).Assembly);
        try
        {
            var culture = CultureInfo.GetCultureInfo(resourceLocale);
            var set = resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false);
            Require(set is not null, $"Missing exact round-progress resource set: '{resourceLocale}'.");
            var copy = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string suffix in Enum.GetNames<CompletionRoundPhase>().Concat(new[] { "Unknown", "Round" }))
            {
                string key = "Completion.Progress.Round." + suffix;
                string? value = set!.GetString(key);
                Require(!string.IsNullOrWhiteSpace(value), $"Missing exact '{resourceLocale}' resource: {key}.");
                copy.Add(suffix, value!);
            }
            Require(copy["Round"].Contains("{0}", StringComparison.Ordinal),
                "The localized round counter lost its round placeholder.");
            return copy;
        }
        finally { resources.ReleaseAllResources(); }
    }

    private static void AssertTransitionToLocalReview(CompletionReadProgress progress, long sequence)
    {
        progress.BeginProposalReview();
        Require(progress.Deterministic?.Stage == CompletionAnalysisStage.PreparingReview && progress.Fraction == 0
            && progress.TryReport(new CompletionAnalysisProgress(CompletionAnalysisStage.StartingCash, 1, 2))
            && !progress.TryReport(new CompletionRoundProgress(CompletionRoundPhase.Waiting, 3, sequence++))
            && progress.RoundProgress is null && progress.Fraction == 0.5
            && progress.Deterministic?.Stage == CompletionAnalysisStage.StartingCash,
            "The local review must replace hosted progress and reject late transport callbacks.");
    }

    private static void AssertCompletionRoundProjection(IReadOnlyDictionary<string, string> roundCopy)
    {
        var progress = new CompletionReadProgress(new CompletionRoundProgress(CompletionRoundPhase.Waiting, 0, 0));
        Require(progress.TotalRounds is null && progress.EstimatedRemaining is null && progress.Fraction is null
            && !progress.IsAnalyzing && progress.CountText == roundCopy["Unknown"],
            "Unknown work must not invent totals, timing or completed work.");
        Require(!progress.TryReport(new CompletionRoundProgress(CompletionRoundPhase.Queued, 0, 1))
            && progress.TryReport(new CompletionRoundProgress(CompletionRoundPhase.Queued, 0, 1, ServerQueueAdmitted: true))
            && !progress.IsAnalyzing && progress.RoundProgress!.Value.Round == 0,
            "Only a verified admitted queue may be displayed; waiting must not advance analysis.");
        long sequence = 2;
        for (int round = 1; round <= 3; round++)
        {
            foreach (var phase in new[] { CompletionRoundPhase.Observe, CompletionRoundPhase.Propose,
                CompletionRoundPhase.CoreEvaluate, CompletionRoundPhase.Compare,
                CompletionRoundPhase.CoreEvaluate, CompletionRoundPhase.Compare, CompletionRoundPhase.Compare })
                Require(progress.TryReport(new CompletionRoundProgress(phase, round, sequence++))
                    && progress.RoundProgress!.Value.Round == round && progress.IsAnalyzing
                    && progress.Fraction is null && progress.TotalRounds is null && progress.EstimatedRemaining is null,
                    "Repeated phases or rounds were rejected or invented a work/time estimate.");
        }
        var accepted = progress.RoundProgress;
        foreach (var invalid in new[] { new CompletionRoundProgress(CompletionRoundPhase.Observe, 2, sequence),
            new CompletionRoundProgress(CompletionRoundPhase.Observe, 3, sequence - 1),
            new CompletionRoundProgress((CompletionRoundPhase)999, 3, sequence),
            new CompletionRoundProgress(CompletionRoundPhase.Observe, 0, sequence),
            new CompletionRoundProgress(CompletionRoundPhase.Observe, -1, sequence),
            new CompletionRoundProgress(CompletionRoundPhase.Compare, 3, -1),
            new CompletionRoundProgress(CompletionRoundPhase.Queued, 4, sequence, ServerQueueAdmitted: true),
            new CompletionRoundProgress(CompletionRoundPhase.Waiting, 4, sequence),
            new CompletionRoundProgress(CompletionRoundPhase.Reconciling, 4, sequence) })
            Require(!progress.TryReport(invalid) && progress.RoundProgress == accepted,
                "A stale/invalid event changed progress or queue waiting advanced a round.");
        Require(!progress.TryReport(new CompletionAnalysisProgress(CompletionAnalysisStage.FinalReview, 1, 1)),
            "A delayed deterministic event overwrote round progress.");
        string count = progress.CountText;
        foreach (var phase in new[] { CompletionRoundPhase.Waiting, CompletionRoundPhase.Reconciling })
            Require(progress.TryReport(new CompletionRoundProgress(phase, 3, sequence++))
                && !progress.IsAnalyzing && progress.Fraction is null && progress.CountText == count,
                "Waiting or reconciling was counted as analyzed work.");
        AssertTransitionToLocalReview(progress, sequence);
        foreach (var phase in Enum.GetValues<CompletionRoundPhase>())
        {
            string localized = roundCopy[phase.ToString()];
            Require(CreationAllocationStrings.Get("Completion.Progress.Round." + phase, "missing-round-progress") == localized
                && CompletionReadProgress.PhaseText(phase) == localized,
                "Round progress must use localized, allowlisted copy without provider errors or private IDs.");
        }
        Require(count == string.Format(CultureInfo.CurrentUICulture, roundCopy["Round"], 3)
            && !count.Contains('%') && !count.Contains('{'), "Round count invented a percentage or lost localization.");
    }

    private static async Task<Action<CompletionAnalysisProgress>> ClickCompletionPreviewWithProgressAsync(
        IssuedPageUiContext ui, NativeRewardRuntime runtime, CreationCompletionPage page, Button preview, bool expectFailure)
    {
        var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_workspaceActivationGate",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
        await gate.WaitAsync();
        Task? pending = null;
        Action<CompletionAnalysisProgress> report;
        ProgressBar bar;
        ActivityIndicator spinner;
        Grid progress;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        List<object> progressTimings = [];
        CompletionAnalysisProgress? lastObservedProgress = null;
        BindableObject[] progressObservers = [];
        void ObserveProgress(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName is not (nameof(Label.Text) or nameof(ProgressBar.Progress))) return;
            object? currentAnalysis = typeof(CreationCompletionPage)
                .GetField("_analysis", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(page);
            if (currentAnalysis?.GetType().GetProperty("Status")?.GetValue(currentAnalysis)
                is not CompletionAnalysisProgress status || status.Equals(lastObservedProgress)) return;
            lastObservedProgress = status;
            if (progressTimings.Count < 64)
                progressTimings.Add(new { ElapsedMilliseconds = clock.ElapsedMilliseconds,
                    Stage = status.Stage.ToString(), status.CompletedStages, status.TotalStages });
        }
        try
        {
            pending = ui.BeginAsyncVoid(() => ((IButtonController)preview).SendClicked());
            report = CaptureCompletionProgress(page);
            bar = CompletionPageControl<ProgressBar>(page, "creation-completion-stage-progress");
            spinner = CompletionPageControl<ActivityIndicator>(page, "creation-completion-read-progress");
            progress = CompletionPageControl<Grid>(page, "creation-completion-read-busy");
            Require(bar.Progress == 0 && spinner.IsRunning,
                "Waiting at the actual workspace gate invented analysis progress.");
            // Observe existing UI notifications, without polling, delays, or
            // changing the production callback/30-second join budget.
            progressObservers = MinimalVisible(page).Where(element => element is Label or ProgressBar)
                .Cast<BindableObject>().ToArray();
            foreach (var element in progressObservers) element.PropertyChanged += ObserveProgress;
        }
        finally { gate.Release(); }
        try
        {
            await JoinIssuedPageAsync(pending!);
        }
        catch (IssuedPageUnjoinedException)
        {
            object? analysis = typeof(CreationCompletionPage)
                .GetField("_analysis", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(page);
            // Existing bounded phase observations only: no runner, book, account
            // content or relaxed timeout. Preserve the original failed join.
            Console.WriteLine("COMPLETION_PREVIEW_TIMEOUT " + JsonSerializer.Serialize(new
            {
                observations = page.PreviewObservations,
                progressTimings,
                progress = analysis?.GetType().GetProperty("Status")?.GetValue(analysis)
            }));
            throw;
        }
        finally
        {
            foreach (var element in progressObservers) element.PropertyChanged -= ObserveProgress;
        }
        Console.WriteLine("COMPLETION_PREVIEW_PHASES " + JsonSerializer.Serialize(page.PreviewObservations));
        Console.WriteLine("COMPLETION_PREVIEW_PROGRESS_TIMINGS " + JsonSerializer.Serialize(progressTimings));
        double lastProgress = bar.Progress;
        await DispatchCompletionProgressAsync(ui, report,
            new(CompletionAnalysisStage.StartingCash, 8, 8));
        Require(!spinner.IsRunning && !progress.IsVisible && bar.Progress == lastProgress && (!expectFailure || lastProgress < 1)
            && !MinimalVisible(page).Any(element => element.AutomationId == "creation-completion-read-busy"),
            "A returned or failed preview left spinning UI or accepted a delayed done callback.");
        return report;
    }

    private static async Task AssertCompletionCareerSaveConfirmationAsync(IssuedPageUiContext ui,
        RunnerSessionCoordinator coordinator)
    {
        Require(ReferenceEquals(SynchronizationContext.Current, ui) && !ui.IsDispatchRequired,
            "SETUP: save-confirmation ordering requires the managed UI pump.");
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var report = typeof(CreationCompletionPage).GetMethod("ReportCareerSaveConfirmedAsync", flags)!;
        var confirmed = typeof(CreationCompletionPage).GetField("_careerSaveConfirmedCurrent", flags)!;
        foreach (string scenario in new[] { "current", "stale", "canceled-before-post", "canceled-after-post" })
        {
            var page = new CreationCompletionPage(coordinator);
            using var lifetime = new CancellationTokenSource();
            using var nextLifetime = new CancellationTokenSource();
            // OnDisappearing disposes _reads; retain its token before departure.
            CancellationToken appearanceToken = lifetime.Token;
            typeof(CreationCompletionPage).GetField("_reads", flags)!.SetValue(page, lifetime);
            var applyStarted = typeof(CreationCompletionPage).GetField("_applyStarted", flags)!;
            applyStarted.SetValue(page, true);
            var busy = typeof(CreationCompletionPage).GetField("_busy", flags)!;
            busy.SetValue(page, true);
            bool current = true;
            Func<bool> isCurrent = () => current;
            try
            {
                IssuedPageLifecycle(page, "Refresh");
                AssertNoConfirmation("before confirmation");
                if (scenario == "canceled-before-post") IssuedPageLifecycle(page, "OnDisappearing");
                var pending = (Task)report.Invoke(page, [isCurrent, appearanceToken])!;
                // Dispatch queues the real callback. Nothing on this managed UI
                // pump can deliver it until the test yields below.
                AssertNoConfirmation("before posted delivery");
                if (scenario == "stale") current = false;
                if (scenario == "canceled-after-post") IssuedPageLifecycle(page, "OnDisappearing");
                if (scenario.StartsWith("canceled-", StringComparison.Ordinal))
                {
                    Require(appearanceToken.IsCancellationRequested && current,
                        "SETUP: departure must cancel the captured token independently of the current predicate.");
                    // Give a later busy save a fresh lifetime before old delivery.
                    typeof(CreationCompletionPage).GetField("_reads", flags)!.SetValue(page, nextLifetime);
                    IssuedPageLifecycle(page, "Refresh");
                    AssertNoConfirmation("after departure");
                }
                else Require(!appearanceToken.IsCancellationRequested,
                    "SETUP: current/stale predicate checks require a live appearance token.");

                var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                ui.Dispatch(() => delivered.SetResult()); // FIFO joins even an already-canceled report.
                await delivered.Task;
                await pending;
                if (scenario == "current")
                {
                    var saved = CompletionPageControl<Label>(page, "creation-completion-career-save-confirmed");
                    var opening = CompletionPageControl<Label>(page, "creation-completion-career-opening-status");
                    string openingText = WizardStrings.Get("Creation.Completion.Opening", "missing-career-opening");
                    Require(ReferenceEquals(confirmed.GetValue(page), isCurrent)
                        && saved.Text == PhoneStrings.Get("RunnerNoticeSaved", "missing-career-saved")
                        && opening.Text == openingText && SemanticProperties.GetDescription(opening) == openingText
                        && MinimalVisible(page).Count(element => element.AutomationId == "creation-completion-career-opening") == 1
                        && busy.GetValue(page) is true && applyStarted.GetValue(page) is true,
                        "The real posted save confirmation must show localized Saved and opening IDs while saving.");
                    current = false;
                    IssuedPageLifecycle(page, "Refresh");
                    AssertNoConfirmation("after the confirmed operation becomes stale");
                }
                else
                {
                    Require(confirmed.GetValue(page) is null,
                        "A stale or canceled posted callback retained confirmation authority: " + scenario);
                    AssertNoConfirmation("after rejected delivery");
                    current = true;
                    IssuedPageLifecycle(page, "Refresh");
                    AssertNoConfirmation("during the next current save");
                }
            }
            finally { IssuedPageLifecycle(page, "OnDisappearing"); }

            void AssertNoConfirmation(string stage)
            {
                Require(!MinimalVisible(page).Any(element => element.AutomationId is
                    "creation-completion-career-save-confirmed" or "creation-completion-career-opening"
                    or "creation-completion-career-opening-status"),
                    "Early Career confirmation crossed operations (" + scenario + ", " + stage + ").");
            }
        }
    }

    private static async Task AssertCompletionProgressGuardsAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, CreationCompletionPage page, ControlledLinkedOwner owners)
    {
        CultureInfo originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var (locale, resourceLocale) in new[] { ("en-US", ""), ("de-AT", "de"), ("es-ES", "es") })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
                var roundCopy = ReadCompletionRoundLocaleResources(resourceLocale);
                AssertCompletionRoundProjection(roundCopy);
                foreach (var stage in Enum.GetValues<CompletionAnalysisStage>())
                {
                    string localized = CreationAllocationStrings.Get("Completion.Progress." + stage, "missing-progress");
                    Require(localized != "missing-progress" && CreationCompletionPage.AnalysisStageText(stage) == localized,
                        "An analysis stage lacks its shipping-locale resource.");
                }
                string count = CreationAllocationStrings.Get("Completion.Progress.Count", "missing-progress");
                foreach (var reason in new[]
                {
                    ("explicit-reserve", "Reserved"), ("remaining-bounded-or-manual", "Remaining"),
                    ("reason.courage", "Courage"), ("reason.handedness", "Handedness"),
                    ("reason.judgment", "Judgment"), ("reason.timing", "Timing"), ("reason.reading", "Reading"),
                    ("reason.driving", "Driving"), ("reason.repair", "Repair"), ("reason.matrix", "Matrix"),
                    ("reason.recovery", "Recovery"), ("reason.stealth", "Stealth"), ("reason.mobility", "Mobility"),
                    ("reason.resilience", "Resilience"), ("reason.memory", "Memory"), ("reason.analysis", "Analysis"),
                    ("reason.first-impression", "FirstImpression")
                })
                {
                    string explanation = CreationFlowStrings.Get("Completion.Karma." + reason.Item2, "missing-karma");
                    Require(explanation != "missing-karma"
                        && CreationCompletionPage.KarmaExplanation("completion.karma." + reason.Item1) == explanation,
                        "Karma benefit and remainder explanations must use the shipping locale, not internal keys.");
                }
                Require(count.Contains("{0}", StringComparison.Ordinal) && count.Contains("{1}", StringComparison.Ordinal)
                    && !string.Format(CultureInfo.CurrentUICulture, count, 3, 8).Contains('{'),
                    "The localized stage counter lost its completed/total values.");
                if (resourceLocale == "es") continue; // Exact resources/projection; page handlers run in English and German.
                CultureInfo dispatcherCulture = await SetProgressUiCultureAsync(CultureInfo.CurrentUICulture);
                try
                {
                    // The preceding page sequence ends with this page disappeared but still on the stack.
                    if (resourceLocale == "de")
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    // Retire the owner only on the final page pass; later locale checks are projections.
                    await AssertCompletionProgressPageGuardsAsync(ui, runtime, page, roundCopy,
                        resourceLocale == "de" ? owners : null);
                }
                finally { await SetProgressUiCultureAsync(dispatcherCulture); }
            }
        }
        finally { CultureInfo.CurrentUICulture = originalCulture; }

        Task<CultureInfo> SetProgressUiCultureAsync(CultureInfo culture)
        {
            // This harness dispatcher queues raw actions without flowing ExecutionContext.
            // Scope its UI-thread culture as well as the async caller's culture.
            var changed = new TaskCompletionSource<CultureInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
            ui.Dispatch(() =>
            {
                CultureInfo previous = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = culture;
                changed.SetResult(previous);
            });
            return changed.Task;
        }
    }

    private static async Task AssertCompletionProgressPageGuardsAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, CreationCompletionPage page, IReadOnlyDictionary<string, string> roundCopy,
        ControlledLinkedOwner? ownerToRetire)
    {
        // This fixture puts BuildPage in ShellContent; Shell's stack starts with
        // a null sentinel, not that page. Retain the owning section's navigation
        // because Cancel detaches the completion page's navigation proxy.
        var section = Shell.Current?.CurrentItem?.CurrentItem
            ?? throw new InvalidOperationException("SETUP: progress guards require the actual Shell section.");
        var root = section.CurrentItem?.Content as BuildPage
            ?? throw new InvalidOperationException("SETUP: progress guards require the ShellContent creation dashboard.");
        var navigation = section.Navigation;
        Require(ReferenceEquals(Shell.Current?.CurrentPage, page)
            && navigation.NavigationStack.Count == 2 && navigation.NavigationStack[0] is null
            && ReferenceEquals(navigation.NavigationStack.Last(), page)
            && page.Navigation.NavigationStack.SequenceEqual(navigation.NavigationStack),
            "SETUP: progress guards require the actual completion route.");
        long retiredAppearance = IssuedPageField<long>(page, "_appearanceGeneration");
        var retiredToken = ((CancellationTokenSource)typeof(CreationCompletionPage)
            .GetField("_reads", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(page)!).Token;
        Action<CompletionAnalysisProgress> retiredReport = null!;
        Action<CompletionRoundProgress> roundReport = null!;
        var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_workspaceActivationGate",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
        await gate.WaitAsync();
        Task? pending = null;
        try
        {
            var preview = CompletionPageControl<Button>(page, "creation-completion-ai-request");
            Require(preview.IsEnabled, "SETUP: hosted Preview suggestions must be available.");
            pending = ui.BeginAsyncVoid(() => ((IButtonController)preview).SendClicked());
            var report = retiredReport = CaptureCompletionProgress(page);
            var bar = CompletionPageControl<ProgressBar>(page, "creation-completion-stage-progress");
            var status = CompletionPageControl<Label>(page, "creation-completion-read-status");
            var cancel = CompletionPageControl<Button>(page, "creation-completion-cancel");
            var picker = CompletionPageControl<Picker>(page, "creation-completion-archetype");
            Require(!pending.IsCompleted && bar.IsVisible && bar.Progress == 0
                && status.Text == CreationCompletionPage.AnalysisStageText(CompletionAnalysisStage.LoadingChoices)
                && CompletionPageControl<Label>(page, "creation-completion-stage-count").Text
                    == string.Format(CultureInfo.CurrentUICulture,
                        CreationAllocationStrings.Get("Completion.Progress.Count", "missing-stage-count"), 0, 1),
                "SETUP: hosted Preview must wait at its one-stage policy read before any service request.");
            // Inject protocol events into the genuine gated policy read. Its one-stage
            // total replaces the retired local preview's eight-stage analysis.
            await DispatchCompletionProgressAsync(ui, report, new(CompletionAnalysisStage.Skills, 0, 1));
            Require(bar.Progress == 0 && status.Text == CreationCompletionPage.AnalysisStageText(CompletionAnalysisStage.Skills),
                "An unfinished analysis phase did not update its stage or invented completed work.");
            await DispatchCompletionProgressAsync(ui, report, new(CompletionAnalysisStage.Attributes, 1, 1));
            await DispatchCompletionProgressAsync(ui, report, new(CompletionAnalysisStage.Equipment, 1, 1));
            Require(bar.Progress == 1 && status.Text == CreationCompletionPage.AnalysisStageText(CompletionAnalysisStage.Equipment)
                && ReferenceEquals(picker, CompletionPageControl<Picker>(page, "creation-completion-archetype"))
                && ReferenceEquals(cancel, CompletionPageControl<Button>(page, "creation-completion-cancel")) && cancel.IsEnabled,
                "Resource detail updates invented precision, rebuilt active controls or disabled Cancel.");
            string lastText = status.Text;
            await DispatchCompletionProgressAsync(ui, report, new(CompletionAnalysisStage.Skills, 0, 1));
            await DispatchCompletionProgressAsync(ui, report, new(CompletionAnalysisStage.Attributes, 1, 1));
            await DispatchCompletionProgressAsync(ui, report, new(CompletionAnalysisStage.FinalBudgets, 2, 1));
            await DispatchCompletionProgressAsync(ui, report, new(CompletionAnalysisStage.FinalBudgets, 1, 2));
            Require(bar.Progress == 1 && status.Text == lastText,
                "A regressive or invalid deterministic callback changed the display.");
            roundReport = CaptureCompletionRoundProgress(page);
            var spinner = CompletionPageControl<ActivityIndicator>(page, "creation-completion-read-progress");
            var count = CompletionPageControl<Label>(page, "creation-completion-stage-count");
            long sequence = 0;
            foreach (var phase in new[] { CompletionRoundPhase.Waiting, CompletionRoundPhase.Reconciling })
            {
                await DispatchCompletionRoundProgressAsync(ui, roundReport, new(phase, 0, sequence++));
                Require(status.Text == roundCopy[phase.ToString()] && count.Text == roundCopy["Unknown"]
                    && !bar.IsVisible && bar.Progress == 0 && !spinner.IsRunning && !spinner.IsVisible,
                    "Waiting/reconciling labels must use the exact locale without inventing rounds or time.");
            }
            for (int round = 1; round <= 2; round++)
                foreach (var phase in new[] { CompletionRoundPhase.Observe, CompletionRoundPhase.Propose,
                    CompletionRoundPhase.CoreEvaluate, CompletionRoundPhase.Compare,
                    CompletionRoundPhase.CoreEvaluate, CompletionRoundPhase.Compare })
                {
                    await DispatchCompletionRoundProgressAsync(ui, roundReport, new(phase, round, sequence++));
                    Require(!bar.IsVisible && bar.Progress == 0 && spinner.IsRunning
                        && status.Text == roundCopy[phase.ToString()]
                        && count.Text == string.Format(CultureInfo.CurrentUICulture, roundCopy["Round"], round)
                        && ReferenceEquals(picker, CompletionPageControl<Picker>(page, "creation-completion-archetype"))
                        && ReferenceEquals(cancel, CompletionPageControl<Button>(page, "creation-completion-cancel"))
                        && cancel.IsEnabled,
                        "Repeated OODA progress invented precision, rebuilt controls or disabled Cancel.");
                }
            string roundCount = count.Text;
            lastText = status.Text;
            await DispatchCompletionRoundProgressAsync(ui, roundReport, new(CompletionRoundPhase.Queued, 2, sequence));
            Require(status.Text == lastText && spinner.IsRunning, "An unadmitted queue changed progress.");
            await DispatchCompletionRoundProgressAsync(ui, roundReport,
                new(CompletionRoundPhase.Queued, 2, sequence++, ServerQueueAdmitted: true));
            Require(!spinner.IsRunning && !spinner.IsVisible && !bar.IsVisible && count.Text == roundCount
                && status.Text == roundCopy["Queued"],
                "An admitted queue appeared to analyze work or advanced the round count.");
            await DispatchCompletionRoundProgressAsync(ui, roundReport, new(CompletionRoundPhase.Observe, 3, sequence++));
            Require(status.Text == roundCopy["Observe"]
                && count.Text == string.Format(CultureInfo.CurrentUICulture, roundCopy["Round"], 3),
                "The next round did not render its exact localized phase and count.");
            lastText = status.Text;
            roundCount = count.Text;
            await DispatchCompletionRoundProgressAsync(ui, roundReport, new(CompletionRoundPhase.Compare, 2, sequence++));
            await DispatchCompletionRoundProgressAsync(ui, roundReport, new(CompletionRoundPhase.Compare, 3, 0));
            await DispatchCompletionProgressAsync(ui, report, new(CompletionAnalysisStage.StartingCash, 8, 8));
            var version = typeof(CreationCompletionPage).GetField("_inputVersion", BindingFlags.NonPublic | BindingFlags.Instance)!;
            version.SetValue(page, (long)version.GetValue(page)! + 1);
            await DispatchCompletionProgressAsync(ui, report, new(CompletionAnalysisStage.FinalBudgets, 6, 8));
            await DispatchCompletionRoundProgressAsync(ui, roundReport, new(CompletionRoundPhase.Propose, 3, sequence++));
            Require(!bar.IsVisible && bar.Progress == 0 && status.Text == lastText && count.Text == roundCount,
                "A regressive, duplicate or stale-input round callback changed the display.");
            MinimalRequireNoMachineValues(page);
            ((IButtonController)cancel).SendClicked();
            await DispatchCompletionProgressAsync(ui, report, new(CompletionAnalysisStage.StartingCash, 8, 8));
            await DispatchCompletionRoundProgressAsync(ui, roundReport, new(CompletionRoundPhase.Compare, 4, sequence++));
            Require(!spinner.IsRunning && bar.Progress == 0 && status.Text == lastText && count.Text == roundCount,
                "Canceled progress falsely completed the analysis.");
        }
        finally
        {
            // Even a failed assertion must retire the policy read before it can
            // continue into hosted preference/consent or suggestion dispatch.
            if (pending is not null && !retiredToken.IsCancellationRequested)
                IssuedPageLifecycle(page, "OnDisappearing");
            gate.Release();
            if (pending is not null) await JoinIssuedPageAsync(pending);
        }

        // Reopen the same page with a fresh read token and appearance generation.
        // Old callbacks must stay retired even while the new operation is busy.
        Require(ReferenceEquals(Shell.Current?.CurrentPage, root)
            && ReferenceEquals(Shell.Current?.CurrentItem?.CurrentItem, section)
            && ReferenceEquals(section.CurrentItem?.Content, root)
            && navigation.NavigationStack.Count == 1 && navigation.NavigationStack[0] is null
            && !navigation.NavigationStack.Contains(page)
            && retiredToken.IsCancellationRequested,
            "Cancel did not leave the actual completion route and cancel its read lifetime.");
        if (IssuedPageField<int>(page, "_subscribed") != 0)
            IssuedPageLifecycle(page, "OnDisappearing");
        long departedAppearance = IssuedPageField<long>(page, "_appearanceGeneration");
        Require(departedAppearance > retiredAppearance,
            "The canceled appearance did not retire its generation.");
        // Hold the gate before PushAsync: Shell may deliver OnAppearing itself.
        await gate.WaitAsync();
        pending = null;
        try
        {
            var previousRead = page.LoadObservations;
            Task reentry = null!;
            pending = ui.BeginAsyncVoid(async () =>
            {
                reentry = PushCompletionProgressPageAsync(section, page, departedAppearance);
                await reentry;
            });
            await reentry;
            // OnAppearing awaits the off-thread custody lookup before it can
            // start the display read blocked by our workspace gate.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!pending.IsCompleted && (ReferenceEquals(page.LoadObservations, previousRead)
                || page.LoadObservations.Count == 0))
                await Task.Delay(10, timeout.Token);
            var currentToken = ((CancellationTokenSource)typeof(CreationCompletionPage)
                .GetField("_reads", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(page)!).Token;
            Require(IssuedPageField<long>(page, "_appearanceGeneration") == departedAppearance + 1
                && currentToken != retiredToken && !currentToken.IsCancellationRequested
                && !pending.IsCompleted && page.LoadObservations.Count == 1
                && page.LoadObservations[0] is { Stage: "completion-inputs", Outcome: null,
                    AppearanceCurrent: true, DisplayCurrent: true, InputsCurrent: null },
                "SETUP: reentry must own one current appearance and its gated initial read.");
            var progress = CompletionPageControl<Grid>(page, "creation-completion-read-busy");
            var status = CompletionPageControl<Label>(page, "creation-completion-read-status");
            var bar = CompletionPageControl<ProgressBar>(page, "creation-completion-stage-progress");
            var spinner = CompletionPageControl<ActivityIndicator>(page, "creation-completion-read-progress");
            var count = CompletionPageControl<Label>(page, "creation-completion-stage-count");
            var cancel = CompletionPageControl<Button>(page, "creation-completion-cancel");
            string currentText = status.Text;
            string currentCount = count.Text;
            await DispatchCompletionProgressAsync(ui, retiredReport, new(CompletionAnalysisStage.StartingCash, 8, 8));
            await DispatchCompletionRoundProgressAsync(ui, roundReport, new(CompletionRoundPhase.Compare, 99, 999));
            Require(status.Text == currentText && count.Text == currentCount && bar.IsVisible && bar.Progress == 0,
                "A canceled previous appearance changed the reopened page.");
            var currentReport = CaptureCompletionRoundProgress(page);
            Require(!ReferenceEquals(currentReport, roundReport),
                "The reopened page retained the retired progress callback.");
            await DispatchCompletionRoundProgressAsync(ui, currentReport, new(CompletionRoundPhase.Observe, 1, 0));
            currentCount = string.Format(CultureInfo.CurrentUICulture, roundCopy["Round"], 1);
            Require(status.Text == roundCopy["Observe"] && count.Text == currentCount
                && progress.IsVisible && !bar.IsVisible && bar.Progress == 0 && spinner.IsRunning && spinner.IsVisible
                && ReferenceEquals(cancel, CompletionPageControl<Button>(page, "creation-completion-cancel"))
                && cancel.IsEnabled,
                "The reopened page did not accept its own new progress.");
            await DispatchCompletionProgressAsync(ui, retiredReport, new(CompletionAnalysisStage.StartingCash, 8, 8));
            await DispatchCompletionRoundProgressAsync(ui, roundReport, new(CompletionRoundPhase.Compare, 99, 1000));
            Require(status.Text == roundCopy["Observe"] && count.Text == currentCount
                && !bar.IsVisible && bar.Progress == 0 && spinner.IsRunning && cancel.IsEnabled,
                "Retired callbacks overwrote accepted progress in the new appearance.");
            if (ownerToRetire is not null)
            {
                var originalOwner = ownerToRetire.Capture();
                var inputVersion = typeof(CreationCompletionPage).GetField("_inputVersion",
                    BindingFlags.NonPublic | BindingFlags.Instance)!;
                long version = (long)inputVersion.GetValue(page)!;
                Require(originalOwner.Owner != ContactsOwnerB, "SETUP: owner ABA needs a distinct owner.");
                ownerToRetire.Set(ContactsOwnerB);
                ownerToRetire.Set(originalOwner.Owner);
                Require(ownerToRetire.Capture() != originalOwner
                    && !currentToken.IsCancellationRequested
                    && IssuedPageField<long>(page, "_appearanceGeneration") == departedAppearance + 1
                    && (long)inputVersion.GetValue(page)! == version,
                    "SETUP: owner ABA must retire authority without canceling the page or changing its inputs.");
                await DispatchCompletionRoundProgressAsync(ui, currentReport, new(CompletionRoundPhase.Propose, 1, 1));
                Require(status.Text == roundCopy["Observe"] && count.Text == currentCount
                    && progress.IsVisible && !bar.IsVisible && bar.Progress == 0
                    && spinner.IsRunning && cancel.IsEnabled,
                    "A progress callback from a retired owner epoch changed the live page.");
            }
            MinimalRequireNoMachineValues(page);
            IssuedPageLifecycle(page, "OnDisappearing");
            await DispatchCompletionRoundProgressAsync(ui, currentReport, new(CompletionRoundPhase.Compare, 1, 1));
            Require(status.Text == roundCopy["Observe"] && count.Text == currentCount
                && !progress.IsVisible && !spinner.IsRunning
                && !MinimalVisible(page).Any(x => x.AutomationId == "creation-completion-read-busy"),
                "A late callback restored progress after the reopened page disappeared.");
        }
        finally
        {
            if (pending is not null && IssuedPageField<int>(page, "_subscribed") != 0)
                IssuedPageLifecycle(page, "OnDisappearing");
            gate.Release();
            if (pending is not null) await JoinIssuedPageAsync(pending);
        }
    }

    private static async Task PushCompletionProgressPageAsync(ShellSection section,
        CreationCompletionPage page, long departedAppearance)
    {
        var navigation = section.Navigation;
        await navigation.PushAsync(page, animated: false);
        Require(ReferenceEquals(Shell.Current?.CurrentPage, page)
            && ReferenceEquals(Shell.Current?.CurrentItem?.CurrentItem, section)
            && navigation.NavigationStack.Count == 2 && navigation.NavigationStack[0] is null
            && ReferenceEquals(navigation.NavigationStack.Last(), page)
            && page.Navigation.NavigationStack.SequenceEqual(navigation.NavigationStack),
            "SETUP: reentry did not restore the actual Shell completion route.");
        // Some managed hosts omit appearance delivery. Supply it only when
        // navigation did not already start this generation; never open twice.
        if (IssuedPageField<long>(page, "_appearanceGeneration") == departedAppearance)
            IssuedPageLifecycle(page, "OnAppearing");
    }

    private static void AssertCompletionReadProgress(CreationCompletionPage page)
    {
        var progress = CompletionPageControl<Grid>(page, "creation-completion-read-busy");
        var spinner = CompletionPageControl<ActivityIndicator>(page, "creation-completion-read-progress");
        var status = CompletionPageControl<Label>(page, "creation-completion-read-status");
        var bar = CompletionPageControl<ProgressBar>(page, "creation-completion-stage-progress");
        var count = CompletionPageControl<Label>(page, "creation-completion-stage-count");
        var cancel = CompletionPageControl<Button>(page, "creation-completion-cancel");
        Require(progress.Parent is VerticalStackLayout footer
            && ReferenceEquals(footer.Parent, page.Content) && Grid.GetRow(footer) == 1
            && spinner.IsRunning && spinner.IsVisible
            && status.Text == CreationCompletionPage.AnalysisStageText(CompletionAnalysisStage.FinalReview)
            && bar.IsVisible && bar.Progress == 0
            && count.Text == string.Format(CultureInfo.CurrentUICulture,
                CreationAllocationStrings.Get("Completion.Progress.Count", "missing-stage-count"), 0, 1)
            && cancel.IsEnabled && ReferenceEquals(cancel.Parent, progress.Parent)
            && !MinimalVisible(page).OfType<Button>().Any(button => button.IsEnabled && button.AutomationId is
                ("creation-completion-preview" or "creation-completion-review" or "creation-completion-apply")),
            "Read-only work must show a running, localized pinned indicator while Cancel remains usable and mutation actions stay disabled.");
    }

    private sealed class CompletionReviewPause : IDisposable
    {
        public TaskCompletionSource<bool> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim Release { get; } = new(false);
        public void Dispose() => Release.Dispose();
    }

    private sealed class ThrowingCompletionCashService(IOwnerBoundCharacterCreationCompletionService actual)
        : IOwnerBoundCharacterCreationCompletionService
    {
        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftReview> ReviewDraft(
            OwnerContextStamp owner, CharacterWorkspaceId workspaceId, CharacterCreationCompletionReviewRequest proposal,
            CancellationToken cancellationToken = default)
            => actual.ReviewDraft(owner, workspaceId, proposal, cancellationToken);
        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt> ApplyDraft(
            OwnerContextStamp owner, CharacterCreationCompletionDraftApplyRequest request, CancellationToken cancellationToken = default)
            => actual.ApplyDraft(owner, request, cancellationToken);
        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt> LookupDraft(
            OwnerContextStamp owner, CharacterCreationCompletionDraftReceiptLookup request, CancellationToken cancellationToken = default)
            => actual.LookupDraft(owner, request, cancellationToken);

        public int CashReads { get; private set; }

        public CharacterCreationFoundationResult<CharacterCreationStartingNuyenSource> LoadStartingCash(
            OwnerContextStamp owner, CharacterWorkspaceId workspaceId, CharacterCreationCompletionReviewRequest proposal,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CashReads++;
            throw new IOException("Synthetic proposal cash-read failure.");
        }

        public CharacterCreationFoundationResult<CharacterCreationCompletionApplyReview> Review(
            OwnerContextStamp owner, CharacterWorkspaceId workspaceId, CharacterCreationCompletionReviewRequest proposal,
            CharacterCreationStartingCashChoice startingCash, CancellationToken cancellationToken = default)
            => actual.Review(owner, workspaceId, proposal, startingCash, cancellationToken);

        public CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt> Apply(
            OwnerContextStamp owner, CharacterCreationCompletionApplyRequest request,
            CancellationToken cancellationToken = default)
            => actual.Apply(owner, request, cancellationToken);
    }

    private sealed class PausedCompletionReviewService(IOwnerBoundCharacterCreationCompletionService actual,
        CompletionReviewPause pause) : IOwnerBoundCharacterCreationCompletionService
    {
        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftReview> ReviewDraft(
            OwnerContextStamp owner, CharacterWorkspaceId workspaceId, CharacterCreationCompletionReviewRequest proposal,
            CancellationToken cancellationToken = default)
            => actual.ReviewDraft(owner, workspaceId, proposal, cancellationToken);
        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt> ApplyDraft(
            OwnerContextStamp owner, CharacterCreationCompletionDraftApplyRequest request, CancellationToken cancellationToken = default)
            => actual.ApplyDraft(owner, request, cancellationToken);
        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt> LookupDraft(
            OwnerContextStamp owner, CharacterCreationCompletionDraftReceiptLookup request, CancellationToken cancellationToken = default)
            => actual.LookupDraft(owner, request, cancellationToken);

        public CharacterCreationFoundationResult<CharacterCreationStartingNuyenSource> LoadStartingCash(
            OwnerContextStamp owner, CharacterWorkspaceId workspaceId, CharacterCreationCompletionReviewRequest proposal,
            CancellationToken cancellationToken = default)
            => actual.LoadStartingCash(owner, workspaceId, proposal, cancellationToken);

        public CharacterCreationFoundationResult<CharacterCreationCompletionApplyReview> Review(
            OwnerContextStamp owner, CharacterWorkspaceId workspaceId, CharacterCreationCompletionReviewRequest proposal,
            CharacterCreationStartingCashChoice startingCash, CancellationToken cancellationToken = default)
        {
            pause.Entered.TrySetResult(true);
            pause.Release.Wait(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return actual.Review(owner, workspaceId, proposal, startingCash, cancellationToken);
        }

        public CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt> Apply(
            OwnerContextStamp owner, CharacterCreationCompletionApplyRequest request,
            CancellationToken cancellationToken = default)
            => actual.Apply(owner, request, cancellationToken);
    }
}
