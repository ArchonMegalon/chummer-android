using System.Globalization;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class CreationCompletionPage
{
    // Per-request UI state only. Never restored from old requests or remembered
    // across runners/appearances; Skip deliberately carries an actual null.
    private VehiclePreferenceReview? _vehiclePreferenceReview;

    private sealed class VehiclePreferenceReview(CharacterOverviewState display,
        CharacterCreationCompletionReviewInputs inputs, long appearance, long version, string archetype)
    {
        public CharacterOverviewState Display { get; } = display;
        public CharacterCreationCompletionReviewInputs Inputs { get; } = inputs;
        public long Appearance { get; } = appearance;
        public long Version { get; } = version;
        public string Archetype { get; } = archetype;
        public int TransportIndex { get; set; } = -1;
        public int DroneIndex { get; set; } = -1;
        public string Seats { get; set; } = "1";
        public string Pilot { get; set; } = "1";
        public bool PermitPurchases { get; set; }

        public CharacterCreationVehicleRequirements? Requirements()
        {
            var mobility = TransportIndex switch
            {
                0 => CharacterCreationMobilityRequirement.ExternalTransport,
                1 => CharacterCreationMobilityRequirement.OwnedTransport,
                _ => CharacterCreationMobilityRequirement.Unspecified
            };
            var drones = DroneIndex switch
            {
                0 => CharacterCreationDroneRequirement.NotRequired,
                1 => CharacterCreationDroneRequirement.OwnedDrone,
                _ => CharacterCreationDroneRequirement.Unspecified
            };
            int seats = 0, pilot = 0;
            if (mobility == CharacterCreationMobilityRequirement.OwnedTransport
                && !int.TryParse(Seats.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out seats)) return null;
            if (drones == CharacterCreationDroneRequirement.OwnedDrone
                && !int.TryParse(Pilot.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out pilot)) return null;
            var requirements = new CharacterCreationVehicleRequirements(mobility, drones, seats, pilot, PermitPurchases);
            return requirements.IsValid() ? requirements : null;
        }
    }

    private CompletionAssistantIntent CreateBuildIntent(bool useAi, CharacterCreationCompletionReviewInputs inputs,
        Chummer.Application.Owners.OwnerContextStamp owner, CharacterCreationVehicleRequirements? vehicleRequirements)
    {
        var permissions = new CompletionAdditivePermissions([], []);
        return new CompletionAssistantIntent(owner, inputs.SnapshotDigest, _archetypeId, permissions, new())
        {
            PlayStyle = useAi ? "min-max" : null,
            RolePriority = useAi && _primarySkillSourceId is { } primary
                ? new(CompletionRolePriorityKind.PrimarySkill, primary) : null,
            VehicleRequirements = useAi ? vehicleRequirements : null,
            NativeLanguageSourceId = _nativeLanguageId,
            PreferredTradition = inputs.Magic.Selections.Tradition is null ? _preferredTradition : null,
            PreferredStream = inputs.Magic.Selections.Stream is null ? _preferredStream : null,
            StartingLifestyleId = SelectedLifestyleId(inputs),
            // Finish may propose spending the remaining creation budget; Core
            // independently enforces actual affordability and all reserves.
            // This is a proposal ceiling, not money or permission to save.
            MaximumAdditionalPurchaseSpend = decimal.MaxValue,
            // The wire expresses no additional power-point spend as zero.
            // Author it before scope capture; null and zero have distinct identities.
            MaximumAdditionalPowerPointKarmaSpend = useAi ? 0 : null
        };
    }

    private bool VehiclePreferenceCurrent(VehiclePreferenceReview review)
        => !_busy && !_applyStarted && !_aiRunning && !_aiRecovering && !_aiRecoveryAvailable
           && Navigation.ModalStack.Count == 0
           && CurrentInput(review.Appearance, review.Version)
           && ReferenceEquals(_display, review.Display) && ReferenceEquals(_inputs, review.Inputs)
           && _inputs.SnapshotDigest == review.Inputs.SnapshotDigest && _archetypeId == review.Archetype
           && review.Archetype == CompletionAssistantRules.Rigger
           && Coordinator.Account is { IsLinked: true, IsLoading: false, IsPending: false }
           && review.Display.DisplayOwnerContext is { IsValid: true, Owner.IsLocalSingleUser: false } owner
           && Coordinator.State.DisplayOwnerContext == owner && Coordinator.State.Session.OwnerContext == owner
           && ReferenceEquals(Coordinator.State.Session, review.Display.Session)
           && Coordinator.IsCreationFinalizationDisplayCurrent(review.Display);

    private void CancelVehiclePreference(VehiclePreferenceReview review)
    {
        if (!ReferenceEquals(_vehiclePreferenceReview, review)) return;
        _vehiclePreferenceReview = null;
        ++_inputVersion;
        Refresh();
    }

    private void RenderVehiclePreference(VehiclePreferenceReview review, long render)
    {
        // This screen is reached only by the existing linked new-AI handler.
        // It is never part of offline Preview or retained-request recovery.
        _body.Clear();
        _footer.Clear();
        var panel = new VerticalStackLayout { Spacing = 8, AutomationId = "creation-completion-vehicle-preference" };
        _body.Add(panel);
        panel.Add(NativeTheme.Title(VehicleCopy("Title", "Vehicles and drones (optional)")));
        panel.Add(NativeTheme.Body(VehicleCopy("Help", "Choose what this runner needs for this AI request, or skip. Existing choices stay unchanged."), NativeTheme.Muted));

        string transportLabel = VehicleCopy("Transport", "Transport"), droneLabel = VehicleCopy("Drones", "Drone role");
        Picker transport = RolePicker(transportLabel, "transport", [
            VehicleCopy("ExternalTransport", "Use other transport"), VehicleCopy("OwnedTransport", "Own transport")], review.TransportIndex);
        Picker drones = RolePicker(droneLabel, "drones", [
            VehicleCopy("NoDrone", "No drone needed"), VehicleCopy("OwnedDrone", "Own a drone")], review.DroneIndex);
        panel.Add(NativeTheme.FieldLabel(transportLabel));
        panel.Add(transport);
        var seats = MinimumField(VehicleCopy("Seats", "Minimum seats"), "seats", review.Seats);
        panel.Add(seats.Field);
        panel.Add(NativeTheme.FieldLabel(droneLabel));
        panel.Add(drones);
        var pilot = MinimumField(VehicleCopy("Pilot", "Minimum drone Pilot"), "pilot", review.Pilot);
        panel.Add(pilot.Field);

        string purchaseLabel = VehicleCopy("PermitPurchases", "Allow vehicle and drone purchase suggestions");
        var purchases = NativeTheme.WithColors(new Switch
        {
            AutomationId = "creation-completion-vehicle-purchases", IsToggled = review.PermitPurchases,
            OnColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.Switch.OnColorProperty);
        SemanticProperties.SetDescription(purchases, purchaseLabel);
        var purchaseRow = new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) }
        };
        purchaseRow.Add(purchases);
        var purchaseText = NativeTheme.FieldLabel(purchaseLabel);
        purchaseText.VerticalOptions = LayoutOptions.Center;
        purchaseRow.Add(purchaseText, 1);
        panel.Add(purchaseRow);
        panel.Add(NativeTheme.Body(VehicleCopy("PurchaseHelp", "Off by default. Suggested purchases must fit the remaining budget and rules. Nothing changes until Apply."), NativeTheme.Muted));
        var validation = NativeTheme.Body(VehicleCopy("Validation", "Choose both roles and enter valid whole-number minimums where needed, or skip."), NativeTheme.Muted);
        validation.AutomationId = "creation-completion-vehicle-validation";
        panel.Add(validation);

        Button accept = AddAction(_footer, VehicleCopy("Continue", "Use preferences and continue"),
            "creation-completion-vehicle-continue", () => ContinueAsync(skip: false), review.Appearance, render);
        AddAction(_footer, VehicleCopy("Skip", "Skip vehicle preferences"),
            "creation-completion-vehicle-skip", () => ContinueAsync(skip: true), review.Appearance, render);
        AddAction(_footer, VehicleCopy("Cancel", "Cancel AI request"), "creation-completion-vehicle-cancel", () =>
        {
            if (ControlsCurrent()) CancelVehiclePreference(review);
            return Task.CompletedTask;
        }, review.Appearance, render);

        transport.SelectedIndexChanged += (_, _) => Update(() => review.TransportIndex = transport.SelectedIndex);
        drones.SelectedIndexChanged += (_, _) => Update(() => review.DroneIndex = drones.SelectedIndex);
        seats.Input.TextChanged += (_, _) => Update(() => review.Seats = seats.Input.Text ?? string.Empty);
        pilot.Input.TextChanged += (_, _) => Update(() => review.Pilot = pilot.Input.Text ?? string.Empty);
        purchases.Toggled += (_, _) => Update(() => review.PermitPurchases = purchases.IsToggled);
        UpdateAvailability();

        bool ControlsCurrent() => ReferenceEquals(_vehiclePreferenceReview, review)
            && render == _render && ReferenceEquals(panel.Parent, _body) && VehiclePreferenceCurrent(review)
            && ReferenceEquals(transport.Parent, panel) && ReferenceEquals(drones.Parent, panel)
            && ReferenceEquals(seats.Input.Parent, seats.Field) && ReferenceEquals(seats.Field.Parent, panel)
            && ReferenceEquals(pilot.Input.Parent, pilot.Field) && ReferenceEquals(pilot.Field.Parent, panel)
            && ReferenceEquals(purchases.Parent, purchaseRow) && ReferenceEquals(purchaseRow.Parent, panel);
        void Update(Action change)
        {
            if (!ControlsCurrent()) return;
            change();
            UpdateAvailability();
        }
        void UpdateAvailability()
        {
            seats.Field.IsVisible = review.TransportIndex == 1;
            pilot.Field.IsVisible = review.DroneIndex == 1;
            accept.IsEnabled = ControlsCurrent() && review.Requirements() is not null;
            validation.IsVisible = !accept.IsEnabled;
        }
        async Task ContinueAsync(bool skip)
        {
            if (!ControlsCurrent()) return;
            CharacterCreationVehicleRequirements? requirements = skip ? null : review.Requirements();
            if (!skip && requirements is null) return;
            await BuildAsync(useAi: true, review, requirements);
        }
    }

    private static Picker RolePicker(string label, string id, string[] choices, int selected)
    {
        var picker = NativeTheme.WithColors(new Picker
        {
            Title = label, AutomationId = "creation-completion-vehicle-" + id,
            ItemsSource = choices, SelectedIndex = selected,
            TextColor = NativeTheme.Text, TitleColor = NativeTheme.Muted, BackgroundColor = NativeTheme.Surface
        }, global::Microsoft.Maui.Controls.Picker.TextColorProperty,
            global::Microsoft.Maui.Controls.Picker.TitleColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
        SemanticProperties.SetDescription(picker, label);
        return picker;
    }

    private static (VerticalStackLayout Field, Entry Input) MinimumField(string label, string id, string value)
    {
        var field = new VerticalStackLayout { Spacing = 4 };
        var input = NativeTheme.WithColors(new Entry
        {
            AutomationId = "creation-completion-vehicle-" + id, Text = value, Keyboard = Keyboard.Numeric,
            TextColor = NativeTheme.Text, BackgroundColor = NativeTheme.Surface
        }, global::Microsoft.Maui.Controls.Entry.TextColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
        SemanticProperties.SetDescription(input, label);
        field.Add(NativeTheme.FieldLabel(label));
        field.Add(input);
        return (field, input);
    }

    private static string VehicleCopy(string key, string fallback)
        => CreationAllocationStrings.Get("Completion.VehiclePreference." + key, fallback);
}
