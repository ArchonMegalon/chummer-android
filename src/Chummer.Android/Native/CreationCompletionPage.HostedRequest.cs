using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;

namespace Chummer.Android.Native;

public sealed partial class CreationCompletionPage
{
    // Linkage permits displaying the request. The signed account, AI preference,
    // reviewed input and explicit consent are checked again before dispatch.
    private bool HostedRequestContextCurrent()
        => Coordinator.Account is { IsLinked: true, IsLoading: false, IsPending: false }
           && _display?.DisplayOwnerContext is { IsValid: true, Owner.IsLocalSingleUser: false } owner
           && Coordinator.State.DisplayOwnerContext == owner && Coordinator.State.Session.OwnerContext == owner
           && CompletionRunnerCurrent(_display)
           && Coordinator.IsCreationFinalizationDisplayCurrent(_display) && InputsCurrent();

    private bool CanStartHostedRequest()
        => !_busy && !_confirming && !_applyStarted && !_leaving && !_aiRunning && !_aiRecovering
           && !_preparationDeferredForRecovery
           && AiRecoveryCurrent() && !_aiRecoveryAvailable && _proposal is null && Navigation.ModalStack.Count == 0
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
        bool Current() => CurrentInput(appearance, version) && HostedRequestContextCurrent()
            && AiRecoveryCurrent() && !_aiRecoveryAvailable
            && ReferenceEquals(_inputs, inputs)
            && Navigation.NavigationStack.SequenceEqual(stack) && Navigation.ModalStack.Count == 0;
        if (!Current()) return null;
        bool checkingPreference = true;
        _busy = _confirming = true;
        Refresh();
        try
        {
            // Read the existing account preference for this exact owner/appearance.
            // This read sends no character data and never enables AI implicitly.
            var preference = Coordinator.CreateAiPreferenceSession(WorkerCurrent);
            if (preference is null)
            {
                _blockers = ["completion.android.link-required"];
                return null;
            }
            var read = await preference.ReadAsync();
            checkingPreference = false;
            if (!Current()) return null;
            if (read.Status != "ready")
            {
                _blockers = [read.Status == "unauthorized"
                    ? "completion.android.preference-access" : "completion.android.preference-unavailable"];
                return null;
            }
            if (preference.Preference is not { Enabled: true })
            {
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
            if (Current()) _blockers = [checkingPreference
                ? "completion.android.preference-unavailable" : "completion-ui-load-failed"];
            return null;
        }
        finally
        {
            _confirming = false;
            if (IsCurrentAppearanceGeneration(appearance)) { _busy = false; Refresh(); }
        }
    }
}
