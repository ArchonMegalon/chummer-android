using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;

namespace Chummer.Android.Native;

public sealed partial class CreationCompletionPage
{
    // Operator qualification only. The existing Internal distribution symbol and
    // preference store are used; no settings screen, default opt-in or public route.
    internal const string HostedRequestQualificationPreference = "chummer.android.finish-character.qualification";
    internal static bool HostedRequestQualificationEnabled
    {
        get
        {
#if CHUMMER_INTERNAL_TEST
            try { return Preferences.Default.Get(HostedRequestQualificationPreference, false); }
            catch (Exception error) when (error is not OutOfMemoryException) { return false; }
#else
            return false;
#endif
        }
    }

    private bool HostedRequestContextCurrent()
        => HostedRequestQualificationEnabled
           && Coordinator.Account is { IsLinked: true, IsLoading: false, IsPending: false }
           && _display?.DisplayOwnerContext is { IsValid: true, Owner.IsLocalSingleUser: false } owner
           && Coordinator.State.DisplayOwnerContext == owner && Coordinator.State.Session.OwnerContext == owner
           && ReferenceEquals(Coordinator.State.Session, _display.Session)
           && Coordinator.IsCreationFinalizationDisplayCurrent(_display) && InputsCurrent();

    private bool CanStartHostedRequest()
        => !_busy && !_confirming && !_applyStarted && !_leaving && !_aiRunning && !_aiRecovering
           && !_aiRecoveryAvailable && _proposal is null && Navigation.ModalStack.Count == 0
           && CurrentInput(CaptureAppearanceGeneration(), _inputVersion) && HostedRequestContextCurrent();

    private async Task<bool> ConfirmHostedRequestAsync(CharacterCreationCompletionReviewInputs inputs,
        CompletionAssistantIntent intent, long appearance, long version)
    {
        var stack = Navigation.NavigationStack.ToArray();
        var token = ReadToken;
        // Account transport evaluates its callback off the UI thread. Owner
        // admission is supplied by the existing preference session; UI state is
        // checked here before/after the await, never from that worker callback.
        bool WorkerCurrent() => !token.IsCancellationRequested && Interlocked.Read(ref _inputVersion) == version;
        bool Current() => CurrentInput(appearance, version) && HostedRequestContextCurrent()
            && ReferenceEquals(_inputs, inputs) && intent.OwnerContext == _display?.DisplayOwnerContext
            && intent.InputsSnapshotDigest == inputs.SnapshotDigest
            && Navigation.NavigationStack.SequenceEqual(stack) && Navigation.ModalStack.Count == 0;
        if (!Current()) return false;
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
                return false;
            }
            var read = await preference.ReadAsync();
            if (!Current()) return false;
            if (read.Status != "ready")
            {
                _blockers = ["completion-ui-load-failed"];
                return false;
            }
            if (preference.Preference is not { Enabled: true })
            {
                _blockers = ["completion.ai-disabled"];
                return false;
            }
            // Capture the exact intent before the dialog. After consent it is
            // passed unchanged to the existing owner/source-bound hosted lane.
            string choices = Copy("Archetype", "Archetype") + ": " + ArchetypeLabel(intent.ArchetypeId);
            choices += "\n" + PrimarySkillCopy("Title", "Primary skill") + ": "
                + PrimarySkillPreferenceLabel(inputs, intent.RolePriority);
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
            return accepted && Current() && preference.IsCurrent && preference.Preference is { Enabled: true };
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (Current()) _blockers = ["completion-ui-load-failed"];
            return false;
        }
        finally
        {
            _confirming = false;
            if (IsCurrentAppearanceGeneration(appearance)) { _busy = false; Refresh(); }
        }
    }
}
