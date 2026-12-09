using System.Globalization;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

// The existing Contacts page selects this editor only for an owner-observed
// complete draft. The ordinary stage presenter and its write authority stay intact.
internal sealed class CreationContactsRebasePanel : VerticalStackLayout
{
    private readonly RunnerSessionCoordinator coordinator;
    private readonly CharacterOverviewState display;
    private readonly Func<bool> pageCurrent;
    private readonly Action displayChanged;
    private readonly CharacterCreationContactsInteractionState? state;
    private bool busy;
    private bool invalidated;
    private bool retired;
    private bool blocked;
    private CharacterOverviewState? completedDisplay;
    private ManualContactsReview? review;

    internal CreationContactsRebasePanel(RunnerSessionCoordinator coordinator, CharacterOverviewState display,
        CharacterCreationContactResult<CharacterCreationContactsState> loaded, Func<bool> pageCurrent, Action displayChanged)
    {
        this.coordinator = coordinator; this.display = display; this.pageCurrent = pageCurrent;
        this.displayChanged = displayChanged;
        Spacing = 12; AutomationId = "creation-contacts-whole-proposal-editor";
        if (!DisplayCurrent(display)) { Retire(); return; }
        if (loaded.Value is { } core)
            state = new(core.Binding, core.Contacts, core.ContactBudget, core.HighPlacesBudget, core.Blockers,
                core.CanEdit, core.SnapshotDigest) { DisplayOwnerContext = display.DisplayOwnerContext, NewContactTemplate = core.NewContactTemplate };
        if (!DisplayCurrent(display)) { Retire(); return; }
        if (state is null || loaded.Blockers.Count != 0 || !state.CanEdit || state.Blockers.Count != 0)
        { blocked = true; Blocked(); }
        else if (!Current()) Retire();
        else ShowContacts();
    }

    private static string Copy(string key, string fallback) => CreationFlowStrings.Get("Contacts." + key, fallback);

    private bool DisplayCurrent(CharacterOverviewState candidate)
        => !retired && pageCurrent() && coordinator.CanDisplayCreationPurchase(candidate)
            && coordinator.IsCreationCatalogDisplayCurrent(candidate);

    private bool Current() => !invalidated && DisplayCurrent(display)
        && state is { CanEdit: true, Blockers.Count: 0 }
        && state.ContactBudget.IsExact && state.HighPlacesBudget.IsExact
        && state.Binding.WorkspaceId == display.WorkspaceId
        && state.Binding.WorkspaceRevision == display.ContentRevision
        && state.Binding.ContentRevision == display.ContentRevision && state.Binding.SavedRevision == display.SavedRevision;

    // Validate before reattachment, and clear the detached tree on invalidation.
    // A submitted save alone may later adopt its authority-checked receipt display.
    internal bool RefreshForCurrentDisplay()
    {
        if (completedDisplay is { } completed ? DisplayCurrent(completed)
            : !invalidated && DisplayCurrent(display) && (blocked || Current())) return true;
        invalidated = true;
        if (!pageCurrent() || coordinator.State.DisplayOwnerContext != display.DisplayOwnerContext
            || coordinator.State.WorkspaceId != display.WorkspaceId) retired = true;
        if (review is { Submitted: false } pending) pending.Cancelled = true;
        Clear();
        return false;
    }

    internal void Retire()
    {
        retired = true; invalidated = true;
        if (review is { Submitted: false } pending) pending.Cancelled = true;
        Clear();
    }

    private void Blocked()
    {
        Add(NativeTheme.Body(Copy("Rebase.Unavailable",
            "This contact change is unavailable. Check the contact details, sync this runner with the current account and campaign, then reopen Contacts. Resolve any pending draft recovery before trying again."), NativeTheme.Danger));
    }

    private void Busy(string key, string fallback)
    {
        Clear();
        Add(new ActivityIndicator { IsRunning = true, AutomationId = "creation-contact-rebase-busy" });
        Add(NativeTheme.Body(Copy(key, fallback)));
    }

    private void Button(string text, string id, Action clicked)
    {
        var button = NativeTheme.PrimaryButton(text); button.AutomationId = id;
        button.IsEnabled = Current() && !busy;
        button.Clicked += (_, _) =>
        {
            if (!Current()) { RefreshForCurrentDisplay(); return; }
            if (!busy) clicked();
        };
        Add(button);
    }

