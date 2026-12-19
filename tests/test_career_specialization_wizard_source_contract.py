from pathlib import Path
from xml.etree import ElementTree


ROOT = Path(__file__).resolve().parents[1]
NATIVE = ROOT / "src" / "Chummer.Android" / "Native"


def read(name: str) -> str:
    return (NATIVE / name).read_text(encoding="utf-8")


def test_specialization_has_four_native_deep_routes_and_entry_points() -> None:
    model = read("Sr5CareerWizardModel.cs")
    page = read("Sr5CareerSpecializationWizardPage.cs")
    career = read("Sr5CareerWizardPage.cs")
    build = read("BuildPage.cs")
    for route in (
        "SpecializationChoose",
        "SpecializationConfigure",
        "SpecializationReview",
        "SpecializationReceipt",
    ):
        assert f"Sr5CareerWizardRoutes.{route}" in page
        assert f"public const string {route}" in model
    assert "Sr5CareerWizardActionIds.LearnSpecialization => new Sr5CareerSpecializationWizardPage(Coordinator)" in career
    assert "configure.Add(_options)" in page and "configure.Add(_custom)" in page
    assert "_choiceStep.Add(configure)" in page and "body.Add(_choiceStep)" in page
    assert "OpenSr5CareerSpecializationWizardAsync" in build
    assert "build-career-specialization" in build


def test_specialization_uses_core_presentation_authority_not_quick_edit() -> None:
    model = read("Sr5CareerSpecializationWizardModel.cs")
    coordinator = read("Sr5CareerSpecializationCoordinator.cs")
    session = read("RunnerSessionCoordinator.cs")
    combined = model + coordinator + session
    assert "CharacterCareerSkillIdentity" in combined
    assert "CharacterCareerSkillSpecializationSelection" in combined
    assert "CharacterCareerSkillSpecializationRules.TryPlanAdd" in combined
    assert "PrepareCareerSkillSpecializationQuoteAsync" in combined
    assert "ApplyCareerSkillSpecializationAsync" in combined
    assert "GenericQuickEdit" not in combined
    assert "QuickEdit" not in combined


def test_four_revision_quote_and_typed_option_identity_are_durable() -> None:
    model = read("Sr5CareerSpecializationWizardModel.cs")
    action = read("Sr5CareerWizardModel.cs")
    for field in (
        "CharacterRevision",
        "SourceRevision",
        "RuleDigest",
        "LogicalRevision",
        "OptionIdentity",
        "SpecializationId",
        "ExpenseId",
    ):
        assert field in model
        assert field in action
    assert 'quote.Identity.SourceSkillId?.ToString("D") ?? "custom"' in action
    assert "CharacterCareerSkillSpecializationOptionKind.Custom" in model


def test_shared_mutation_owner_and_unknown_outcomes_fail_closed() -> None:
    store = read("Sr5CareerSpecializationCheckpointStore.cs")
    coordinator = read("Sr5CareerSpecializationCoordinator.cs")
    owner = read("Sr5CareerMutationOwnerStore.cs")
    assert "Sr5CareerMutationOwnerStore" in store
    assert "Sr5CareerMutationDomains.SkillSpecializationAdd" in store
    assert 'SkillSpecializationAdd = "skill-specialization-add"' in owner
    assert "AcquireDurableApplyingLeaseAsync" in store
    assert "OutcomeUnknown" in coordinator
    assert "Its original record must remain protected." in coordinator
    assert "Sr5CareerSpecializationReceipt receipt) => false;" in coordinator
    durable = read("Sr5CareerSpecializationDurableCoordinator.cs")
    recovery = durable.split("Task<SpecializationNativeOutcome> ResolveCoreAsync(", 1)[1].split(
        "internal Task<SpecializationNativeOutcome> ExcludeUnadmittedAsync(", 1)[0]
    assert "service.Lookup(" in recovery and "service.Commit(" not in recovery
    assert "c.Request.OperationId, entry.CommandDigest" in recovery
    assert "if (!IsTerminal(entry, result))" in recovery
    assert "if (!resolved.CanAcknowledge" in durable
    assert "return journal.TryAcknowledge(resolved.Journal" in durable


def test_physical_proof_is_a_fail_closed_contract_not_a_claim() -> None:
    model = read("Sr5CareerSpecializationWizardModel.cs")
    page = read("Sr5CareerSpecializationWizardPage.cs")
    assert "Sr5CareerSpecializationPhysicalProofContract" in model
    assert "ApiLevel >= 36" in model
    assert "BeforeWorkspaceSha256" in model
    assert "AfterWorkspaceSha256" in model
    assert "EvidenceArtifactSha256" in model
    assert "IsDigest(BuildSha256)" in model and "!string.Equals(BeforeWorkspaceSha256, AfterWorkspaceSha256" in model
    assert "Sr5CareerSpecializationDurableCoordinator.IsTerminal(journal, authority)" in page
    assert "if (HasVerifiedResult(outcome))" in page
    assert "The result could not be verified. Do not buy this specialization again." in page


def test_compact_specialization_keeps_group_break_and_restart_warning_visible() -> None:
    page = read("Sr5CareerSpecializationWizardPage.cs")
    assert "body.Add(_review)" in page
    assert 'q.WillBreakSkillGroup ? "\\n" + Text("This purchase breaks the skill group.")' in page
    assert '_status.Text = Text("Confirm and save before closing the app. Otherwise, review the cost again next time.")' in page
    assert 'Button(Text("Confirm and save")' in page
    assert 'Button(Text("Check result")' in page


def test_specialization_read_retry_is_localized_and_read_only() -> None:
    page = read("Sr5CareerSpecializationWizardPage.cs")
    assert '"sr5-career-specialization-retry-choices", RetryCatalogAsync' in page
    assert 'Button(Text("Try again")' in page
    assert 'Text("Choices could not be loaded.")' in page
    retry = page.split("private async Task RetryCatalogAsync(", 1)[1].split(
        "private static string SkillName(", 1)[0]
    assert "_authority!.ReadAsync(token)" in retry
    for operation in ("ResolveAsync(", "ConfirmAndCommitAsync(", "ExcludeUnadmittedAsync(",
                      "AcknowledgeAsync(", "AbandonLegacyReviewAsync(", "TryBegin(", "TryAcknowledge("):
        assert operation not in retry

    resources = ROOT / "src" / "Chummer.Android" / "Resources" / "Localization"
    for locale in ("", ".de", ".es"):
        messages = ElementTree.parse(resources / f"Sr5CareerFlowStrings{locale}.resx").findall("data")
        failures = [item for item in messages if item.get("name") == "Choices could not be loaded."]
        assert len(failures) == 1 and failures[0].findtext("value")
        labels = ElementTree.parse(resources / f"PhoneStrings{locale}.resx").findall("data")
        [home] = [item.findtext("value") for item in labels if item.get("name") == "HomeLoadRetry"]
        [retry] = [item.findtext("value") for item in messages if item.get("name") == "Try again"]
        assert retry and retry == home
