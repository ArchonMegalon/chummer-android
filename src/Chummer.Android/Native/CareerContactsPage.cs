using System.Globalization;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

/// <summary>Saved Career contacts and Core-authorized, explicitly confirmed changes.</summary>
public sealed partial class CareerContactsPage : NativePageBase
{
    private CareerSocialEntry _entry;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40), Spacing = 14
    };
    private readonly VerticalStackLayout _footer = new() { Padding = new Thickness(20, 0, 20, 20) };
    private bool _closing;
    private CareerContactsScreen? _screen;
    private long _renderGeneration;
    private readonly long _initialNavigationAppearance;
    private long _readAppearance;
    private Task? _appearanceRead;

    internal CareerContactsPage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry)
        : base(coordinator)
    {
        _entry = entry;
        _initialNavigationAppearance = CaptureAppearanceGeneration() + 1;
        Title = Sr5CareerFlowStrings.Text("Career · Contacts");
        AutomationId = "sr5-career-contacts-page";
        var layout = new Grid
        {
            RowDefinitions = { new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) }
        };
        layout.Add(new ScrollView { Content = _body }, 0, 0);
        layout.Add(_footer, 0, 1);
        Content = layout;
    }

    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        _screen = null;
        _actions = null;
        _pendingRecovery = null;
        _draft = null;
        _review = null;
        _contactsLifetime?.Cancel();
        _contactsLifetime?.Dispose();
        _contactsLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _readAppearance = CaptureAppearanceGeneration();
        _appearanceRead = null;
        return EnsureAppearanceReadAsync(_readAppearance);
    }

    // PushAsync can invoke OnAppearing before this page is the stack top. Only
    // that first appearance may consume its completion; returns load normally.
    internal async Task CompleteInitialNavigationAsync()
    {
        long appearance = _initialNavigationAppearance;
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        // The Career menu holds its action gate until this callback returns.
        // On Close, release that waiter even if Core is still finishing its read.
        var token = ContactsToken;
        var read = EnsureAppearanceReadAsync(appearance);
        try
        {
            await read.WaitAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _ = read.ContinueWith(static failed => { _ = failed.Exception; },
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return;
        }
        if (!token.IsCancellationRequested && IsCurrentAppearanceGeneration(appearance) && IsTopPage()
            && Coordinator.IsCareerSocialEntryCurrent(_entry))
            await RefreshAfterBackgroundReadAsync(appearance);
    }

    private Task EnsureAppearanceReadAsync(long appearance)
    {
        if (appearance != _readAppearance || !IsCurrentAppearanceGeneration(appearance)
            || !IsTopPage()
            || _contactsLifetime is not { IsCancellationRequested: false } lifetime)
            return Task.CompletedTask;
        // Appearance and navigation completion share one read, even when it is pending.
        if (_appearanceRead is not null) return _appearanceRead;
        if (!TryRecaptureSavedContactsEntry(appearance)) return Task.CompletedTask;
        var read = ReadAppearanceAsync(appearance, lifetime.Token);
        _appearanceRead = read;
        if (!read.IsCompleted) Refresh();
        return read;
    }

    private bool TryRecaptureSavedContactsEntry(long appearance)
    {
        if (!ContactsPageCurrent(appearance)) return false;
        if (Coordinator.IsCareerSocialEntryCurrent(_entry)) return true;
        // A departed save callback stays retired. Only a new appearance may
        // adopt a clean saved revision on the original owner/activation.
        if (Coordinator.CaptureCareerSocialEntry() is not { } saved
            || saved.Owner != _entry.Owner || !saved.Runner.SameSelection(_entry.Runner)
            || !ContactsPageCurrent(appearance) || !Coordinator.IsCareerSocialEntryCurrent(saved))
            return false;
        _entry = saved;
        _message = null;
        return true;
    }

    private async Task ReadAppearanceAsync(long appearance, CancellationToken cancellationToken)
    {
        bool Current() => !cancellationToken.IsCancellationRequested
            && IsCurrentAppearanceGeneration(appearance) && IsTopPage()
            && Coordinator.IsCareerSocialEntryCurrent(_entry);
        try
        {
            var screen = await Coordinator.LoadCareerContactsAsync(_entry, Current, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!Current()) return;
            _screen = screen;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (Current()) _screen = null;
        }
        // A failed or throwing projection read must not hide durable recovery.
        // This path needs only a clean current entry, including on a fresh page.
        if (Current()) await ReloadContactsActionsSafelyAsync(appearance);
    }

    protected override void OnDisappearing()
    {
        _contactsLifetime?.Cancel();
        _draft = null;
        _review = null;
        _actions = null;
        _pendingRecovery = null;
        _screen = null;
        _body.Clear();
        _footer.Clear();
        ++_renderGeneration;
        base.OnDisappearing();
    }

    private async Task ReloadSavedContactsAsync(long appearance)
    {
        if (_appearanceRead is { IsCompleted: false } || !ContactsPageCurrent(appearance)
            || !Coordinator.IsCareerSocialEntryCurrent(_entry)) return;
        _screen = null;
        _actions = null;
        _pendingRecovery = null;
        var read = ReadAppearanceAsync(appearance, ContactsToken);
        _appearanceRead = read;
        if (!read.IsCompleted) Refresh();
        await read;
    }

    protected override void Refresh()
    {
        long render = ++_renderGeneration;
        long appearance = CaptureAppearanceGeneration();
        _body.Clear();
        _body.Add(NativeTheme.Title(Title));
        RenderClose(render, appearance);
        bool sameSelection = Coordinator.IsCareerContactsIdentityCurrent(_entry);
        if (!sameSelection || !Coordinator.IsCareerSocialEntryCurrent(_entry)
            || _screen is { } stale && !Coordinator.IsCareerContactsScreenCurrent(stale))
        {
            _screen = null;
            _actions = null;
            _pendingRecovery = null;
            _draft = null;
            _review = null;
            _message = null;
        }
        if (!sameSelection)
        {
            AddNotice(PhoneStrings.Get("CareerContactsChanged",
                "The runner or account changed. Close this page and reopen Contacts to see the current list."),
                "sr5-career-contacts-runner-changed");
            return;
        }
        // A retained draft cannot conceal durable recovery after an uncertain preview.
        if (PendingContactChange is not null) _draft = null;
        if (_message is not null) AddNotice(_message, "sr5-career-contacts-status");
        if (_actions is null && _pendingRecovery is null)
        {
            if (_appearanceRead is { IsCompleted: false })
            {
                _body.Add(new ActivityIndicator { IsRunning = true, AutomationId = "sr5-career-contacts-loading" });
                return;
            }
            AddNotice(Sr5CareerFlowStrings.Text("Contact changes are unavailable. Viewing contacts does not change your runner."),
                "sr5-career-contacts-mutations-unavailable");
            if (Coordinator.IsCareerSocialEntryCurrent(_entry))
                _body.Add(ContactAction("Reload contacts", "sr5-career-contacts-reload", true, render, appearance,
                    () => ReloadSavedContactsAsync(appearance)));
        }

        if (_review is not null) { RenderContactReview(render, appearance); return; }
        if (_draft is not null) { RenderContactDraft(render, appearance); return; }
        if (PendingContactChange is not null) RenderContactRecovery(render, appearance);
        if (CanDraft)
            _body.Add(ContactAction("Add contact", "sr5-career-contacts-add", true,
                render, appearance, () => { _draft = new(null); _message = null; return Task.CompletedTask; }));

        if (_screen is not { } screen)
        {
            AddNotice(Sr5CareerFlowStrings.Text("The saved contact list is unavailable."),
                "sr5-career-contacts-unavailable");
        }
        else if (screen.Section.Contacts.Count == 0)
        {
            AddNotice(Sr5CareerFlowStrings.Text("This runner has no saved contacts."), "sr5-career-contacts-empty");
        }
        else
        {
            for (int index = 0; index < screen.Section.Contacts.Count; index++)
                AddContact(screen.Section.Contacts[index], index);
        }
    }

    private void RenderClose(long render, long appearance)
    {
        _footer.Clear();
        var close = NativeTheme.SecondaryButton(PhoneStrings.Get("CommonClose", "Close"));
        close.AutomationId = "sr5-career-contacts-close";
        close.Clicked += async (_, _) =>
        {
            // Leaving the visible page needs no access to the previously selected runner.
            if (_closing || render != _renderGeneration || !IsCurrentAppearanceGeneration(appearance) || !IsTopPage())
                return;
            _closing = true;
            try { await Navigation.PopAsync(); }
            finally { _closing = false; }
        };
        _footer.Add(close);
    }

    private bool IsTopPage() => Navigation.ModalStack.Count == 0
        && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private void AddContact(CharacterContactSummary contact, int index)
    {
        string suffix = index.ToString(CultureInfo.InvariantCulture);
        var card = new VerticalStackLayout { Spacing = 8, AutomationId = "sr5-career-contact-" + suffix };
        card.Add(NativeTheme.FieldLabel(string.IsNullOrWhiteSpace(contact.Name)
            ? Sr5CareerFlowStrings.Text("Unnamed contact") : contact.Name));
        AddDetail(contact.CustomName);
        AddDetail(contact.Role);
        AddDetail(contact.Location);
        if (contact.EditSemanticsExact)
        {
            var connection = NativeTheme.Body(Sr5CareerFlowStrings.Format("Connection: {0}",
                contact.Connection.ToString(CultureInfo.CurrentCulture)), NativeTheme.Muted);
            connection.AutomationId = "sr5-career-contact-connection-" + suffix;
            card.Add(connection);
            var loyalty = NativeTheme.Body(Sr5CareerFlowStrings.Format("Loyalty: {0}",
                contact.Loyalty.ToString(CultureInfo.CurrentCulture)), NativeTheme.Muted);
            loyalty.AutomationId = "sr5-career-contact-loyalty-" + suffix;
            card.Add(loyalty);
        }
        else
        {
            var unavailable = NativeTheme.Body(Sr5CareerFlowStrings.Text("This contact's ratings could not be verified."), NativeTheme.Muted);
            unavailable.AutomationId = "sr5-career-contact-ratings-unavailable-" + suffix;
            card.Add(unavailable);
        }
        if (contact.EditSemanticsExact && contact.IsGroup)
            card.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("Group contact"), NativeTheme.Muted));
        AddDetail(contact.GroupName);
        AddDetail(contact.Notes);
        bool target = contact.EditSemanticsExact && Guid.TryParse(contact.Guid, out var id) && id != Guid.Empty;
        long render = _renderGeneration;
        long appearance = CaptureAppearanceGeneration();
        // Projection flags only shape the draft. A successful Core preview is still required.
        if (CanDraft && target)
        {
            card.Add(ContactAction("Edit contact", "sr5-career-contact-edit-" + suffix, true,
                render, appearance, () => { _draft = new(contact); _message = null; return Task.CompletedTask; }));
            if (contact.CanDelete)
                card.Add(ContactAction("Remove contact", "sr5-career-contact-remove-" + suffix, true,
                    render, appearance, () => PreviewContactChangeAsync(new(Guid.Parse(contact.Guid), CharacterCareerContactChangeKind.Remove), appearance)));
        }
        _body.Add(NativeTheme.Card(card));

        void AddDetail(string value)
        {
            if (!string.IsNullOrWhiteSpace(value)) card.Add(NativeTheme.Body(value, NativeTheme.Muted));
        }
    }

    private void AddNotice(string text, string id)
    {
        var notice = NativeTheme.Body(text, NativeTheme.Muted);
        notice.AutomationId = id;
        _body.Add(notice);
    }
}