    private void ShowContacts()
    {
        if (!Current()) { RefreshForCurrentDisplay(); return; }
        Clear(); review = null;
        Add(NativeTheme.Body($"{Copy("ContactPoints", "Contact points")}: {state!.ContactBudget.Used}/{state.ContactBudget.Total}. " +
            $"{Copy("FriendsInHighPlaces", "Friends in High Places")}: {state.HighPlacesBudget.Used}/{state.HighPlacesBudget.Total}."));
        foreach (var contact in state.Contacts)
        {
            Add(NativeTheme.Body($"{contact.Identity.Name} · {contact.Connection}/{contact.Loyalty}"));
            Button(Copy("Edit", "Edit contact"), "creation-contact-edit-" + contact.ContactId, () => Edit(contact, false));
            Button(Copy("Remove", "Remove contact"), "creation-contact-remove-" + contact.ContactId,
                () => _ = Preview(new(contact.ContactId) { ChangeKind = CharacterCreationContactChangeKind.Remove }));
        }
        if (CreationContactsPhoneAuthority.NewContact(state, Guid.NewGuid()) is { } template)
            Button(Copy("Add", "Add contact"), "creation-contacts-add", () => Edit(template, true));
    }

    private void Edit(CharacterCreationContactProjection contact, bool adding)
    {
        if (!Current()) { RefreshForCurrentDisplay(); return; }
        Clear();
        var draft = new CreationContactsPhoneDraft(); draft.Bind(state!, contact);
        var invalid = new HashSet<string>(StringComparer.Ordinal);
        var preview = NativeTheme.PrimaryButton(Copy("Review", "Review changes"));
        preview.AutomationId = "creation-contact-rebase-preview";
        void Ready() => preview.IsEnabled = Current() && !busy && invalid.Count == 0
            && draft.ToInput(state!, contact, adding) is not null;
        foreach (var field in contact.Fields)
        {
            Add(NativeTheme.FieldLabel(Copy("Field." + field.FieldId, field.Label)));
            if (field.ValueKind == CharacterCreationContactValueKinds.Text)
            {
                var entry = new Entry { Text = draft.Value(state!, contact, field.FieldId), IsEnabled = field.IsEditable,
                    AutomationId = "creation-contact-field-" + field.FieldId };
                entry.TextChanged += (_, e) =>
                {
                    if (draft.TrySetText(state!, contact, field.FieldId, e.NewTextValue)) invalid.Remove(field.FieldId);
                    else invalid.Add(field.FieldId);
                    Ready();
                };
                Add(entry);
            }
            else
            {
                var options = field.LegalOptions.Where(option => option.IsEnabled && option.Blockers.Count == 0).ToArray();
                var picker = new Picker { IsEnabled = field.IsEditable, AutomationId = "creation-contact-field-" + field.FieldId };
                foreach (var option in options) picker.Items.Add(option.Label);
                picker.SelectedIndex = Array.FindIndex(options, option => option.SerializedValue == draft.Value(state!, contact, field.FieldId));
                picker.SelectedIndexChanged += (_, _) =>
                {
                    bool ok = false;
                    if (picker.SelectedIndex >= 0 && picker.SelectedIndex < options.Length)
                    {
                        var value = options[picker.SelectedIndex].SerializedValue;
                        ok = field.ValueKind == CharacterCreationContactValueKinds.Integer
                            ? int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
                                && draft.TrySetInteger(state!, contact, field.FieldId, number)
                            : bool.TryParse(value, out var flag) && draft.TrySetBoolean(state!, contact, field.FieldId, flag);
                    }
                    if (ok) invalid.Remove(field.FieldId); else invalid.Add(field.FieldId);
                    Ready();
                };
                Add(picker);
            }
        }
        preview.Clicked += async (_, _) =>
        {
            if (!Current()) { RefreshForCurrentDisplay(); return; }
            if (busy || invalid.Count != 0 || draft.ToInput(state!, contact, adding) is not { } input) return;
            await Preview(new(input.ContactId, input.Identity, input.Connection, input.Loyalty,
                input.IsGroup, input.Free, input.Family, input.Blackmail) { ChangeKind = input.ChangeKind });
        };
        Ready(); Add(preview);
        Button(PhoneStrings.Get("Cancel", "Cancel"), "creation-contact-rebase-cancel-edit", ShowContacts);
    }

