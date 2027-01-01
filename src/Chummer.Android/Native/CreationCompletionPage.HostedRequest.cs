using Chummer.Android.Platform;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;

namespace Chummer.Android.Native;

public sealed partial class CreationCompletionPage
{
    private const string HostedRequestPreparationFailed = "completion-ui-request-preparation-failed";
    private const string HostedRequestResultUnavailable = "completion-ui-request-result-unavailable";

    private bool AiRoundCapacityReached()
        => AiRecoveryCurrent() && !Suggestions.HasOriginal
           && (Suggestions.Observed?.State == RunnerSessionCoordinator.CompletionAiCustodyState.Capacity
               || _blockers.Contains(RunnerSessionCoordinator.CompletionRoundCapacity, StringComparer.Ordinal));

    private static string AiRoundCapacityText => Copy("Ai.RoundCapacity",
        "AI request history on this device is full. A new request cannot be sent. Return to creation and continue editing manually. Keep your app data; reopening this page does not free space.");

    private string HostedRequestFailureText()
        => AiRecoveryCurrent() && Suggestions.HasOriginal
            ? Copy("Ai.RecoveryRequired", "The original AI request needs checking. Use Check original AI request or Stop AI; reopening this page will not repeat it.")
            : Copy("Ai.RequestResultUnavailable", "The app could not finish loading the result of this request. Return to creation and continue editing manually. Keep your app data and do not send another request while its outcome is unknown.");

    // Dashboard visibility is never consent. The signed account, AI preference,
    // reviewed input and explicit consent are checked again before dispatch.
    private bool HostedRequestContextCurrent()
        => Coordinator.Account is { IsLinked: true, IsLoading: false, IsPending: false }
           && _display?.DisplayOwnerContext is { IsValid: true, Owner.IsLocalSingleUser: false } owner
           && Coordinator.State.DisplayOwnerContext == owner && Coordinator.State.Session.OwnerContext == owner
           && CompletionRunnerCurrent(_display)
           && Coordinator.IsCreationFinalizationDisplayCurrent(_display) && InputsCurrent();

    private bool CanStartHostedRequest()
        => !OriginalRequestOnly && !_busy && !_confirming && !_applyStarted && !_leaving && Suggestions.CanSend
           && !HasUnresolvedHostedResult(_blockers)
           && !AiRoundCapacityReached()
           && !_preparationDeferredForRecovery
           && AiRecoveryCurrent() && _proposal is null && Navigation.ModalStack.Count == 0
           && CurrentInput(CaptureAppearanceGeneration(), _inputVersion) && HostedRequestContextCurrent();

