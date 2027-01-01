"""Static wiring guards, not Android navigation or runtime-authority evidence."""

import re
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path


NATIVE = Path(__file__).resolve().parents[1] / "src" / "Chummer.Android" / "Native"


class FinalizationOwnerNavigationSourceContractTests(unittest.TestCase):
    def test_discard_retires_only_undispatched_review_and_checks_original_owner_before_navigation(self):
        source = (NATIVE / "CreationCompletionPage.cs").read_text(encoding="utf-8")
        cancel = source.split("private void AddCancel(", 1)[1].split("private Button AddAction", 1)[0]
        dispatch = cancel.index("await Coordinator.DiscardCreationCompletionExplicitAsync(proposal, Current, ReadToken)")
        navigation = cancel.index("Navigation.PopAsync()")
        self.assertLess(dispatch, navigation)
        for guard in ("!IsCurrentPage(appearance)", "render != _render", "_leaving || _discarding",
                      "_applyStarted && !afterRejection", "!Coordinator.CanReturnFromCreationCompletion(original)"):
            self.assertIn(guard, cancel[:dispatch])
        current = cancel.split("bool Current() =>", 1)[1].split(";", 1)[0]
        for guard in ("IsCurrentPage(appearance)", "render == _render", "!_applyStarted",
                      "AiRecoveryScopeCurrent(original, appearance)", "Coordinator.CanReturnFromCreationCompletion(original)"):
            self.assertIn(guard, current)
        custody = "await RefreshAiRecoveryAsync(original, appearance, ReadToken);"
        before = cancel.index(custody)
        after = cancel.index(custody, dispatch)
        self.assertLess(before, dispatch)
        self.assertIn("if (!Current() || !AiRecoveryCurrent()) return;", cancel[before:dispatch])
        self.assertIn("bool discarded = await Coordinator.DiscardCreationCompletionExplicitAsync", cancel)
        self.assertIn("if (!Current()) return;", cancel[dispatch:after])
        refusal = cancel.index("if (!discarded)", after)
        self.assertIn("if (!Current() || !AiRecoveryCurrent()) return;", cancel[after:refusal])
        failure = cancel[refusal:].split("}", 1)[0]
        for guard in ("_proposalNeedingStatus = proposal;", "discardFailed = true;", "return;"):
            self.assertIn(guard, failure)
        self.assertNotIn("Navigation.", failure)
        notice = cancel.index('Copy("Ai.DiscardFailed"', refusal)
        self.assertIn("if (discardFailed && AiRecoveryCurrent())", cancel[refusal:notice])
        self.assertLess(notice, navigation)
        self.assertIn("catch (OperationCanceledException) { return; }", cancel)
        self.assertLess(cancel.index("_inputVersion++;"), navigation)
        self.assertIn("return _applyStarted || _leaving || base.OnBackButtonPressed();", source)
        self.assertIn("CancelVehiclePreference(review);", source)
        coordinator = (NATIVE / "RunnerSessionCoordinator.CreationCompletion.cs").read_text(encoding="utf-8")
        owner = coordinator.split("internal bool CanReturnFromCreationCompletion(", 1)[1].split(";", 1)[0]
        for guard in ("IsNativePersistenceOwnerCurrent(original.DisplayOwnerContext)",
                      "State.WorkspaceId == original.WorkspaceId",
                      "State.DisplayOwnerContext == original.DisplayOwnerContext",
                      "State.Session.OwnerContext == original.DisplayOwnerContext"):
            self.assertIn(guard, owner)
        discard = coordinator.split("internal bool DiscardCreationCompletion(", 1)[1].split(
            "private static bool CompletionSessionCurrentForDisplay(", 1)[0]
        self.assertIn("issued.Mode != CompletionOperationMode.None", discard)
        self.assertIn("issued.Mode = CompletionOperationMode.Discarded", discard)
        self.assertIn("issued.Session?.Invalidate()", discard)
        for forbidden in ("service.Apply", "SaveAsync", "LoadAsync", "Restore", "Commit", "RetireSettledCompletionRound"):
            self.assertNotIn(forbidden, discard)
        disposition = (NATIVE / "RunnerSessionCoordinator.CompletionRoundDisposition.cs").read_text(encoding="utf-8")
        explicit = disposition.split("internal Task<bool> DiscardCreationCompletionExplicitAsync(", 1)[1].split(
            "internal bool CanDiscardRecoveredCreationCompletionAi(", 1)[0]
        for guard in ("WithWorkspaceActivationGateAsync", "ct.ThrowIfCancellationRequested();", "lock (issued)",
                      "isCurrentPage() && !ct.IsCancellationRequested", "issued.Mode == CompletionOperationMode.None",
                      "State.Profile?.Created == false", "CanReturnFromCreationCompletion(issued.Display)",
                      "if (!Current()) return Task.FromResult(false);"):
            self.assertIn(guard, explicit)
        self.assertRegex(explicit, r"!RetireSettledCompletionRound\(settled, CompletionRoundDisposition.Discarded, Current\)\)\s*"
                         r"return Task.FromResult\(false\);")
        self.assertLess(explicit.index("if (!Current())"), explicit.index("DiscardCreationCompletion(proposal)"))
        # Page/render currentness alone does not reject an owner change during either await.
        owner_guard = "Coordinator.CanReturnFromCreationCompletion(original)"
        self.assertTrue(owner_guard in current or f"if (!{owner_guard}) return;" in cancel[custody:navigation],
                        "Discard must recheck the original owner after async work and before navigation.")

    def test_career_confirmation_and_dispatch_share_one_consumed_proposal(self):
        source = (NATIVE / "CreationCompletionPage.cs").read_text(encoding="utf-8")
        apply = source.split("private async Task ApplyAsync(", 1)[1].split("internal static IReadOnlyList", 1)[0]
        self.assertIn("_busy || _confirming", apply)
        self.assertLess(apply.index("_confirming = true;"), apply.index("await DisplayAlertAsync"))
        self.assertIn("finally { _confirming = false; }", apply)
        coordinator = (NATIVE / "RunnerSessionCoordinator.CreationCompletion.cs").read_text(encoding="utf-8")
        dispatch = coordinator.split("private async Task<CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt>> ApplyIssued", 1)[1].split(
            "private async Task<CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt>> Recover", 1)[0]
        self.assertLess(dispatch.index("issued.Proposal.Mode = CompletionOperationMode.Career"), dispatch.index("service.Apply(owner"))
        self.assertLess(dispatch.index("issued.Session?.Invalidate()"), dispatch.index("service.Apply(owner"))
        self.assertIn("issued.Proposal.Mode != CompletionOperationMode.None", dispatch)


    def test_completion_magic_identity_picker_is_visible_guarded_and_keeps_original_choices(self):
        source = (NATIVE / "CreationCompletionPage.cs").read_text(encoding="utf-8")
        choices = source.split("private void RenderChoices(", 1)[1].split("private void InvalidateProposal()", 1)[0]
        for kind in ("tradition", "stream"):
            self.assertIn(f'"creation-completion-{kind}"', choices)
        picker = choices.split("private void RenderMagicIdentityChoice(", 1)[1]
        original = picker.split("if (original is not null)", 1)[1].split("var choices =", 1)[0]
        self.assertIn("MagicOptionLabel(original)", original)
        self.assertIn('automationId + "-retained"', original)
        self.assertIn("return;", original)
        self.assertNotIn("new Picker", original)
        self.assertIn("CompletionRecommendationBuilder.GetMagicIdentityChoices(_inputs!, kind)", picker)
        self.assertIn("if (preferred is null)", picker)
        self.assertIn("preferred = choices[0].Identity;", picker)
        self.assertIn("SelectedIndex = Array.FindIndex(choices, option => option.Identity == preferred)", picker)
        self.assertLess(picker.index("SelectedIndex ="), picker.index("picker.SelectedIndexChanged +="))
        handler = picker.split("picker.SelectedIndexChanged +=", 1)[1].split("_body.Add(NativeTheme.FieldLabel", 1)[0]
        before_select = handler.split("select(choices[", 1)[0]
        self.assertIn("select(choices[", handler)
        for guard in ("!ReferenceEquals(picker.Parent, _body)", "!picker.IsEnabled", "_busy", "_leaving",
                      "ReadToken.IsCancellationRequested", "!Current(appearance, render)",
                      "picker.SelectedIndex < 0", "picker.SelectedIndex >= choices.Length) return;"):
            self.assertIn(guard, before_select)
        self.assertIn("InvalidateProposal();", handler)
        invalidation = source.split("private void InvalidateProposal()", 1)[1].split("private async Task BuildAiAsync()", 1)[0]
        for retired in ("_inputVersion++;", "_proposal = _proposalNeedingStatus = null;", "_review = null;", '_roll = string.Empty;'):
            self.assertIn(retired, invalidation)
        self.assertNotIn("_preferredTradition =", invalidation)
        self.assertNotIn("_preferredStream =", invalidation)
        build = (NATIVE / "CreationCompletionPage.VehicleRequirements.cs").read_text(encoding="utf-8")
        self.assertIn("PreferredTradition = inputs.Magic.Selections.Tradition is null ? _preferredTradition : null", build)
        self.assertIn("PreferredStream = inputs.Magic.Selections.Stream is null ? _preferredStream : null", build)
        self.assertNotIn("DesiredTotalMysticAdeptPowerPoints", source)

    def test_completion_magic_summary_uses_evaluated_new_identities_and_exact_catalog_names(self):
        source = (NATIVE / "CreationCompletionPage.cs").read_text(encoding="utf-8")
        proposal = source.split("private void RenderProposal()", 1)[1].split("private void RenderMagicProposal()", 1)[0]
        self.assertLess(proposal.index("RenderMagicProposal();"), proposal.index('Copy("Remaining"'))
        magic = source.split("private void RenderMagicProposal()", 1)[1].split("private void RenderResourceProposal()", 1)[0]
        self.assertIn("var original = inputs.Magic.Selections;", magic)
        self.assertIn("SelectedStarterReview is not { } review", magic)
        self.assertIn("var proposed = review.Request.Selections.MagicSelections;", magic)
        self.assertNotIn("_proposal?.Evaluation.Value", magic)
        self.assertIn("original.Tradition is null && proposed.Tradition", magic)
        self.assertIn("original.Stream is null && proposed.Stream", magic)
        self.assertIn("!original.Spells.Contains(identity)", magic)
        self.assertIn("!original.ComplexForms.Contains(identity)", magic)
        for kind in ("tradition", "stream", "spell", "complex-form"):
            self.assertIn(f'"creation-completion-proposed-{kind}"', magic)
        self.assertIn('AutomationId = "creation-completion-magic-changes"', magic)
        self.assertIn("options.Where(option => option.Identity == identity).Take(2)", magic)
        self.assertIn("MagicCatalogStrings.OptionName(identity.Kind, identity.SourceId, matches[0].Name)", magic)
        self.assertIn('Copy("MagicUnknown", "Unavailable magic choice")', magic)
        self.assertNotIn(": identity.SourceId", magic)
        self.assertNotIn("SourceNodeXml", magic)
        self.assertNotIn("ApplyCreationCompletionAsync", magic)

    def test_completion_starter_fills_only_missing_choices_and_keeps_current_core_review(self):
        source = (NATIVE / "CreationCompletionPage.cs").read_text(encoding="utf-8")
        intent = (NATIVE / "CreationCompletionPage.VehicleRequirements.cs").read_text(encoding="utf-8")
        self.assertIn("new CompletionAdditivePermissions([], [])", intent)
        self.assertNotIn("_allowAttributes", source)
        self.assertNotIn("_allowSkills", source)
        self.assertNotIn("creation-completion-allow-", source)
        self.assertNotIn("CheckBox", source)
        self.assertIn('"completion.remaining.attribute-choice-intent" => Copy("AttributeChoiceIntent"', source)
        coordinator = (NATIVE / "RunnerSessionCoordinator.CreationCompletion.cs").read_text(encoding="utf-8")
        rounds = (NATIVE / "RunnerSessionCoordinator.CompletionRounds.cs").read_text(encoding="utf-8")
        for legacy in ("BuildCreationCompletionProposalAsync(", "RegisterCreationCompletionOodaResult(",
                       "CompletionRecommendationBuilder.BuildMissingOnly("):
            self.assertNotIn(legacy, source + coordinator)
        self.assertNotIn("_completionProposals.Add(", coordinator)
        self.assertNotIn("_completionProposals.GetValue(", coordinator)
        for guard in ("!externalProcessingConsent", "!account.Snapshot.IsLinked", "owner.Owner.IsLocalSingleUser",
                      "!CompletionDisplayCurrent(issued.Display)", "intent.OwnerContext != owner",
                      "intent.InputsSnapshotDigest != issued.SnapshotDigest", "inputs.SnapshotDigest == issued.SnapshotDigest",
                      "!ct.IsCancellationRequested", "isCurrentPage()", "CompletionRoundSettlement.Observe("):
            self.assertIn(guard, rounds)
        direct = rounds.split("_completionProposals.Add(proposal, new(", 1)[1].split("});", 1)[0]
        qualities = (NATIVE / "RunnerSessionCoordinator.CompletionQualities.cs").read_text(encoding="utf-8")
        issued = qualities.split("var issued = new CompletionProposalDisplay(", 1)[1]
        registration, admission = issued.split("};", 1)
        self.assertIn("_completionProposals.Add(proposal, issued);", admission)
        self.assertIn("NativeCompletionQualityCurrent(settled.Custody)",
                      admission.split("_completionProposals.Add(proposal, issued);", 1)[0])
        self.assertIn("Settlement = settlement,", direct)
        self.assertIn("Settlement = settled,", registration)
        for record in (direct, registration):
            self.assertIn("NativeExecution = new(", record)
        self.assertIn("LoadCreationFinalizationInBackground(", source)
        self.assertNotIn("IsCreationFinalizationStateCurrent", source)
        self.assertIn('_roll = string.Empty;', source)
        self.assertIn("new(source.AuthorityDigest, dice)", source)
        self.assertIn("Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } review, Blockers.Count: 0", source)
        self.assertIn("Coordinator.IsCreationCompletionReviewCurrent(review)", source)
        cash = source.split("lifestyle.SelectedIndexChanged +=", 1)[1].split("_body.Add(lifestyle)", 1)[0]
        self.assertIn("InvalidateProposal();", cash)
        self.assertNotIn("Random", source)

    def assert_completion_request_capture_guards(self, source):
        current = source.split("private bool CompletionProposalCurrent(", 1)[1].split(
            "private bool TryCaptureCompletionRequest(", 1)[0]
        for guard in ("issued.Mode == CompletionOperationMode.None", "CompletionDisplayCurrent(issued.Display)",
                      "proposal.Intent.OwnerContext == issued.Display.DisplayOwnerContext",
                      "proposal.ProposalDigest == issued.ProposalDigest",
                      "CompletionAssistantRules.ComputeProposalDigest(proposal) == issued.ProposalDigest",
                      "issued.Session.CreateReviewRequest().Value is not null"):
            self.assertIn(guard, current)
        capture = source.split("private bool TryCaptureCompletionRequest(", 1)[1].split(
            "public Task<CharacterCreationFoundationResult<CharacterCreationStartingNuyenSource>>", 1)[0]
        for guard in ("cancellationToken.ThrowIfCancellationRequested();",
                      "_completionProposals.TryGetValue(proposal, out issued!) || !CompletionProposalCurrent(proposal, issued)",
                      "FreezeCompletionValue(proposal)", "OwnerContext = proposal.Intent.OwnerContext",
                      "CompletionAssistantRules.ComputeProposalDigest(frozen) != issued.ProposalDigest",
                      "frozen.Evaluation.Value is not { } plan", "request = issued.Session is { } session",
                      "? session.CreateReviewRequest(cancellationToken).Value!",
                      ": FreezeCompletionValue(plan.Review.Request)", "reviewDigest = plan.Review.ReviewDigest",
                      "request is not null && request.InputsSnapshotDigest == frozen.Intent.InputsSnapshotDigest",
                      "CharacterCreationFinalizationDigest.Compute(request) == CharacterCreationFinalizationDigest.Compute(plan.Review.Request)"):
            self.assertIn(guard, capture)
        self.assertLess(capture.index("!CompletionProposalCurrent(proposal, issued)"), capture.index("FreezeCompletionValue(proposal)"))
        self.assertLess(capture.index("request = issued.Session"), capture.index("&& CompletionProposalCurrent(proposal, issued)"))
        self.assertNotIn("new CharacterCreationCompletionReviewRequest", capture)
        self.assertNotIn("plan.Selections", capture)

    def test_completion_starting_cash_read_retains_exact_proposal_owner_and_source_guards(self):
        source = (NATIVE / "RunnerSessionCoordinator.CreationCompletion.cs").read_text(encoding="utf-8")
        self.assert_completion_request_capture_guards(source)
        cash = source.split("LoadCreationCompletionStartingCashAsync(", 1)[1].split(
            "ReviewCreationCompletionAsync(", 1)[0]
        dispatch = cash.index("service.LoadStartingCash(owner, workspaceId, request, cancellationToken)")
        before, after = cash[:dispatch], cash[dispatch:]
        for guard in ("WithWorkspaceActivationGateAsync", "cancellationToken.ThrowIfCancellationRequested()",
                      "!TryCaptureCompletionRequest(proposal, cancellationToken, out var issued, out var request, out _)",
                      "!CompletionProposalCurrent(proposal, issued)",
                      "issued.Display.DisplayOwnerContext is not { } owner",
                      "issued.Display.WorkspaceId is not { } workspaceId",
                      "ReviewNativeProposalAsync(issued, request",
                      "ReadCreationAuthority(issued.Display"):
            self.assertIn(guard, before)
        self.assertIn("service.LoadStartingCashWithCampaign(owner, workspaceId, request, live, cancellationToken)", after)
        self.assertRegex(after, r"if \(!CompletionProposalCurrent\(proposal, issued\)\)\s*"
                         r"return CompletionUnavailable<CharacterCreationStartingNuyenSource>\(\);")
        self.assertIn("result.Outcome != CharacterCreationFoundationOutcomes.Success", after)
        self.assertIn("!CharacterCreationKarmaFinalizationBudgetRules.IsValidStartingCashSource(source)", after)
        self.assertNotIn("new CharacterCreationStartingNuyenSource", cash)
        self.assertNotIn("service.Apply(", cash)
        self.assertNotIn("service.Review(", cash)
        self.assertNotIn("Random", cash)

    def test_completion_page_uses_current_proposal_cash_and_clears_stale_fallback_on_failure(self):
        source = (NATIVE / "CreationCompletionPage.cs").read_text(encoding="utf-8")
        account = (NATIVE / "CreationCompletionPage.HostedRequest.cs").read_text(encoding="utf-8")
        self.assertNotIn("creation-completion-preview", source)
        self.assertNotIn("HostedRequestQualification", account)
        self.assertIn("Coordinator.Account is { IsLinked: true, IsLoading: false, IsPending: false }", account)
        self.assertIn("preference.Preference is not { Enabled: true }", account)
        self.assertIn("return accepted && Current() && preference.IsCurrent", account)
        self.assertIn("if (CanStartHostedRequest())", source)
        self.assertEqual(source.count('"creation-completion-ai-request"'), 1)
        ai = source.split("private async Task BuildAiAsync()", 1)[1].split("private void RetireAiRead(", 1)[0]
        self.assertIn("await RequestSuggestionsAsync();", ai)
        build = source.split("private async Task RequestSuggestionsAsync(", 1)[1].split("private void RenderProposal()", 1)[0]
        invocation = build.index("await Coordinator.LoadCreationCompletionStartingCashAsync(proposal, readToken)")
        token = build.index("CancellationToken readToken = send.Token;")
        consent = build.index("await ConfirmHostedRequestAsync(")
        declined = build.index("if (intent is null)", consent)
        recheck = build.index("if (!CanStartHostedRequest()) return;", declined)
        linked = build.index("var send = Suggestions.StartSend(ReadToken);")
        self.assertIn("VehiclePreferenceCurrent(vehicleReview)", build[declined:recheck])
        self.assertIn("_vehiclePreferenceReview = vehicleReview;", build[declined:recheck])
        self.assertRegex(build[declined:recheck], r"return;\s*}\s*$")
        self.assertLess(recheck, linked)
        self.assertLess(linked, token)
        after_roster = account.split("using (await Coordinator.EnterLinkedAccountReadAsync(token))", 1)[1]
        admission = after_roster.split("await preference.ReadAsync(token)", 1)[0]
        self.assertIn("if (!Current() || !WorkerCurrent()) return null;", admission)
        self.assertLess(account.index("await preference.ReadAsync(token)"), account.index("RefreshSuggestedLanguage(inputs);"))
        self.assertLess(account.index("RefreshSuggestedLanguage(inputs);"), account.index("var intent = capture();"))
        self.assertLess(account.index("intent.NativeLanguageSourceId"), account.index("await DisplayAlertAsync("))
        self.assertIn("_languagePickedByPlayer && available.Count", source)
        self.assertIn("CanRetainLanguage(previousDisplay, display, languageInputs, inputs.SnapshotDigest)", source)
        self.assertIn("selected.Any(row => row.IsNativeLanguage)", source)
        self.assertIn("Current() && preference.IsCurrent && Bound()", account)
        self.assertIn("if (send is null) return;", build[linked:token])
        session = (NATIVE / "CompletionSuggestionSession.cs").read_text(encoding="utf-8")
        self.assertIn("CancellationTokenSource.CreateLinkedTokenSource(pageToken)", session)
        self.assertIn("if (!CanSend || pageToken.IsCancellationRequested) return null;", session)
        self.assertIn("return Pending = new Send(pageToken);", session)
        self.assertLess(token, build.index("var result = await Coordinator.BuildCreationCompletionAiProposalAsync("))
        self.assertLess(token, invocation)
        self.assertIn("WorkerPageCurrent, analysis.ReportRound, readToken, send.Attempt)", build)
        self.assertNotIn("BuildCreationCompletionProposalAsync", source)
        normalized = " ".join(build.split())
        self.assertIn("bool WorkerPageCurrent() => !readToken.IsCancellationRequested && Interlocked.Read(ref _inputVersion) == version && Coordinator.SaveFeedbackContext.Selection == selection;", normalized)
        proposal_guard = "if (!CurrentInput(appearance, version) || result.Value is { } candidate && !Coordinator.IsCreationCompletionProposalCurrent(candidate)) return;"
        self.assertLess(normalized.index(proposal_guard), normalized.index("_proposal = result.Value;"))
        self.assertLess(build.index("_proposal = result.Value;"), invocation)
        before = build[:invocation]
        self.assertLess(before.index("var candidateCashSources = _cashSources;"), before.index("_cashSources = [];"))
        self.assertIn("_cashDigest = null;", before)
        after = build[invocation:]
        self.assertIn("ReferenceEquals(_proposal, proposal) && InputsCurrent() && Coordinator.IsCreationCompletionProposalCurrent(proposal);", " ".join(source.split()))
        guard = "if (!CurrentInput(appearance, version) || !ProposalCurrent(proposal)) return;"
        self.assertLess(before.index("_cashDigest = null;"), before.index("if (TryReuseDraftStartingCash(candidateCashSources))"))
        self.assertLess(before.index(guard), before.index("if (TryReuseDraftStartingCash(candidateCashSources))"))
        reuse = after.split("private bool TryReuseDraftStartingCash(", 1)[1].split("private void AdoptStartingCashSource(", 1)[0]
        self.assertIn("_excludedGroups != StarterGroup.None", reuse)
        self.assertIn("!Coordinator.IsCreationCompletionDraftReviewCurrent(draft)", reuse)
        self.assertIn("Coordinator.GetCreationCompletionDraftStartingCash(draft) is not { } source) return false;", reuse)
        adopt = "AdoptStartingCashSource(source, candidateCashSources);"
        self.assertLess(reuse.index("return false;"), reuse.index(adopt))
        admitted = after.index("Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } source, Blockers.Count: 0")
        self.assertLess(after.index(guard), admitted)
        self.assertLess(admitted, after.index(adopt))
        success = after.split("private void AdoptStartingCashSource(", 1)[1]
        self.assertIn("_cashSources = candidateCashSources.Any(row => row.AuthorityDigest == source.AuthorityDigest)", success)
        self.assertIn("? candidateCashSources.Select(row => row.AuthorityDigest == source.AuthorityDigest ? source : row).ToArray()", success)
        self.assertIn(": [source];", success)
        self.assertIn("_cashDigest = source.AuthorityDigest;", success)
        failure = after.split(adopt, 1)[1].split("catch (OperationCanceledException)", 1)[0]
        self.assertIn("else", failure)
        self.assertIn("_proposalNeedingStatus = proposal;", failure)
        self.assertIn(".. cash.Blockers", failure)
        remaining = after.split(adopt, 1)[1].split("private bool TryReuseDraftStartingCash(", 1)[0]
        self.assertNotIn("_cashSources =", remaining)
        self.assertNotIn("_cashDigest =", remaining)
        self.assertNotIn(adopt, remaining)
        self.assertIn('_roll = string.Empty;', build)
        self.assertNotIn("LoadCreationFinalizationInBackground", build)
        current_input = source.split("private bool CurrentInput(", 1)[1].split(";", 1)[0]
        for guard in ("IsCurrentPage(appearance)", "!_leaving", "!ReadToken.IsCancellationRequested",
                      "version == _inputVersion", "InputsCurrent()"):
            self.assertIn(guard, current_input)
        self.assertIn("Coordinator.IsCreationCompletionInputsCurrent(_inputs)", source)
        review = source.split("private async Task ReviewAsync()", 1)[1].split("private void RenderFinalReview", 1)[0]
        self.assertIn("!InputsCurrent()", review)
        self.assertIn("!Coordinator.IsCreationCompletionProposalCurrent(proposal)", review)
        self.assertIn("_cashSources.FirstOrDefault(row => row.AuthorityDigest == _cashDigest)", review)
        self.assertIn("new(source.AuthorityDigest, dice)", review)

    def test_completion_resource_summary_displays_evaluated_additions_before_cash_review(self):
        source = (NATIVE / "CreationCompletionPage.cs").read_text(encoding="utf-8")
        proposal = source.split("private void RenderProposal()", 1)[1].split("private void RenderResourceProposal()", 1)[0]
        self.assertLess(proposal.index("RenderResourceProposal();"), proposal.index('Copy("Remaining"'))
        resources = source.split("private void RenderResourceProposal()", 1)[1].split("private void RenderLoadoutProposal()", 1)[0]
        self.assertIn("SelectedStarterReview is not { } review", resources)
        self.assertIn("var selections = review.Request.Selections;", resources)
        self.assertNotIn("_proposal?.Evaluation.Value", resources)
        for identity, displayed in (
                ("native-language", "SkillCatalogStrings.SkillName(language.Kind, language.SourceSkillId, language.Name)"),
                ("contact", "contact.Identity.Name, contact.Connection, contact.Loyalty"),
                ("lifestyle", "home.BaseLifestyleName"),
                ("equipment", "item.Name + \" × \" + item.Quantity.ToString(CultureInfo.CurrentCulture)")):
            self.assertIn(f'value.AutomationId = "creation-completion-proposed-{identity}";', resources)
            self.assertIn(displayed, resources)
        self.assertIn("Includes(StarterGroup.Skills)", resources)
        self.assertIn("selections.SkillAllocations.SingleOrDefault(row => row.IsNativeLanguage)", resources)
        self.assertIn("selections.Contacts.Where", resources)
        self.assertIn("!inputs.Contacts.Contacts.Any(original => original.ContactId == row.ContactId)", resources)
        self.assertIn("review.Lifestyles is not { } purchases", resources)
        self.assertIn("!inputs.Lifestyles.Lifestyles.Any(original => original.LifestyleId == row.Configuration.LifestyleId)", resources)
        self.assertIn("Number(home.Economics.TotalCost)", resources)
        self.assertIn("purchases.Gear.Lines.Where", resources)
        self.assertIn("inputs.Lifestyles.Gear.State.PendingDraft?.Lines.Any(original => original.OptionId == row.OptionId) != true", resources)
        self.assertIn("Number(item.TotalCost)", resources)
        self.assertEqual(4, resources.count("_body.Add(value);"))
        self.assertNotIn("ApplyCreationCompletionAsync", resources)

    def test_completion_loadout_read_keeps_owner_revision_and_snapshot_guards(self):
        source = (NATIVE / "RunnerSessionCoordinator.CreationCompletion.cs").read_text(encoding="utf-8")
        read = source.split("LoadCreationCompletionInputsAsync(", 1)[1].split("CanReturnFromCreationCompletion(", 1)[0]
        dispatch = read.index("reader.LoadCompletionInputsWithLoadout(owner,")
        self.assertIn("new(workspaceId) { IncludeKarmaPurchasePolicy = true }, cancellationToken)", read[dispatch:])
        before, after = read[:dispatch], read[dispatch:]
        for guard in ("WithWorkspaceActivationGateAsync", "cancellationToken.ThrowIfCancellationRequested()",
                      "!CompletionDisplayCurrent(original)", "original.DisplayOwnerContext is not { } owner",
                      "ReadCreationAuthority(original"):
            self.assertIn(guard, before)
        for guard in ("!CompletionDisplayCurrent(original)", "inputs.Loadout is not { } loadout",
                      "inputs.SnapshotDigest", "result.Outcome != CharacterCreationFoundationOutcomes.Success"):
            self.assertIn(guard, after)
        for binding in ("inputs.Skills.Binding", "loadout.Binding"):
            for member, expected in (("WorkspaceId", "workspaceId"), ("ContentRevision", "original.ContentRevision"),
                                     ("SavedRevision", "original.SavedRevision")):
                self.assertIn(f"{binding}.{member} != {expected}", after)
        self.assertNotIn("reader.LoadCompletionInputs(", read)

    def test_completion_loadout_summary_and_review_use_the_typed_core_selection(self):
        source = (NATIVE / "CreationCompletionPage.cs").read_text(encoding="utf-8")
        proposal = source.split("private void RenderProposal()", 1)[1].split("private void RenderMagicProposal()", 1)[0]
        self.assertLess(proposal.index("RenderLoadoutProposal();"), proposal.index('Copy("Remaining"'))
        loadout = source.split("private void RenderLoadoutProposal()", 1)[1].split("private void RenderCashAndReview", 1)[0]
        for displayed in ("_proposal?.Loadout", "foreach (var item in loadout.Lines)", "item.Name",
                          "item.Quantity.ToString(CultureInfo.CurrentCulture)", "Number(item.TotalCost)",
                          '"Completion.LoadoutLine"', '"creation-completion-proposed-loadout"'):
            self.assertIn(displayed, loadout)
        self.assertNotIn("OptionId", loadout)
        self.assertNotIn("SourceNodeXml", loadout)
        self.assertNotIn("ApplyCreationCompletionAsync", loadout)
        for task, key in (("ammo-modifications-rated-gear", "LoadoutExtras"),
                          ("ammo-binding-loading-modifications", "AmmoExtras"),
                          ("commlinks-rated-gear-child-graphs", "AdvancedGear"), ("weapon-choices", "WeaponNeeded"),
                          ("armor-choices", "ArmorNeeded")):
            self.assertIn(f'"completion.remaining.{task}" => Copy("{key}"', source)
        coordinator = (NATIVE / "RunnerSessionCoordinator.CreationCompletion.cs").read_text(encoding="utf-8")
        self.assert_completion_request_capture_guards(coordinator)
        review = coordinator.split("ReviewCreationCompletionAsync(", 1)[1].split("ApplyCreationCompletionAsync(", 1)[0]
        dispatch = review.index("service.Review(owner, workspaceId, request, cash, cancellationToken)")
        before, after = review[:dispatch], review[dispatch:]
        for guard in ("WithWorkspaceActivationGateAsync", "cancellationToken.ThrowIfCancellationRequested();",
                      "!TryCaptureCompletionRequest(proposal, cancellationToken, out var issued, out var request, out var reviewDigest)",
                      "var cash = FreezeCompletionValue(startingCash);",
                      "string requestDigest = CharacterCreationFinalizationDigest.Compute(request);",
                      "!CompletionProposalCurrent(proposal, issued)",
                      "issued.Display.DisplayOwnerContext is not { } owner", "issued.Display.WorkspaceId is not { } workspaceId",
                      "ReviewNativeProposalAsync(issued, request", "ReadCreationAuthority(issued.Display"):
            self.assertIn(guard, before)
        self.assertIn("service.ReviewWithCampaign(owner, workspaceId, request, cash, live, cancellationToken)", after)
        self.assertIn("if (!CompletionProposalCurrent(proposal, issued)) return CompletionUnavailable<CharacterCreationCompletionApplyReview>();", after)
        retained = after.split("_completionReviews.GetValue(", 1)[0]
        for guard in ("projection.Binding.WorkspaceId != workspaceId",
                      "projection.Binding.ContentRevision != issued.Display.ContentRevision",
                      "projection.Binding.SavedRevision != issued.Display.SavedRevision",
                      "projection.InputsSnapshotDigest != request.InputsSnapshotDigest",
                      "projection.ReviewDigest != reviewDigest", "projection.StartingCash.Choice != cash",
                      "CharacterCreationFinalizationDigest.Compute(retained.Proposal) != requestDigest",
                      "projection.ProjectionDigest != CharacterCreationCompletionFinalizationRules.ComputeProjectionDigest(projection)"):
            self.assertIn(guard, retained)
        self.assertNotIn("new CharacterCreationCompletionReviewRequest", review)
        draft_source = (NATIVE / "RunnerSessionCoordinator.CreationCompletionDraft.cs").read_text(encoding="utf-8")
        draft = draft_source.split("ReviewCreationCompletionDraftAsync(", 1)[1].split("ApplyCreationCompletionDraftAsync(", 1)[0]
        dispatch = draft.index("await ReviewNativeDraftProposalAsync(issued, request, owner, workspace, service,")
        helper = draft.split(">> ReviewNativeDraftProposalAsync(", 1)[1]
        for operation in ("service.ReviewDraft(owner, workspace, request, cancellationToken)",
                          "service.PrepareDraftReviewWithCampaign(owner, workspace, request, live, cancellationToken)",
                          "service.CompleteDraftReviewWithCampaign(owner, workspace, request, computation, live, cancellationToken)",
                          "ReadCreationAuthority(issued.Display", "live => isCurrent()"):
            self.assertIn(operation, helper)
        self.assertIn("issued.Baseline?.Select(request, excluded)", draft[:dispatch])
        self.assertIn("issued.Baseline?.Select(parent, excluded)", draft[dispatch:])
        for guard in ("!TryCaptureCompletionRequest(proposal, cancellationToken, out var issued, out var request, out var reviewDigest)",
                      "WithWorkspaceActivationGateAsync", "cancellationToken.ThrowIfCancellationRequested();",
                      "!CompletionProposalCurrent(proposal, issued)"):
            self.assertIn(guard, draft[:dispatch])
        for guard in ("!CompletionProposalCurrent(proposal, issued)",
                      "frozen.OwnerScopeDigest != CharacterCreationFinalizationDigest.Compute(owner.Owner)",
                      "frozen.OwnerStampDigest != CharacterCreationFinalizationDigest.Compute(owner)",
                      "frozen.Binding.WorkspaceId != workspace",
                      "frozen.Binding.ContentRevision != issued.Display.ContentRevision",
                      "frozen.Binding.SavedRevision != issued.Display.SavedRevision",
                      "frozen.Review.ReviewDigest != reviewDigest",
                      "CharacterCreationFinalizationDigest.Compute(frozen.Review) != CharacterCreationFinalizationDigest.Compute(selected)",
                      "CharacterCreationFinalizationDigest.Compute(frozen.Review.Request) != CharacterCreationFinalizationDigest.Compute(request)"):
            self.assertIn(guard, draft[dispatch:])
        self.assertNotIn("new CharacterCreationCompletionReviewRequest", draft)

    def test_completion_retains_known_receipt_and_only_recovers_returned_unknown_outcomes(self):
        source = (NATIVE / "CreationCompletionPage.cs").read_text(encoding="utf-8")
        apply = source.split("private async Task ApplyAsync(", 1)[1].split("private void RenderSaved", 1)[0]
        self.assertIn("recoveryOnly != _applyStarted", apply)
        self.assertIn("recoveryOnly && !_outcomeLookupAllowed", apply)
        self.assertIn('_outcomeLookupAllowed = _completion.Outcome == "outcome-unknown"', apply)
        self.assertLess(apply.index("_completion = await Coordinator.ApplyCreationCompletionAsync"),
                        apply.index("if (!IsCurrentPage(appearance)"))
        failure = apply.split("catch (Exception error)", 1)[1]
        self.assertIn("if (_completion?.Value is null)", failure)
        self.assertIn("_outcomeLookupAllowed = false;", failure)
        self.assertIn("AddCancel(appearance, render, afterRejection: true)", source)
        cancel = source.split("private void AddCancel(", 1)[1].split("private Button AddAction", 1)[0]
        self.assertIn("|| _leaving", cancel)
        self.assertIn("try { await Navigation.PopAsync(); }", cancel)
        self.assertIn("catch (Exception error)", cancel)

    def test_completion_copy_is_localized_without_identifier_fallbacks(self):
        source = (NATIVE / "CreationCompletionPage.cs").read_text(encoding="utf-8")
        dashboard = (NATIVE / "BuildPage.cs").read_text(encoding="utf-8")
        keys = {"Completion." + key for key in re.findall(r'\bCopy\("([^"]+)"', source + dashboard)}
        keys.update({"Completion.Rating", "Completion.ContactAddition", "Completion.LoadoutLine"})
        recovery = (NATIVE / "CreationCompletionSourceRecoveryPage.cs").read_text(encoding="utf-8")
        groups = (NATIVE / "CreationCompletionPage.DraftGroups.cs").read_text(encoding="utf-8")
        plans = (NATIVE / "CreationCompletionPage.Plans.cs").read_text(encoding="utf-8")
        rook = (NATIVE / "RookConversation.cs").read_text(encoding="utf-8").split("class StarterRookSkills", 1)[1]
        skill_keys = set(re.findall(r'\b(?:Say|Word)\("([^"]+)"', rook))
        self.assertTrue({"Primary", "Shared", "Cost", "Missed"}.issubset(skill_keys))
        keys.update("Completion.RookSkill." + key for key in skill_keys)
        keys.update("Completion." + key for key in re.findall(r'\bCopy\("([^"]+)"', plans))
        self.assertIn("Completion.Plans.Heading", keys)
        keys.update("Completion.SourceRecovery." + key for key in re.findall(r'\bCopy\("([^"]+)"', recovery))
        keys.update("Completion." + key for key in re.findall(r'\bCopy\("([^"]+)"', groups))
        # Include direct formatted lookups, not only the page's Copy shorthand.
        for path in NATIVE.glob("*.cs"):
            lookups = re.findall(r'CreationFlowStrings\.(?:Get|Format)\(([^)]*)', path.read_text(encoding="utf-8"))
            for arguments in lookups:
                keys.update(key for key in re.findall(r'"(Completion\.[^"]+)"', arguments)
                            if key not in ("Completion.SourceRecovery.", "Completion.RookSkill."))
        # BuildPage contains other copy helpers; only this page and its named entry use this prefix.
        keys = {key for key in keys if key != "Completion.Receipt"}
        resources = NATIVE.parent / "Resources" / "Localization"
        allocation_keys = set(re.findall(r'CreationAllocationStrings.Get\("(Completion\.[^"]+)"\s*,', source))
        stage_text = source.split("internal static string AnalysisStageText(", 1)[1].split("private void RenderChoices(", 1)[0]
        stages = re.findall(r'CompletionAnalysisStage\.(\w+)\s*=>', stage_text)
        self.assertTrue(stages)
        self.assertIn('CreationAllocationStrings.Get("Completion.Progress." + stage, stage switch', stage_text)
        allocation_keys.update("Completion.Progress." + stage for stage in stages)
        for suffix in ("", ".de", ".es"):
            root = ET.parse(resources / f"CreationFlowStrings{suffix}.resx").getroot()
            for key in sorted(keys):
                with self.subTest(language=suffix or "en", key=key):
                    entries = [entry for entry in root.findall("data") if entry.attrib["name"] == key]
                    self.assertEqual(1, len(entries), (suffix, key))
                    value = (entries[0].findtext("value") or "").strip()
                    self.assertTrue(value, (suffix, key))
                    self.assertNotRegex(value, r"(?:Completion\.|completion\.(?:android|round)|completion-)")
            allocation = ET.parse(resources / f"CreationAllocationStrings{suffix}.resx").getroot()
            for key in allocation_keys:
                entries = [entry for entry in allocation.findall("data") if entry.attrib["name"] == key]
                self.assertEqual(1, len(entries), (suffix, key))
                self.assertTrue(entries[0].findtext("value"), (suffix, key))
        labels = source.split("private string SuggestionLabel", 1)[1].split("private static string RemainingTask", 1)[0]
        self.assertNotIn(": choice.SourceId", labels)
        self.assertIn("SkillCatalogStrings.SkillName", labels)

    def test_starting_cash_title_and_help_exist_in_each_phone_language(self):
        resources = NATIVE.parent / "Resources" / "Localization"
        for suffix, title in (("", "Starting cash"), (".de", "Startgeld"), (".es", "Dinero inicial")):
            root = ET.parse(resources / f"CreationAllocationStrings{suffix}.resx").getroot()
            values = {entry.attrib["name"]: entry.findtext("value") for entry in root.findall("data")}
            self.assertEqual(title, values["Finalization.StartingCashTitle"])
            self.assertTrue(values["Finalization.StartingCashHelp"])
            self.assertTrue(values["Finalization.StartingLifestyle"])
            self.assertTrue(values["Karma.DiceTotalHelp"])
            self.assertTrue(values["Finalization.InvalidDiceTotal"])
            for key in ("Title", "Review", "ReviewHelp", "StaleReview", "EnterCareer", "After", "KarmaRemaining",
                        "NuyenRemaining", "Change", "ConfirmHelp", "Saving", "Confirm", "Mode", "CareerTransition",
                        "SavedTitle", "ReceiptAccount", "CareerReady", "BuildMethod", "Career", "Creation", "Reopened",
                        "ReopenRequired", "OpenCareer", "ViewConfirmation", "Method.Priority", "Method.SumToTen", "Method.Karma", "Method.LifeModules",
                        "CashLifestyle", "CashDiceTotal", "ShowChanges", "HideChanges", "CarryoverHelp"):
                self.assertTrue(values[f"Finalization.{key}"], (suffix, key))

    def finalization_handler(self) -> str:
        source = (NATIVE / "BuildPage.cs").read_text(encoding="utf-8")
        return source.split('review.AutomationId = "creation-finalization-open-review";', 1)[1].split(
            "_body.Add(review);", 1
        )[0]

    def test_dashboard_opens_only_the_current_explicit_cash_choice(self):
        handler = self.finalization_handler()
        self.assertIn("RunCreationNavigationAsync(route.Open, pressGeneration)", handler)
        dashboard = (NATIVE / "BuildPage.cs").read_text(encoding="utf-8")
        source = dashboard.split("private CreationBudgetRoute CreationFinalizationReviewRoute()", 1)[1].split(
            "private void AddCreationFinalizationStatus", 1)[0]
        self.assertIn("generation == _dossierRenderGeneration", source)
        self.assertIn("&& IsCurrentCreationDashboardPage()", source)
        current = source.index("&& Coordinator.IsCreationFinalizationStateCurrent(authority!.Value!)")
        navigation = source.index("Navigation.PushAsync(new CreationStartingCashPage")
        self.assertLess(current, navigation)
        self.assertNotIn("ReviewCreationFinalizationAsync", source)

    def test_cash_selector_uses_only_issued_options_and_invalidates_old_input(self):
        source = self.cash_page()
        self.assertIn("_authority.StartingCashSources?.ToArray()", source)
        self.assertIn("if (sources.Length > 1)", source)
        selection = source.split("picker.SelectedIndexChanged +=", 1)[1].split("_body.Add(picker);", 1)[0]
        self.assertIn("!Current()", selection)
        self.assertIn("_sourceDigest = selected;", selection)
        self.assertIn('_roll = string.Empty;', selection)
        self.assertIn("_inputVersion++;", selection)
        self.assertIn("Refresh();", selection)

    def cash_page(self) -> str:
        return (NATIVE / "CreationFinalizationPage.cs").read_text(encoding="utf-8").split(
            "public sealed class CreationFinalizationPage", 1
        )[0]

    def test_review_await_retains_input_and_checks_current_page_before_navigation(self):
        source = self.cash_page()
        capture = source.index("long version = _inputVersion;")
        invocation = source.index("await Coordinator.ReviewCreationFinalizationAsync")
        live_review = source.index("Coordinator.IsCreationFinalizationReviewCurrent(result.Value)")
        navigation = source.index("await Navigation.PushAsync(new CreationFinalizationPage")
        self.assertLess(capture, invocation)
        self.assertLess(invocation, live_review)
        self.assertLess(live_review, navigation)
        self.assertIn("if (!Current() || version != _inputVersion) return;", source[invocation:live_review])
        self.assertIn("new CharacterCreationStartingCashChoice(source.AuthorityDigest, dice)", source)
        self.assertIn("private string _roll = string.Empty;", source)

    def test_editing_cash_retires_old_feedback_without_refresh_or_review(self):
        handler = self.cash_page().split("input.TextChanged +=", 1)[1].split("preview.Clicked +=", 1)[0]
        self.assertLess(handler.index("if (!Current()) return;"), handler.index("_blockers = [];"))
        self.assertIn("feedback.IsVisible = false;", handler)
        self.assertIn("_inputVersion++;", handler)
        self.assertIn("preview.IsEnabled = TryRoll(out _);", handler)
        self.assertNotIn("Refresh();", handler)
        self.assertNotIn("ReviewCreationFinalizationAsync", handler)
        self.assertNotIn("Navigation", handler)

    def test_stale_worker_failure_is_contained_before_shared_navigation_error_handler(self):
        source = self.cash_page()
        rejection = source.split("catch (Exception exception) when (exception is not OutOfMemoryException)", 1)[1]
        rejection = rejection.split("throw;", 1)[0]
        self.assertIn("!Current() || version != _inputVersion", rejection)
        self.assertIn("return;", rejection)

    def test_core_review_and_commit_dispatch_remain_whole_synchronous_worker_calls(self):
        source = (NATIVE / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        self.assertIn("=> Task.Run(() => ReviewCreationFinalization(binding), cancellationToken);", source)
        self.assertIn("=> Task.Run(() => ReviewCreationFinalization(binding, startingCash), cancellationToken);", source)
        self.assertIn("StartingCash = review.Plan.StartingCash", source)
        confirm = source.split("ConfirmCreationFinalizationAsync(", 1)[1].split("\n    public ", 1)[0]
        dispatch = confirm.split("result = await Task.Run(() =>", 1)[1].split("cancellationToken);", 1)[0]
        self.assertIn("_ownerBoundFinalizationService?.Confirm(owner, command)", dispatch)
        self.assertIn("original.DisplayOwnerContext", dispatch)
        self.assertNotIn("await", dispatch)

    def test_successful_finalization_retires_wizard_only_after_current_career_restore(self):
        source = (NATIVE / "CreationFinalizationPage.cs").read_text(encoding="utf-8")
        continuation = source.split("private async Task OpenCompletionAsync", 1)[1].split("// Display only:", 1)[0]
        self.assertIn("navigation.NavigationStack.SequenceEqual(originalStack)", continuation)
        self.assertIn("Coordinator.CanDisplayCreationFinalizationReceipt(receipt)", continuation)
        self.assertLess(continuation.index("_completion.Blockers.Count == 0"), continuation.index("PopToRootAsync"))
        self.assertLess(continuation.index("Coordinator.IsCreationFinalizationReceiptCurrent(receipt)"), continuation.index("PopToRootAsync"))
        self.assertIn("CreationFinalizationReceiptPage", continuation)
        self.assertNotIn("ConfirmCreationFinalizationAsync", continuation)

    def test_completion_is_retained_before_page_checks_and_never_reconfirmed(self):
        source = (NATIVE / "CreationFinalizationPage.cs").read_text(encoding="utf-8")
        confirm = source.split("private async Task ConfirmAsync()", 1)[1].split("private bool IsCurrentPage", 1)[0]
        self.assertIn("_completion is not null", confirm)
        self.assertLess(confirm.index("_completion = result"), confirm.index("if (!IsCurrentPage(originalAppearance)"))
        self.assertIn("ReferenceEquals(confirm.Parent, _footer)", source)


if __name__ == "__main__":
    unittest.main()