    private async Task Preview(CharacterCreationContactEdit edit)
    {
        if (!Current()) { RefreshForCurrentDisplay(); return; }
        if (busy) return;
        busy = true;
        Busy("Checking", "Checking contact…");
        try
        {
            var result = await coordinator.PreviewContactsReplacementAsync(display, new(state!.Binding, edit), Current, default);
            if (!Current())
            {
                if (result.Review is { Submitted: false } stale) stale.Cancelled = true;
                RefreshForCurrentDisplay(); return;
            }
            busy = false;
            if (result.Review is not { } prepared || result.Blockers.Count != 0
                || !ReferenceEquals(prepared.Display, display) || prepared.Submitted || prepared.Cancelled)
            {
                if (result.Review is { Submitted: false } refused) refused.Cancelled = true;
                Clear(); Blocked();
                Button(PhoneStrings.Get("Cancel", "Cancel"), "creation-contact-rebase-cancel", ShowContacts);
                return;
            }
            review = prepared;
            var contact = prepared.Preview.Contact;
            Clear();
            Add(NativeTheme.Body(Copy("DraftHelp", "Nothing is saved until you review and confirm the change.")));
            foreach (var operation in contact.WritePlan.Operations)
                Add(NativeTheme.Body($"{Copy("Field." + operation.FieldId, RunnerSessionCoordinator.HumanizeId(operation.FieldId))}: {operation.BeforeValue} → {operation.AfterValue}"));
            Add(NativeTheme.Body($"{Copy("ContactPoints", "Contact points")}: {contact.ContactBudgetBefore.Used} → {contact.ContactBudgetAfter.Used} / {contact.ContactBudgetAfter.Total}"));
            Add(NativeTheme.Body($"{Copy("FriendsInHighPlaces", "Friends in High Places")}: {contact.HighPlacesBudgetBefore.Used} → {contact.HighPlacesBudgetAfter.Used} / {contact.HighPlacesBudgetAfter.Total}"));
            Add(NativeTheme.Body(Copy("Rebase.WholeDraft", "All other character choices remain as reviewed. This saves the complete Creation draft.")));
            var consent = new CheckBox { IsChecked = false, AutomationId = "creation-contact-rebase-consent" };
            Add(NativeTheme.Body(Copy("ConfirmHelp", "I have reviewed these details and costs and want to save this change."))); Add(consent);
            var confirm = NativeTheme.PrimaryButton(Copy("Confirm", "Save contact change"));
            confirm.AutomationId = "creation-contact-rebase-confirm"; confirm.IsEnabled = false;
            consent.CheckedChanged += (_, e) => confirm.IsEnabled = e.Value && Current() && !busy && !prepared.Submitted;
            confirm.Clicked += async (_, _) =>
            {
                if (!Current()) { RefreshForCurrentDisplay(); return; }
                if (!consent.IsChecked || busy || prepared.Submitted || !ReferenceEquals(review, prepared)) return;
                busy = true; confirm.IsEnabled = false;
                Busy("Saving", "Saving contact…");
                try
                {
                    var saved = await coordinator.ConfirmContactsReplacementAsync(prepared, consent.IsChecked, Current, default);
                    // Confirm legitimately advances revision. Admit only its returned
                    // receipt together with the authority-checked current display.
                    var current = coordinator.State;
                    if (saved.Value is { } receipt && saved.Blockers.Count == 0
                        && DisplayCurrent(current) && current.DisplayOwnerContext == display.DisplayOwnerContext
                        && current.WorkspaceId == display.WorkspaceId && current.WorkspaceId == receipt.WorkspaceId
                        && current.ContentRevision == receipt.ContentRevision && current.SavedRevision == receipt.SavedRevision)
                    {
                        completedDisplay = current;
                        Clear(); Add(NativeTheme.Body(Copy("Saved", "Contact change saved.")));
                        displayChanged();
                        return;
                    }
                    if (!RefreshForCurrentDisplay()) return;
                    Clear(); Recovery();
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    if (!RefreshForCurrentDisplay()) return;
                    Clear(); Recovery();
                }
                finally { busy = false; }
            };
            Add(confirm);
            var cancel = NativeTheme.PrimaryButton(PhoneStrings.Get("Cancel", "Cancel"));
            cancel.AutomationId = "creation-contact-rebase-cancel";
            cancel.Clicked += (_, _) =>
            {
                if (!Current()) { RefreshForCurrentDisplay(); return; }
                if (!busy && !prepared.Submitted) { prepared.Cancelled = true; ShowContacts(); }
            };
            Add(cancel);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (!RefreshForCurrentDisplay()) return;
            busy = false;
            Clear(); Blocked();
            Button(PhoneStrings.Get("Cancel", "Cancel"), "creation-contact-rebase-cancel", ShowContacts);
        }
        finally { busy = false; }
    }

    private void Recovery() => Add(NativeTheme.Body(Copy("Rebase.Recovery",
        "The save could not be verified. Open draft recovery for this runner before making another change."), NativeTheme.Danger));
}