    private async Task<CompletionAssistantIntent?> ConfirmHostedRequestAsync(CharacterCreationCompletionReviewInputs inputs,
        Func<CompletionAssistantIntent> capture, long appearance, long version)
    {
        var stack = Navigation.NavigationStack.ToArray();
        var token = ReadToken;
        long selection = _completionSelectionGeneration;
        // Account transport evaluates its callback off the UI thread. Owner
        // admission is supplied by the existing preference session; UI state is
        // checked here before/after the await, never from that worker callback.
        bool WorkerCurrent() => !token.IsCancellationRequested && Interlocked.Read(ref _inputVersion) == version
            && Coordinator.SaveFeedbackContext.Selection == selection;
        bool Current() => !OriginalRequestOnly && CurrentInput(appearance, version) && HostedRequestContextCurrent()
            && !HasUnresolvedHostedResult(_blockers)
            && !AiRoundCapacityReached()
            && AiRecoveryCurrent() && Suggestions.CanSend
            && ReferenceEquals(_inputs, inputs)
            && Navigation.NavigationStack.SequenceEqual(stack) && Navigation.ModalStack.Count == 0;
        if (!Current()) return null;
        bool checkingPreference = true;
        _busy = _confirming = true;
        var checking = BeginReadAnalysis(new(CompletionAnalysisStage.LoadingChoices, 0, 1), Current, token);
        checking.IndeterminateStatus = CreationAllocationStrings.Get("Completion.Progress.CheckingPreference",
            "Checking whether AI is on for this account… No suggestion request has been sent.");
        try
        {
            Refresh();
            await Task.Yield();
            if (!Current()) return null;
            AndroidAccountAiPreferenceResult read;
            NativeAccountAiPreferenceSession? preference;
            // Do not hold a roster read slot while the player decides whether to send.
            using (await Coordinator.EnterLinkedAccountReadAsync(token))
            {
                if (!Current() || !WorkerCurrent()) return null;
                preference = Coordinator.CreateAiPreferenceSession(WorkerCurrent);
                if (preference is null)
                {
                    _blockers = ["completion.android.link-required"];
                    return null;
                }
                read = await preference.ReadAsync(token);
            }
            checkingPreference = false;
            if (!Current()) return null;
            if (read.Status != "ready" || preference.Preference is null)
            {
                _blockers = [read.Status == "unauthorized"
                    ? "completion.android.preference-access" : "completion.android.preference-unavailable"];
                return null;
            }
            // A current verified read resolves only earlier preference-read feedback.
            // Keep unrelated blockers when declined consent restores the editable form.
            _blockers = _blockers.Where(code => code is not
                ("completion.android.preference-access" or "completion.android.preference-unavailable")).ToArray();
            if (preference.Preference is not { Enabled: true })
            {
                OriginalRequestOnly = true;
                Title = Copy("Ai.DisabledTitle", "Account AI is off");
                _blockers = ["completion.ai-disabled"];
                return null;
            }
            // This signed read may have supplied the first regional suggestion.
            // Show the exact language before consent, then keep the intent frozen.
            RefreshSuggestedLanguage(inputs);
            var intent = capture();
            bool Bound() => intent.OwnerContext == _display?.DisplayOwnerContext
                && intent.InputsSnapshotDigest == inputs.SnapshotDigest;
            if (!Bound()) return null;
            string choices = Copy("Archetype", "Archetype") + ": " + ArchetypeLabel(intent.ArchetypeId);
            choices += "\n" + PrimarySkillCopy("Title", "Primary skill") + ": "
                + PrimarySkillPreferenceLabel(inputs, intent.RolePriority);
            if (intent.NativeLanguageSourceId is { } id)
            {
                var language = inputs.Skills.Authority.KnowledgeSkills.Single(row =>
                    row.CanBeNativeLanguage && row.SourceSkillId == id);
                choices += "\n" + CreationKarmaCopy.NativeLanguage + ": "
                    + SkillCatalogStrings.SkillName(language.Kind, language.SourceSkillId, language.Name);
            }
            if (intent.VehicleRequirements is { } vehicles)
                choices += "\n" + VehicleCopy("Title", "Vehicles and drones (optional)") + ": "
                    + (vehicles.Mobility == CharacterCreationMobilityRequirement.OwnedTransport
                        ? VehicleCopy("OwnedTransport", "Own transport") : VehicleCopy("ExternalTransport", "Use other transport"))
                    + "; " + (vehicles.Drones == CharacterCreationDroneRequirement.OwnedDrone
                        ? VehicleCopy("OwnedDrone", "Own a drone") : VehicleCopy("NoDrone", "No drone needed"))
                    + "; " + VehicleCopy("Seats", "Minimum seats") + ": " + Number(vehicles.MinimumSeats)
                    + "; " + VehicleCopy("Pilot", "Minimum drone Pilot") + ": " + Number(vehicles.MinimumDronePilot)
                    + "; " + VehicleCopy("PermitPurchases", "Allow vehicle and drone purchase suggestions") + ": "
                    + (vehicles.PermitPurchases ? Copy("Ai.Yes", "Yes") : Copy("Ai.No", "No"));
            bool accepted = await DisplayAlertAsync(Copy("Ai.ConsentTitle", "Send this Finish request?"),
                Copy("Ai.HostedConsent", "Send this runner’s saved character, enabled rules and amends, and the choices you reviewed to chummer.run. Its configured AI provider receives the bounded character and rules context needed for suggestions. AI may suggest spending the remaining creation budget; Core checks legality and costs. You will review optional qualities and the full preview before anything is saved.")
                    + "\n\n" + choices,
                Copy("Ai.ConsentSend", "Send this request"), Copy("Ai.ConsentCancel", "Cancel"));
            return accepted && Current() && preference.IsCurrent && Bound()
                && preference.Preference is { Enabled: true } ? intent : null;
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // This method only checks preferences and consent. The caller has
            // not dispatched a suggestion request, even if Send was accepted.
            if (Current()) _blockers = [checkingPreference
                ? "completion.android.preference-unavailable" : HostedRequestPreparationFailed];
            return null;
        }
        finally
        {
            EndReadAnalysis(checking);
            _confirming = false;
            if (IsCurrentAppearanceGeneration(appearance)) { _busy = false; Refresh(); }
        }
    }
}
