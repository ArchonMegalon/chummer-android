using System.Globalization;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed partial class CareerContactsPage
{
    private CareerContactsActions? _actions;
    private CareerContactsRecovery? _pendingRecovery;
    private CareerContactsDraft? _draft;
    private CareerContactsReview? _review;
    private CancellationTokenSource? _contactsLifetime;
    private string? _message;
    private CareerContactsPending? PendingContactChange => _pendingRecovery?.Pending ?? _actions?.Pending;
    private bool CanDraft => _pendingRecovery is null && _actions is { Pending: null } && _screen is not null;
    private CancellationToken ContactsToken => _contactsLifetime?.Token ?? new CancellationToken(true);

    private bool ContactsPageCurrent(long appearance) => IsCurrentAppearanceGeneration(appearance)
        && IsTopPage() && Coordinator.IsCareerContactsIdentityCurrent(_entry);

    private Button ContactAction(string text, string id, bool enabled, long render, long appearance,
        Func<Task> action, string? pendingText = null)
    {
        var button = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text(text));
        button.AutomationId = id;
        button.IsEnabled = enabled;
        if (!enabled) return button;
        button.Clicked += async (_, _) =>
        {
            if (render != _renderGeneration || !ContactsPageCurrent(appearance)
                || !Coordinator.IsCareerSocialEntryCurrent(_entry)) return;
            await RunAsync(async () =>
            {
                if (render != _renderGeneration || !ContactsPageCurrent(appearance)) return;
                if (pendingText is not null)
                {
                    button.Text = pendingText;
                    button.IsEnabled = false;
                }
                try { await action(); }
                catch (OperationCanceledException) { }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    // No exception text reaches NativePageBase diagnostics: commands contain private details.
                    if (ContactsPageCurrent(appearance))
                    {
                        _message = Sr5CareerFlowStrings.Text("The contact change could not be completed. Check any pending change before trying again.");
                        // A failed preview may never have created a review. Keep entered
                        // values until journal readback establishes whether recovery is needed.
                        _review = null;
                        await ReloadContactsActionsSafelyAsync(appearance);
                    }
                }
                finally
                {
                    if (pendingText is not null && render == _renderGeneration && ContactsPageCurrent(appearance))
                    {
                        button.Text = Sr5CareerFlowStrings.Text(text);
                        button.IsEnabled = Coordinator.IsCareerSocialEntryCurrent(_entry);
                    }
                }
            });
        };
        return button;
    }

    private async Task ReloadContactsActionsSafelyAsync(long appearance)
    {
        _actions = null;
        _pendingRecovery = null;
        var token = ContactsToken;
        bool Current() => !token.IsCancellationRequested && ContactsPageCurrent(appearance)
            && Coordinator.IsCareerSocialEntryCurrent(_entry);
        if (!Current()) return;
        try
        {
            if (_screen is { } screen)
            {
                var actions = await Coordinator.LoadCareerContactsActionsAsync(screen, Current, token);
                if (Current()) _actions = actions;
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException) { }
        if (!Current() || _actions is not null) return;
        try
        {
            var recovery = await Coordinator.LoadCareerContactsRecoveryAsync(_entry, Current, token);
            if (Current())
            {
                _pendingRecovery = recovery;
                if (recovery is not null) _screen = null;
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException) { }
    }

    private async Task PreviewContactChangeAsync(CharacterCareerContactChange change, long appearance)
    {
        if (_actions is not { Pending: null } actions) return;
        var review = await Coordinator.PreviewCareerContactsAsync(actions, change,
            () => ContactsPageCurrent(appearance), ContactsToken);
        if (!ContactsPageCurrent(appearance)) return;
        _review = review;
        if (review is not null) { _draft = null; _message = null; }
        else
        {
            _message = Sr5CareerFlowStrings.Text("This change is unavailable. Reopen the contact and check the editable fields before trying again. No change was saved.");
            await ReloadContactsActionsSafelyAsync(appearance);
            if (PendingContactChange is not null) _draft = null;
        }
    }

    private void RenderContactDraft(long render, long appearance)
    {
        var draft = _draft!;
        _body.Add(NativeTheme.FieldLabel(Sr5CareerFlowStrings.Text(draft.Original is null ? "New contact" : "Edit contact")));
        bool Current() => render == _renderGeneration && ReferenceEquals(_draft, draft)
            && !draft.PreviewPending && ContactsPageCurrent(appearance) && Coordinator.IsCareerSocialEntryCurrent(_entry);
        bool editable = !draft.PreviewPending;
        bool identityEditable = editable && (draft.Original?.IdentityEditable ?? true);
        IdentityField("Name", "name", draft.Identity.Name, value => draft.Identity = draft.Identity with { Name = value });
        IdentityField("Role", "role", draft.Identity.Role, value => draft.Identity = draft.Identity with { Role = value });
        IdentityField("Location", "location", draft.Identity.Location, value => draft.Identity = draft.Identity with { Location = value });
        IdentityField("Notes", "notes", draft.Identity.Notes, value => draft.Identity = draft.Identity with { Notes = value });
        IdentityField("Custom name", "custom-name", draft.Identity.CustomName, value => draft.Identity = draft.Identity with { CustomName = value });
        IdentityField("Metatype", "metatype", draft.Identity.Metatype, value => draft.Identity = draft.Identity with { Metatype = value });
        IdentityField("Gender", "gender", draft.Identity.Gender, value => draft.Identity = draft.Identity with { Gender = value });
        IdentityField("Age", "age", draft.Identity.Age, value => draft.Identity = draft.Identity with { Age = value });
        IdentityField("Contact type", "contact-type", draft.Identity.ContactType, value => draft.Identity = draft.Identity with { ContactType = value });
        IdentityField("Preferred payment", "payment", draft.Identity.PreferredPayment, value => draft.Identity = draft.Identity with { PreferredPayment = value });
        IdentityField("Hobbies / vice", "hobbies", draft.Identity.HobbiesVice, value => draft.Identity = draft.Identity with { HobbiesVice = value });
        IdentityField("Personal life", "personal-life", draft.Identity.PersonalLife, value => draft.Identity = draft.Identity with { PersonalLife = value });
        IdentityField("Group name", "group-name", draft.Identity.GroupName, value => draft.Identity = draft.Identity with { GroupName = value });
        NumberField("Connection", "connection", draft.Connection, draft.Original?.ConnectionEditable ?? true, value => draft.Connection = value);
        NumberField("Loyalty", "loyalty", draft.Loyalty, draft.Original?.LoyaltyEditable ?? true, value => draft.Loyalty = value);
        Flag("Group", "group", draft.IsGroup, draft.Original?.GroupEditable ?? true, value => draft.IsGroup = value);
        Flag("Family", "family", draft.Family, draft.Original?.FamilyEditable ?? true, value => draft.Family = value);
        Flag("Blackmail", "blackmail", draft.Blackmail, draft.Original?.BlackmailEditable ?? true, value => draft.Blackmail = value);
        if (CanDraft)
        {
            _body.Add(ContactAction("Preview change", "sr5-career-contact-preview", editable, render, appearance, async () =>
            {
                if (!int.TryParse(draft.Connection, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
                    || !int.TryParse(draft.Loyalty, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                { _message = Sr5CareerFlowStrings.Text("Enter whole numbers for Connection and Loyalty."); return; }
                var change = draft.ToChange();
                // The review represents this snapshot. Do not accept edits that its
                // completion would silently discard, including from detached inputs.
                draft.PreviewPending = true;
                try
                {
                    Refresh();
                    await PreviewContactChangeAsync(change, appearance);
                }
                finally { draft.PreviewPending = false; }
            }));
        }
        _body.Add(ContactAction("Cancel", "sr5-career-contact-cancel-draft", editable, render, appearance,
            () => { _draft = null; _message = null; return Task.CompletedTask; }));

        void IdentityField(string label, string suffix, string value, Action<string> set)
        {
            _body.Add(NativeTheme.FieldLabel(Sr5CareerFlowStrings.Text(label)));
            var entry = new Entry { Text = value, IsEnabled = identityEditable,
                AutomationId = "sr5-career-contact-draft-" + suffix };
            entry.TextChanged += (_, args) => { if (identityEditable && Current()) set(args.NewTextValue ?? ""); };
            _body.Add(entry);
        }
        void NumberField(string label, string suffix, string value, bool enabled, Action<string> set)
        {
            enabled &= editable;
            _body.Add(NativeTheme.FieldLabel(Sr5CareerFlowStrings.Text(label)));
            var entry = new Entry { Text = value, Keyboard = Keyboard.Numeric, IsEnabled = enabled,
                AutomationId = "sr5-career-contact-draft-" + suffix };
            entry.TextChanged += (_, args) => { if (enabled && Current()) set(args.NewTextValue ?? ""); };
            _body.Add(entry);
        }
        void Flag(string label, string suffix, bool value, bool enabled, Action<bool> set)
        {
            enabled &= editable;
            var check = new CheckBox { IsChecked = value, IsEnabled = enabled,
                AutomationId = "sr5-career-contact-draft-" + suffix };
            check.CheckedChanged += (_, args) => { if (enabled && Current()) set(args.Value); };
            _body.Add(new HorizontalStackLayout { Children = { check, NativeTheme.Body(Sr5CareerFlowStrings.Text(label)) } });
        }
    }

    private void RenderContactReview(long render, long appearance)
    {
        var review = _review!;
        _body.Add(NativeTheme.FieldLabel(Sr5CareerFlowStrings.Text("Review contact change")));
        ShowContactQuote(review.Preview.Quote);
        _body.Add(ContactAction("Confirm and save", "sr5-career-contact-confirm", true, render, appearance, async () =>
        {
            var result = await Coordinator.ConfirmCareerContactsAsync(review,
                () => ContactsPageCurrent(appearance), ContactsToken);
            if (!ContactsPageCurrent(appearance)) return;
            _review = null;
            await ApplyContactResolutionAsync(result, appearance);
        }, pendingText: PhoneStrings.Get("SavingRunnerSync", "Saving runner…")));
        _body.Add(ContactAction("Cancel change", "sr5-career-contact-cancel-review", true, render, appearance, async () =>
        {
            bool canceled = await Coordinator.CancelCareerContactsReviewAsync(review, () => ContactsPageCurrent(appearance), ContactsToken);
            if (!ContactsPageCurrent(appearance)) return;
            _review = null;
            _message = canceled ? Sr5CareerFlowStrings.Text("Contact change canceled.") : Sr5CareerFlowStrings.Text("The review could not be canceled. Check any pending change.");
            await ReloadContactsActionsSafelyAsync(appearance);
        }));
    }

    private void RenderContactRecovery(long render, long appearance)
    {
        var actions = _actions;
        var recovery = _pendingRecovery;
        bool confirmed = PendingContactChange!.Command.ExplicitlyConfirmed;
        _body.Add(NativeTheme.Body(confirmed
            ? Sr5CareerFlowStrings.Text("A contact change is pending. Check its result before making another change.")
            : Sr5CareerFlowStrings.Text("An earlier review was not confirmed. Discard it before starting another change."), NativeTheme.Muted));
        _body.Add(ContactAction(confirmed ? "Check contact change" : "Discard unconfirmed review",
            "sr5-career-contact-recover", true, render, appearance, async () =>
        {
            var result = recovery is not null
                ? await Coordinator.RecoverCareerContactsAsync(recovery,
                    () => ContactsPageCurrent(appearance), ContactsToken)
                : await Coordinator.RecoverCareerContactsAsync(actions!,
                    () => ContactsPageCurrent(appearance), ContactsToken);
            if (ContactsPageCurrent(appearance)) await ApplyContactResolutionAsync(result, appearance);
        }, pendingText: Sr5CareerFlowStrings.Text("Checking…")));
    }

    private async Task ApplyContactResolutionAsync(CareerContactsResolution? result, long appearance)
    {
        if (result is null || result.Status == CareerContactsStatus.Pending)
        {
            _message = Sr5CareerFlowStrings.Text("The contact change is still pending. Check its result again when available.");
            if (result is not null && result.Entry != _entry && ContactsPageCurrent(appearance)
                && Coordinator.IsCareerSocialEntryCurrent(result.Entry))
            {
                _entry = result.Entry;
                await ReloadSavedContactsAsync(appearance);
            }
            else await ReloadContactsActionsSafelyAsync(appearance);
            return;
        }
        _entry = result.Entry;
        _message = result.Status == CareerContactsStatus.Saved
            ? Sr5CareerFlowStrings.Format("Contact change saved. Karma change: {0}; nuyen change: {1}.",
                result.Receipt!.Quote.KarmaDelta.ToString(CultureInfo.CurrentCulture),
                result.Receipt.Quote.NuyenDelta.ToString(CultureInfo.CurrentCulture))
            : Sr5CareerFlowStrings.Text("No contact change was applied.");
        await ReloadSavedContactsAsync(appearance);
    }

    private static string ContactFlagText(bool value) => Sr5CareerFlowStrings.Text(value ? "True" : "False");

    private void ShowContactQuote(CharacterCareerContactsQuote quote)
    {
        ShowState("Before", quote.Before, quote.Before is null ? null : quote.AuthorityBefore);
        ShowState("After", quote.After, quote.AuthorityAfter);
        _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Karma change: {0}; nuyen change: {1}.",
            quote.KarmaDelta.ToString(CultureInfo.CurrentCulture), quote.NuyenDelta.ToString(CultureInfo.CurrentCulture))));
        foreach (var effect in quote.Effects)
            _body.Add(NativeTheme.Body($"{effect.ImprovementType}: {effect.Value}", NativeTheme.Muted));

        void ShowState(string label, CharacterCareerContactState? state, CharacterContactEditSemantics? authority)
        {
            _body.Add(NativeTheme.FieldLabel(Sr5CareerFlowStrings.Text(label)));
            if (state is null) { _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("No contact"))); return; }
            var identity = state.Identity;
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("{0}: {1}\nRole: {2}\nLocation: {3}\nNotes: {4}",
                state.EntityType, identity.Name, identity.Role, identity.Location, identity.Notes)));
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Custom name: {0}\nMetatype: {1}\nGender: {2}\nAge: {3}\nContact type: {4}\nPreferred payment: {5}\nHobbies / vice: {6}\nPersonal life: {7}\nGroup name: {8}",
                identity.CustomName, identity.Metatype, identity.Gender, identity.Age, identity.ContactType,
                identity.PreferredPayment, identity.HobbiesVice, identity.PersonalLife, identity.GroupName)));
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Saved Connection: {0}; Loyalty: {1}; group: {2}; free: {3}; family: {4}; blackmail: {5}.",
                state.Connection.ToString(CultureInfo.CurrentCulture), state.Loyalty.ToString(CultureInfo.CurrentCulture),
                ContactFlagText(state.IsGroup), ContactFlagText(state.Free), ContactFlagText(state.Family), ContactFlagText(state.Blackmail))));
            if (authority is not null)
                _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Effective Connection: {0}; Loyalty: {1}; group: {2}; free: {3}; family: {4}; blackmail: {5}.",
                    authority.Connection.ToString(CultureInfo.CurrentCulture), authority.Loyalty.ToString(CultureInfo.CurrentCulture),
                    ContactFlagText(authority.IsGroup), ContactFlagText(authority.Free), ContactFlagText(authority.Family), ContactFlagText(authority.Blackmail)), NativeTheme.Muted));
        }
    }
}
