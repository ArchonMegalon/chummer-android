using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

// Draft contains stable IDs only; all eligibility and complete-set review live in Core.
internal sealed class Sr5RunContactsDraft(CharacterRunContactsSnapshot snapshot)
{
    internal Guid RewardId { get; } = snapshot.Plan is { } plan && !snapshot.Completed ? plan.RewardId : Guid.NewGuid();
    internal HashSet<Guid> Selected { get; } = (snapshot.Plan?.ContactIds ?? []).ToHashSet();
    internal Guid[] Selection => Selected.OrderBy(id => id).ToArray();
}

public sealed class Sr5BeforeRunContactsPage : NativePageBase
{
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 16 };
    private CareerSocialEntry _entry;
    private Sr5RunContactsFrame? _frame;
    private Sr5RunContactsDraft? _draft;
    private Sr5RunContactsReview? _review;
    private CancellationTokenSource? _lifetime;
    private Task? _appearanceRead;
    private readonly long _initialAppearance;
    private long _version;
    private bool _working;
    private bool _savedSelectionNeedsReload;
    private string _busyMessage = "Loading…";
    private bool _retry;
    private const string Checking = "Checking saved contact selection…";
    private const string Unconfirmed = "Couldn’t confirm the contact selection. Check again before making changes.";
    private const string LoadFailure = "Contact selection could not be loaded. Reload the saved runner.";
    internal static string SavedRulesNotice => Text("Contact plans require a copy of the rules saved with this runner. You can still manage contacts and record rewards after a run.");
    private string? _message;
    private static string Text(string source) => Sr5CareerFlowStrings.Text(source);

    internal Sr5BeforeRunContactsPage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry) : base(coordinator)
    {
        _entry = entry;
        _initialAppearance = CaptureAppearanceGeneration() + 1;
        Title = Text("Contact selection for this run");
        AutomationId = "sr5-before-run-contact-selection";
        Content = new ScrollView { Content = _body };
    }
    private bool Current() => _lifetime is { IsCancellationRequested: false } && Navigation.ModalStack.Count == 0
        && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    private CancellationToken Token => _lifetime?.Token ?? new CancellationToken(true);
    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        _lifetime?.Cancel(); _lifetime?.Dispose();
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _version++; InvalidateReview(); _appearanceRead = null;
        return EnsureReadAsync();
    }
    internal async Task CompleteInitialNavigationAsync()
    {
        if (!IsCurrentAppearanceGeneration(_initialAppearance)) return;
        await EnsureReadAsync();
        if (Current() && IsCurrentAppearanceGeneration(_initialAppearance))
            await RefreshAfterBackgroundReadAsync(_initialAppearance);
    }
    private Task EnsureReadAsync() => !Current() ? Task.CompletedTask : _appearanceRead ??= RunContactActionAsync(() => ReloadAsync(_savedSelectionNeedsReload, checkPending: true, preserveDraft: true));
    protected override void OnDisappearing()
    {
        _version++; InvalidateReview(); _working = false;
        _lifetime?.Cancel(); _lifetime?.Dispose(); _lifetime = null;
        // Revalidate the draft on return without leaving names or controls on the covered page.
        _body.Clear();
        base.OnDisappearing();
    }
    protected override void Refresh()
    {
        if (!Coordinator.IsRunContactsCurrent(_entry)) { _draft = null; InvalidateReview(); }
        _body.Clear();
        var title = NativeTheme.Title(Text("Contact selection for this run"));
        SemanticProperties.SetHeadingLevel(title, SemanticHeadingLevel.Level1);
        _body.Add(title);
        _body.Add(NativeTheme.Body(Text("Plan which contacts you intend to involve. This does not request a favor, change a contact, or charge money or Karma.")));
        if (!Coordinator.IsRunContactsCurrent(_entry, revision: false))
        { _body.Add(NativeTheme.Body(Text("Reopen the original saved runner and account."))); return; }
        if (_savedSelectionNeedsReload)
        {
            if (_working)
                _body.Add(NativeTheme.LoadingIndicator("run-contacts-loading", Text("Contact selection saved. Refreshing the runner…")));
            else
            {
                _body.Add(NativeTheme.Body(Text("Contact selection saved. Reload the runner to see the updated selection.")));
                AddButton("Reload saved selection", "reload", () => ReloadAsync(true));
            }
            return;
        }
        if (_message is not null) _body.Add(NativeTheme.Body(Text(_message)));
        if (_working)
        {
            // Keep progress visible even when the previous selection was a long, scrolled list.
            _body.Add(NativeTheme.LoadingIndicator("run-contacts-loading", Text(_busyMessage)));
            return;
        }
        if (_frame?.Pending is { } pending)
        {
            if (!Coordinator.IsRunContactsCurrent(_entry))
            {
                AddButton("Reload saved selection", "reload", () => ReloadAsync(true));
                return;
            }
            if (_message is null)
                _body.Add(NativeTheme.Body(Text("Check the original change before reviewing another selection.")));
            AddButton("Check original change", "recover", CheckOriginalAsync, busyMessage: Checking);
            if (_retry && Coordinator.CanRetryRunContacts(_entry, pending)) AddButton("Retry original confirmed selection", "retry", async () =>
            {
                _retry = false;
                var result = await Coordinator.RecoverRunContactsAsync(_frame, true, Current, Token, ShowSavedSelection);
                if (!Current()) return;
                _message = result.Message;
                await ReloadAsync(!result.Applied);
            });
            AddButton("Reload saved selection", "reload", () => ReloadAsync(true));
            return;
        }
        if (_frame is { RequiresSavedRules: true } && Coordinator.IsRunContactsCurrent(_entry))
        {
            InvalidateReview();
            _body.Add(NativeTheme.Body(SavedRulesNotice));
            return;
        }
        if (!Coordinator.IsRunContactsCurrent(_entry) || _frame?.Snapshot is not { } snapshot || _draft is null)
        {
            InvalidateReview();
            if (_message != LoadFailure) _body.Add(NativeTheme.Body(Text(LoadFailure)));
            AddButton("Reload saved selection", "reload", () => ReloadAsync(true));
            return;
        }
        if (_review is { } review)
        {
            _body.Add(NativeTheme.Title(Text("Review complete selection"), 20));
            AddContacts("Selected for this run", review.Selection.Selected);
            AddContacts("Removed from selection", review.Selection.Removed);
            _body.Add(NativeTheme.Body(Text("Confirm saves the full selection, including an empty selection. Cancel review saves nothing.")));
            AddButton("Confirm and save", "confirm", async () =>
            {
                long version = _version;
                _review = null;
                var result = await Coordinator.ConfirmRunContactsAsync(review, () => Current() && version == _version, Token, ShowSavedSelection);
                if (!Current() || version != _version) return;
                _message = result.Message;
                // Applied results already refreshed the owner-bound presenter and
                // shell in FinishRunContactsAsync. Read the new contact snapshot
                // without hydrating the same saved runner a second time.
                // A terminal rejection still needs an explicit saved refresh.
                await ReloadAsync(result.Resolved && !result.Applied, checkPending: !result.Resolved);
            }, primary: true, busyMessage: "Saving contact selection…");
            AddButton("Cancel review", "cancel", () => { InvalidateReview(); _version++; return Task.CompletedTask; });
            return;
        }
        AddContacts(snapshot.Completed ? "Previous run selection" : "Saved selection",
            snapshot.Contacts.Where(contact => snapshot.Plan?.ContactIds.Contains(contact.ContactId) == true).ToArray());
        if (snapshot.OmittedContactCount > 0)
            _body.Add(NativeTheme.Body(Text("Some contacts have no unique saved ID and cannot be selected here.")));
        _body.Add(NativeTheme.Title(Text("Choose contacts"), 20));
        if (snapshot.Contacts.Count == 0) _body.Add(NativeTheme.Body(Text("No contacts available. An empty selection is allowed.")));
        long controlVersion = _version;
        foreach (var contact in snapshot.Contacts)
        {
            bool selected = _draft.Selected.Contains(contact.ContactId);
            var check = new CheckBox { IsChecked = selected, IsEnabled = !_working && (contact.Available || selected),
                AutomationId = "run-contact-" + contact.ContactId.ToString("N"), MinimumHeightRequest = 48, MinimumWidthRequest = 48 };
            SemanticProperties.SetDescription(check, contact.Name + ". " + contact.Role);
            var row = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = GridLength.Star } }, ColumnSpacing = 8 };
            check.CheckedChanged += (_, args) =>
            {
                if (!ReferenceEquals(row.Parent, _body) || _working || !Current()
                    || controlVersion != _version || !Coordinator.IsRunContactsCurrent(_entry)) return;
                if (args.Value && contact.Available) _draft.Selected.Add(contact.ContactId);
                else _draft.Selected.Remove(contact.ContactId);
                _review = null;
                if (!contact.Available) { _version++; Refresh(); }
            };
            var details = new VerticalStackLayout { Spacing = 4 };
            details.Add(NativeTheme.Body(contact.Name));
            details.Add(NativeTheme.Body(contact.Role));
            if (!contact.Available) details.Add(NativeTheme.Body(Text("Unavailable saved contact: remove it to continue.")));
            row.Add(check, 0, 0); row.Add(details, 1, 0); _body.Add(row);
        }
        AddButton("Clear selection", "clear", () => { _draft.Selected.Clear(); _version++; return Task.CompletedTask; });
        AddButton("Review selection", "review", async () =>
        {
            long version = _version;
            var issued = await Coordinator.ReviewRunContactsAsync(_frame, _draft.RewardId, _draft.Selection, Token);
            if (Current() && version == _version) _review = issued;
            else Coordinator.CancelRunContactsReview(issued);
        }, primary: true);
        AddButton("Reload saved selection", "reload", () => ReloadAsync(true));
    }
    private void AddContacts(string heading, IReadOnlyList<CharacterRunContactOption> contacts)
    {
        _body.Add(NativeTheme.FieldLabel(Text(heading)));
        if (contacts.Count == 0) _body.Add(NativeTheme.Body(Text("No contacts selected")));
        foreach (var contact in contacts) _body.Add(NativeTheme.Body(contact.Name + (string.IsNullOrWhiteSpace(contact.Role) ? "" : " · " + contact.Role)));
    }
    private async Task CheckOriginalAsync()
    {
        if (_frame is not { Pending: not null } frame || !Current() || !Coordinator.IsRunContactsCurrent(frame.Entry)) return;
        long version = _version;
        bool StillHere() => Current() && version == _version;
        _retry = false;
        // A missing result can enable a separate, explicit retry. This path only looks up the original request.
        var result = await Coordinator.RecoverRunContactsAsync(frame, retryOriginal: false, StillHere, Token, ShowSavedSelection);
        if (!StillHere() || !Coordinator.IsRunContactsCurrent(frame.Entry, revision: false)) return;
        _message = result.Resolved ? result.Message : Unconfirmed;
        _retry = result.CanRetry;
        if (result.Resolved) await ReloadAsync(!result.Applied);
    }

    private async Task ReloadAsync(bool refreshSaved, bool checkPending = false, bool preserveDraft = false)
    {
        if (!Current() || !Coordinator.IsRunContactsCurrent(_entry, revision: false)) return;
        var previousFrame = _frame;
        var previousDraft = preserveDraft && !refreshSaved && !_savedSelectionNeedsReload
            && previousFrame is { Snapshot: not null, Pending: null }
            && Coordinator.IsRunContactsCurrent(previousFrame.Entry) ? _draft : null;
        // Keep only draft intent during this read. Refresh can still discard it if
        // the binding is invalidated while the read is in flight.
        _version++; InvalidateReview(); _frame = null; _draft = previousDraft; _retry = false;
        long version = _version;
        var frame = await Coordinator.ReloadRunContactsAsync(_entry, refreshSaved, Token);
        if (!Current() || version != _version) return;
        _entry = frame.Entry; _frame = frame; _savedSelectionNeedsReload = false;
        // A same-revision read can still change saved IDs or contact availability.
        bool keepDraft = previousDraft is not null && ReferenceEquals(_draft, previousDraft)
            && previousFrame is { Snapshot: { } previousSnapshot, Pending: null }
            && frame is { Snapshot: { } currentSnapshot, Pending: null }
            && Coordinator.IsRunContactsCurrent(previousFrame.Entry)
            && frame.Entry.Owner == previousFrame.Entry.Owner
            && frame.Entry.Runner.SameSelection(previousFrame.Entry.Runner)
            && frame.Entry.Runner.ContentRevision == previousFrame.Entry.Runner.ContentRevision
            && frame.Entry.Runner.SavedRevision == previousFrame.Entry.Runner.SavedRevision
            && currentSnapshot.WorkspaceId == previousSnapshot.WorkspaceId
            && currentSnapshot.ContentRevision == previousSnapshot.ContentRevision
            && currentSnapshot.Completed == previousSnapshot.Completed
            && currentSnapshot.OmittedContactCount == previousSnapshot.OmittedContactCount
            && currentSnapshot.Plan?.RewardId == previousSnapshot.Plan?.RewardId
            && (currentSnapshot.Plan?.ContactIds ?? []).OrderBy(id => id)
                .SequenceEqual((previousSnapshot.Plan?.ContactIds ?? []).OrderBy(id => id))
            && currentSnapshot.Contacts.OrderBy(contact => contact.ContactId)
                .Select(contact => (contact.ContactId, contact.Name, contact.Role, contact.Available))
                .SequenceEqual(previousSnapshot.Contacts.OrderBy(contact => contact.ContactId)
                    .Select(contact => (contact.ContactId, contact.Name, contact.Role, contact.Available)));
        _draft = frame is { Snapshot: { } snapshot, Pending: null }
            ? (keepDraft ? previousDraft : new(snapshot)) : null;
        if (checkPending && frame.Pending is not null)
        {
            _message = null;
            _busyMessage = Checking;
            Refresh();
            await CheckOriginalAsync();
        }
    }
    private void ShowSavedSelection()
    {
        if (!Current() || !Coordinator.IsRunContactsCurrent(_entry, revision: false)) return;
        _savedSelectionNeedsReload = true;
        _retry = false;
        _frame = null;
        _draft = null;
        Refresh();
    }

    private void AddButton(string label, string id, Func<Task> action, bool primary = false, string busyMessage = "Loading…")
    {
        var button = primary ? NativeTheme.PrimaryButton(Text(label)) : NativeTheme.SecondaryButton(Text(label));
        button.AutomationId = "run-contacts-" + id;
        button.IsEnabled = !_working; button.FontAutoScalingEnabled = true;
        long version = _version;
        button.Clicked += async (_, _) =>
        {
            if (!ReferenceEquals(button.Parent, _body) || _working || version != _version || !Current()) return;
            await RunContactActionAsync(action, busyMessage);
        };
        _body.Add(button);
    }
    private async Task RunContactActionAsync(Func<Task> action, string busyMessage = "Loading…")
    {
        if (_working || !Current()) return;
        long appearance = CaptureAppearanceGeneration();
        _message = null;
        _busyMessage = busyMessage;
        _working = true; Refresh();
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (IsCurrentAppearanceGeneration(appearance))
            {
                InvalidateReview();
                _draft = null;
                _message = _frame?.Pending is null ? LoadFailure : Unconfirmed;
            }
        }
        finally { if (Current() && IsCurrentAppearanceGeneration(appearance)) { _working = false; Refresh(); } }
    }
    private void InvalidateReview()
    { Coordinator.CancelRunContactsReview(_review); _review = null; }
}
