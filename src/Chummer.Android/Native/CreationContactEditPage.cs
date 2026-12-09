using System.Globalization;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

/// <summary>Edits one stable Contact identity against one exact creation snapshot.</summary>
public sealed class CreationContactEditPage : NativePageBase
{
    private readonly Guid _contactId;
    private readonly bool _adding;
    private readonly CreationContactsPhoneDraft _draft = new();
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };
    private Button? _previewButton;
    private View? _previewFeedback;
    private View? _previewBlockerDetails;
    private IReadOnlyList<string> _prepareBlockers = [];
    private CharacterCreationContactsInteractionLoadResult? _loaded;
    private bool _loading = true;
    private VerticalStackLayout _technicalDetails = new() { Spacing = 6 };

    internal CreationContactEditPage(
        RunnerSessionCoordinator coordinator,
        Guid contactId, bool adding = false) : base(coordinator)
    {
        if (contactId == Guid.Empty)
            throw new ArgumentException("A stable Contact identity is required.", nameof(contactId));
        _contactId = contactId;
        _adding = adding;
        Title = adding ? CreationFlowStrings.Get("Contacts.Add", "Add contact") : Copy("Edit", "Edit contact");
        AutomationId = "creation-contact-edit-page";
        Content = new ScrollView { Content = _body };
    }

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        _loading = true;
        _loaded = null;
        Refresh();
        try
        {
            var loaded = await Coordinator.LoadCreationContactsForDisplayAsync(Coordinator.State, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            _loaded = loaded;
        }
        finally { if (!cancellationToken.IsCancellationRequested) _loading = false; }
    }

    protected override void Refresh()
    {
        _body.Clear();
        _technicalDetails = new() { Spacing = 6 };
        _previewButton = null;
        _previewFeedback = null;
        _previewBlockerDetails = null;
        _body.Add(NativeTheme.Eyebrow(CreationFlowStrings.Get("Common.CharacterCreation", "Character creation")));
        if (_loading)
        {
            _body.Add(new ActivityIndicator { IsRunning = true, AutomationId = "creation-contact-edit-loading" });
            return;
        }
        var load = _loaded;
        if (load is null || !string.Equals(load.Outcome, CharacterCreationContactOutcomes.Available, StringComparison.Ordinal)
            || load.State is not { } state
            || !CreationContactsPhoneAuthority.IsReady(state, Coordinator.State)
            || (_adding ? CreationContactsPhoneAuthority.NewContact(state, _contactId)
                : CreationContactsPhoneAuthority.ResolveUniqueContact(state, _contactId)) is not { } contact)
        {
            AddBlockers(
                "Contact authority unavailable",
                load?.Blockers.Count > 0
                    ? load.Blockers
                    : [CharacterCreationContactsBlockers.ContactNotFound],
                "creation-contact-edit-blockers");
            return;
        }

        _draft.Bind(state, contact);
        _body.Add(NativeTheme.Title(
            string.IsNullOrWhiteSpace(contact.Identity.Name)
                ? CreationFlowStrings.Get("Contacts.Unnamed", "Unnamed Contact")
                : contact.Identity.Name));
        AddBinding(state, contact);
        if (_adding)
            AddPreviewAction(state, contact);
        AddFieldProjection(state, contact);
        if (!_adding)
            AddPreviewAction(state, contact);
        if (!_adding && contact.CanDelete)
        {
            Button remove = NativeTheme.SecondaryButton(CreationFlowStrings.Get("Contacts.Remove", "Remove contact"));
            remove.AutomationId = "creation-contact-remove";
            remove.Clicked += async (_, _) => await ShowPreviewAsync(new CharacterCreationContactEditInput(_contactId)
            {
                ChangeKind = CharacterCreationContactChangeKind.Remove,
                DisplayOwnerContext = state.DisplayOwnerContext
            });
            _body.Add(remove);
        }
        CharacterOverviewState original = Coordinator.State;
        long appearance = CaptureAppearanceGeneration();
        _body.Add(NativeTheme.TechnicalDetails(_technicalDetails, "creation-contact-edit-details",
            () => IsCurrentAppearanceGeneration(appearance)
                  && Coordinator.IsCreationCatalogDisplayCurrent(original)
                  && CreationContactsPhoneAuthority.IsReady(state, Coordinator.State)));
    }

    private void AddBinding(
        CharacterCreationContactsInteractionState state,
        CharacterCreationContactProjection contact)
    {
        Label binding = NativeTheme.Body(
            $"Revision {state.Binding.ContentRevision} · snapshot {ShortDigest(state.SnapshotDigest)} · "
            + $"Contact {contact.ContactId:D} · authority {ShortDigest(contact.ContactDigest)}",
            NativeTheme.Muted);
        binding.AutomationId = "creation-contact-edit-binding";
        _technicalDetails.Add(binding);
    }

    private void AddFieldProjection(
        CharacterCreationContactsInteractionState state,
        CharacterCreationContactProjection contact)
    {
        if (contact.Fields.Count != CharacterCreationContactFieldIds.All.Count)
        {
            AddBlockers(
                "Field projection incomplete",
                [CharacterCreationContactsBlockers.AuthorityUnavailable],
                "creation-contact-fields-incomplete");
            return;
        }

        string[] firstFields = [CharacterCreationContactFieldIds.Name, CharacterCreationContactFieldIds.Role,
            CharacterCreationContactFieldIds.Connection, CharacterCreationContactFieldIds.Loyalty];
        foreach (CharacterCreationContactFieldAuthority field in contact.Fields
            .OrderBy(field => Array.IndexOf(firstFields, field.FieldId) is int index && index >= 0 ? index : firstFields.Length))
        {
            VerticalStackLayout card = new() { Spacing = 7 };
            card.Add(NativeTheme.FieldLabel(FieldLabel(field)));
            switch (field.ValueKind)
            {
                case CharacterCreationContactValueKinds.Text:
                    AddTextField(card, state, contact, field);
                    break;
                case CharacterCreationContactValueKinds.Integer:
                    AddIntegerField(card, state, contact, field);
                    break;
                case CharacterCreationContactValueKinds.Boolean:
                    AddBooleanField(card, state, contact, field);
                    break;
                default:
                    card.Add(NativeTheme.Body(
                        CharacterCreationContactsBlockers.AuthorityUnavailable,
                        NativeTheme.Danger));
                    break;
            }
            if (!field.IsEditable)
            {
                card.Add(NativeTheme.Body(
                    field.Blockers.FirstOrDefault()
                    ?? CharacterCreationContactsBlockers.FieldNotEditable,
                    NativeTheme.Danger));
            }
            _technicalDetails.Add(NativeTheme.Metric(FieldLabel(field), string.Join(" · ", field.SourceAnchorIds)));
            _body.Add(NativeTheme.Card(card, new Thickness(14)));
        }
    }

    private void AddTextField(
        VerticalStackLayout card,
        CharacterCreationContactsInteractionState state,
        CharacterCreationContactProjection contact,
        CharacterCreationContactFieldAuthority field)
    {
        string automationId = $"creation-contact-field-{field.FieldId}";
        string value = _draft.Value(state, contact, field.FieldId);
        InputView input = string.Equals(
            field.FieldId,
            CharacterCreationContactFieldIds.Notes,
            StringComparison.Ordinal)
            ? NativeTheme.TextArea(automationId, value)
            : NativeTheme.TextField(automationId, value);
        input.IsEnabled = field.IsEditable;
        input.MaxLength = field.Maximum ?? -1;
        input.TextChanged += (_, args) =>
        {
            _prepareBlockers = [];
            _draft.TrySetText(state, contact, field.FieldId, args.NewTextValue);
            UpdatePreviewEnabled(state, contact);
        };
        card.Add(input);
    }

    private void AddIntegerField(
        VerticalStackLayout card,
        CharacterCreationContactsInteractionState state,
        CharacterCreationContactProjection contact,
        CharacterCreationContactFieldAuthority field)
    {
        CharacterCreationContactOption[] options = field.LegalOptions
            .OrderBy(option => int.TryParse(
                    option.SerializedValue,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int value)
                ? value
                : int.MaxValue)
            .ToArray();
        Picker picker = new()
        {
            AutomationId = $"creation-contact-field-{field.FieldId}",
            Title = FieldLabel(field),
            IsEnabled = field.IsEditable
        };
        foreach (CharacterCreationContactOption option in options)
            picker.Items.Add(option.Label);
        string current = _draft.Value(state, contact, field.FieldId);
        picker.SelectedIndex = Array.FindIndex(options, option =>
            string.Equals(option.SerializedValue, current, StringComparison.Ordinal));
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (picker.SelectedIndex < 0 || picker.SelectedIndex >= options.Length)
                return;
            if (int.TryParse(
                    options[picker.SelectedIndex].SerializedValue,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int selected))
            {
                _prepareBlockers = [];
                _draft.TrySetInteger(state, contact, field.FieldId, selected);
                UpdatePreviewEnabled(state, contact);
            }
        };
        card.Add(picker);
    }

    private void AddBooleanField(
        VerticalStackLayout card,
        CharacterCreationContactsInteractionState state,
        CharacterCreationContactProjection contact,
        CharacterCreationContactFieldAuthority field)
    {
        bool value = bool.TryParse(
            _draft.Value(state, contact, field.FieldId),
            out bool parsed) && parsed;
        Switch toggle = new()
        {
            AutomationId = $"creation-contact-field-{field.FieldId}",
            IsToggled = value,
            IsEnabled = field.IsEditable,
            HorizontalOptions = LayoutOptions.Start
        };
        toggle.Toggled += (_, args) =>
        {
            _prepareBlockers = [];
            _draft.TrySetBoolean(state, contact, field.FieldId, args.Value);
            UpdatePreviewEnabled(state, contact);
        };
        card.Add(toggle);
    }

    private void AddPreviewAction(
        CharacterCreationContactsInteractionState state,
        CharacterCreationContactProjection contact)
    {
        _previewButton = NativeTheme.PrimaryButton(Copy("Review", "Review changes"));
        _previewButton.AutomationId = "creation-contact-preview";
        _previewButton.IsEnabled = _adding || _draft.HasChanges(state, contact);
        _previewButton.Clicked += async (_, _) => await PreparePreviewAsync(state, contact);
        _body.Add(_previewButton);

        if (_prepareBlockers.Count > 0)
        {
            string[] messages = _prepareBlockers.Select(blocker =>
            {
                string message = CreationKarmaCopy.Blocker(blocker);
                return string.Equals(message, blocker, StringComparison.Ordinal)
                    ? Copy("PreviewRejected", "This contact could not be reviewed. Check its details and try again. Open Technical details for the exact reason.")
                    : message;
            }).Distinct(StringComparer.Ordinal).ToArray();
            Label feedback = NativeTheme.Body(string.Join(Environment.NewLine, messages), NativeTheme.Danger);
            feedback.AutomationId = "creation-contact-preview-blockers";
            _previewFeedback = feedback;
            _body.Add(feedback);
            _previewBlockerDetails = AddBlockers("Preview blockers", _prepareBlockers,
                "creation-contact-preview-blocker-details", _technicalDetails);
        }

        Label scope = NativeTheme.Body(
            Copy("DraftHelp", "Nothing is saved until you review and confirm the change."),
            NativeTheme.Muted);
        scope.AutomationId = "creation-contact-draft-scope";
        _body.Add(scope);
    }

    private void UpdatePreviewEnabled(
        CharacterCreationContactsInteractionState state,
        CharacterCreationContactProjection contact)
    {
        if (_prepareBlockers.Count == 0)
        {
            if (_previewFeedback is not null) _previewFeedback.IsVisible = false;
            if (_previewBlockerDetails is not null) _previewBlockerDetails.IsVisible = false;
        }
        if (_previewButton is not null)
            _previewButton.IsEnabled = _adding || _draft.HasChanges(state, contact);
    }

    private async Task PreparePreviewAsync(
        CharacterCreationContactsInteractionState state,
        CharacterCreationContactProjection contact)
    {
        _prepareBlockers = [];
        CharacterCreationContactEditInput? input = _draft.ToInput(state, contact, _adding);
        if (input is null)
        {
            _prepareBlockers = [CharacterCreationContactsBlockers.MutationEmpty];
            Refresh();
            return;
        }

        await ShowPreviewAsync(input);
    }

    private async Task ShowPreviewAsync(CharacterCreationContactEditInput input)
    {
        await RunAsync(async () =>
        {
            long appearance = CaptureAppearanceGeneration();
            if (!ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)) return;
            Button? button = _previewButton;
            string? label = button?.Text;
            bool enabled = button?.IsEnabled == true;
            _body.IsEnabled = false;
            if (button is not null)
            {
                button.IsEnabled = false;
                button.Text = Copy("Checking", "Checking contact…");
            }
            try
            {
                var result = await Coordinator.PrepareCreationContactForDisplayAsync(input, Coordinator.State, default);
                if (!IsCurrentAppearanceGeneration(appearance)) return;
                if (!string.Equals(result.Outcome, CharacterCreationContactOutcomes.Available, StringComparison.Ordinal)
                    || result.State is not { } preparedState
                    || result.PreparedPreview is not { } prepared
                    || result.Blockers.Count > 0
                    || !CreationContactsPhoneAuthority.PreparedMatches(prepared, preparedState, Coordinator.State))
                {
                    _prepareBlockers = result.Blockers.Count > 0
                        ? result.Blockers
                        : [CharacterCreationContactsBlockers.AuthorityUnavailable];
                    return;
                }

                await Navigation.PushAsync(new CreationContactPreviewPage(Coordinator, prepared));
            }
            finally
            {
                _body.IsEnabled = true;
                if (button is not null)
                {
                    button.Text = label;
                    button.IsEnabled = enabled;
                }
            }
        });
    }

    private Border AddBlockers(string title, IReadOnlyList<string> blockers, string automationId,
        VerticalStackLayout? target = null)
    {
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Eyebrow(title));
        foreach (string blocker in blockers.Distinct(StringComparer.Ordinal))
            card.Add(NativeTheme.Body(blocker, NativeTheme.Danger));
        Border border = NativeTheme.Card(card);
        border.AutomationId = automationId;
        (target ?? _body).Add(border);
        return border;
    }

    private static string ShortDigest(string value)
        => string.IsNullOrWhiteSpace(value) ? "unavailable" : value[..Math.Min(19, value.Length)];

    internal static string FieldLabel(CharacterCreationContactFieldAuthority field)
        => Copy("Field." + field.FieldId, field.Label);

    private static string Copy(string key, string fallback) => CreationFlowStrings.Get("Contacts." + key, fallback);
}
