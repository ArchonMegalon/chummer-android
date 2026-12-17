using System.Globalization;
using static Chummer.Android.Native.Sr5CareerFlowStrings;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

/// <summary>
/// Phone-owned manual intake for an exact completed-run proposal. Every value
/// remains inert until the host source binds it to the clean saved workspace,
/// preflights it through Core and durably verifies the canonical proposal.
/// </summary>
public sealed class Sr5AfterRunManualProposalPage : NativePageBase
{
    private readonly CharacterWorkspaceId _workspaceId;
    private readonly Sr5AfterRunInjuriesView _injuries;
    private long _workspaceRevision;
    private readonly Entry _runTitle;
    private readonly CheckBox _runCompleted;
    private readonly Entry _currentHeat;
    private readonly Entry _heatDelta;
    private readonly Entry _streetCredDelta;
    private readonly Entry _notorietyDelta;
    private readonly Entry _publicAwarenessDelta;
    private readonly Entry _maximumHeat;
    private readonly Entry _maximumReputation;
    private readonly Entry _maximumConnection;
    private readonly Entry _maximumLoyalty;
    private readonly Entry _karmaPerContactPoint;
    private readonly Picker _allowRewardContacts;
    private readonly Picker _allowPurchasedContacts;
    private readonly Picker _calculatePublicAwareness;
    private readonly Entry _contactName;
    private readonly Entry _contactRole;
    private readonly Entry _contactLocation;
    private readonly Entry _contactConnection;
    private readonly Entry _contactLoyalty;
    private readonly Picker _contactKind;
    private readonly Label _contactsSummary;
    private readonly VerticalStackLayout _contactRows = new() { Spacing = 10 };
    private readonly Button _addContact;
    private long _contactsRenderVersion;
    private readonly Editor _gmReason;
    private readonly CheckBox _gmApproved;
    private readonly Editor _ownerReason;
    private readonly CheckBox _ownerApproved;
    private readonly Label _status;
    private readonly Button _publish;
    private readonly Label _proposalProgress = NativeTheme.Body(string.Empty, NativeTheme.Muted);
    private readonly ActivityIndicator _proposalActivity = NativeTheme.WithColors(new ActivityIndicator
    {
        AutomationId = "sr5-after-run-entry-proposal-working",
        Color = NativeTheme.Success,
        IsVisible = false
    }, ActivityIndicator.ColorProperty);
    private string? _proposalOperationText;
    private readonly List<CharacterAfterRunContactProposal> _contacts = [];
    private Sr5AfterRunGuidedSelection? _selection;
    private Sr5AfterRunGuidedDraft? _draft;
    private Sr5AfterRunRewardPhoneModel? _rewardChild;
    private Sr5AfterRunRewardWizardPage? _rewardChildPage;
    private readonly Picker _receipt = NativeTheme.WithColors(new Picker
    {
        AutomationId = "sr5-after-run-entry-receipt", Title = Text("Choose a recorded reward"),
        BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text, TitleColor = NativeTheme.Muted
    }, VisualElement.BackgroundColorProperty, Picker.TextColorProperty, Picker.TitleColorProperty);
    private readonly Label _runnerName = NativeTheme.Body(Text("Saved runner"), NativeTheme.Text);
    private readonly Label _rewardSummary = NativeTheme.Body(Text("Loading saved rewards…"), NativeTheme.Muted);
    private readonly Label _savedSync = NativeTheme.Body(string.Empty, NativeTheme.Muted);
    private readonly DatePicker _date = NativeTheme.WithColors(new DatePicker
    {
        AutomationId = "sr5-after-run-entry-date", Date = DateTime.Today,
        BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text
    }, VisualElement.BackgroundColorProperty, DatePicker.TextColorProperty);
    private readonly TimePicker _time = NativeTheme.WithColors(new TimePicker
    {
        AutomationId = "sr5-after-run-entry-time", Time = DateTime.Now.TimeOfDay,
        BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text
    }, VisualElement.BackgroundColorProperty, TimePicker.TextColorProperty);
    private readonly Picker _offset = NativeTheme.WithColors(new Picker
    {
        AutomationId = "sr5-after-run-entry-offset", Title = Text("Choose the time offset"),
        BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text, TitleColor = NativeTheme.Muted
    }, VisualElement.BackgroundColorProperty, Picker.TextColorProperty, Picker.TitleColorProperty);
    private IReadOnlyList<TimeSpan> _offsets = [];
    private readonly Entry _gmName;
    private readonly Entry _ownerName;
    private readonly VerticalStackLayout[] _steps = [new() { Spacing = 14 }, new() { Spacing = 14 }, new() { Spacing = 14 }, new() { Spacing = 14 }];
    private readonly Label _progress = NativeTheme.Body("", NativeTheme.Muted);
    private readonly Label _loadProgress = NativeTheme.Body(Text("Loading saved rewards…"), NativeTheme.Muted);
    private readonly Button _previous = NativeTheme.SecondaryButton(Text("Previous"));
    private readonly Button _next = NativeTheme.PrimaryButton(Text("Next"));
    private readonly Button _reloadRewards = NativeTheme.SecondaryButton(Text("Reload recorded rewards"));
    private readonly Button _savedReceipt = NativeTheme.SecondaryButton(PhoneStrings.Get("AfterRunViewSavedReceipt", "View last saved settlement"));
    private readonly Button _recordReward = NativeTheme.SecondaryButton(Text("Record or recover a local reward"));
    private int _step;
    private bool _ready, _busy, _seeded, _loading, _completionEdited, _seeding;
    private Guid _pendingContactId = Guid.NewGuid();
    private CancellationTokenSource? _lifetime;

    public Sr5AfterRunManualProposalPage(
        RunnerSessionCoordinator coordinator,
        CharacterWorkspaceId workspaceId,
        long workspaceRevision) : base(coordinator)
    {
        if (!coordinator.CanEnterManualAfterRunProposal(workspaceId, workspaceRevision))
        {
            throw new InvalidOperationException(
                "Manual After Run entry requires the composed host authority and exact clean saved runner revision.");
        }
        _workspaceId = workspaceId;
        _workspaceRevision = workspaceRevision;
        Title = Text("Enter run result");
        AutomationId = Sr5CareerWizardRoutes.AfterRunEnter;
        _selection = coordinator.CaptureGuidedAfterRunSelection(workspaceId, workspaceRevision);
        VerticalStackLayout shell = Sr5AfterRunSettlementWizardPage.Body();
        shell.Add(NativeTheme.Eyebrow(Text("SR5 Career · After Run")));
        shell.Add(NativeTheme.Title(Text("Settle a completed run")));
        shell.Add(NativeTheme.Body(WizardStrings.Get("AfterRun.Settlement.Intro", "Choose a saved reward and record consequences and policy. Review all changes before confirming; rewards cannot be credited twice."), NativeTheme.Muted));
        _injuries = new(coordinator,
            () => !_busy && !_loading && _draft?.Dispatched is null
                && _rewardChild?.HasRetainedIntent != true
                && Coordinator.IsGuidedAfterRunSelectionCurrent(_selection)
                && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this),
            RunAsync, page => Navigation.PushAsync(page));
        shell.Add(_injuries);
        shell.Add(_progress);
        _loadProgress.AutomationId = "sr5-after-run-entry-loading";
        SemanticProperties.SetDescription(_loadProgress, Text("Loading saved rewards…"));
        shell.Add(_loadProgress);
        foreach (var section in _steps) shell.Add(section);
        VerticalStackLayout body = _steps[0];
        body.Add(NativeTheme.Title(Text("1 · Completed run and recorded reward"), 20));
        body.Add(NativeTheme.Body(Text("Local receipts prove a recorded award or no-award decision. They do not verify an external run, campaign membership or GM approval."), NativeTheme.Muted));
        _runnerName.AutomationId = "sr5-after-run-entry-runner";
        body.Add(_runnerName);
        SemanticProperties.SetDescription(_receipt, Text("Choose a recorded reward"));
        body.Add(_receipt);
        _rewardSummary.AutomationId = "sr5-after-run-entry-reward-summary";
        body.Add(NativeTheme.Card(_rewardSummary));
        _savedSync.AutomationId = "sr5-after-run-entry-saved-sync";
        body.Add(_savedSync);
        _savedReceipt.AutomationId = "sr5-after-run-entry-saved-receipt";
        _savedReceipt.Clicked += async (_, _) => await RunAsync(OpenSavedReceiptAsync);
        body.Add(_savedReceipt);
        _reloadRewards.AutomationId = "sr5-after-run-entry-reload";
        _reloadRewards.Clicked += async (_, _) => await RunAsync(LoadRewardsAsync);
        body.Add(_reloadRewards);
        _receipt.SelectedIndexChanged += (_, _) => SelectReward();
        _recordReward.AutomationId = "sr5-after-run-entry-record-reward";
        _recordReward.Clicked += async (_, _) => await RunAsync(OpenRewardAsync);
        body.Add(NativeTheme.Body(Text("If a completed result is held elsewhere, use the existing saved-runner sync/import workflow first, then reopen After Run. A title or hash is not a reward receipt."), NativeTheme.Muted));
        _runTitle = AddText(body, Text("Run title"), "sr5-after-run-entry-title", Text("Completed run"), CharacterAfterRunSettlementRules.MaximumTextLength);
        body.Add(NativeTheme.FieldLabel(Text("Run completed on (device time zone)")));
        SemanticProperties.SetDescription(_date, Text("Run completion date"));
        SemanticProperties.SetDescription(_time, Text("Run completion time"));
        SemanticProperties.SetDescription(_offset, Text("Choose the time offset"));
        body.Add(_date); body.Add(_time); body.Add(_offset);
        _date.DateSelected += (_, _) => { if (_ready && !_seeding) _completionEdited = true; RefreshOffsets(); Changed(); };
        _time.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(TimePicker.Time)) { if (_ready && !_seeding) _completionEdited = true; RefreshOffsets(); Changed(); } };
        _offset.SelectedIndexChanged += (_, _) => Changed();
        _runCompleted = AddCheck(
            body,
            Text("I confirm this run is completed"),
            "sr5-after-run-entry-completed");

        body = _steps[1];
        body.Add(NativeTheme.Title("2 · Consequences and contacts", 20));
        body.Add(NativeTheme.Body("Enter the GM's changes, including zero for unchanged values. Core checks the campaign policy and remaining Karma in the final review.", NativeTheme.Muted));
        _currentHeat = AddNumber(body, "Heat now (confirm with your GM)", "sr5-after-run-entry-current-heat", signed: false);
        _heatDelta = AddNumber(body, "Heat change (+ / −)", "sr5-after-run-entry-heat-delta", signed: true);
        _streetCredDelta = AddNumber(body, "Street Cred change (+ / −)", "sr5-after-run-entry-street-cred-delta", signed: true);
        _notorietyDelta = AddNumber(body, "Notoriety change (+ / −)", "sr5-after-run-entry-notoriety-delta", signed: true);
        _publicAwarenessDelta = AddNumber(body, "Public Awareness change (+ / −)", "sr5-after-run-entry-public-awareness-delta", signed: true);

        body.Add(NativeTheme.Title("Contact proposals", 20));
        body.Add(NativeTheme.Body(
            "Add zero or more contacts. Only contacts visible in the list below are included in the approved proposal.",
            NativeTheme.Muted));
        _contactName = AddText(body, "Contact name", "sr5-after-run-entry-contact-name", "Name", CharacterAfterRunSettlementRules.MaximumTextLength);
        _contactRole = AddText(body, "Contact role", "sr5-after-run-entry-contact-role", "Role", CharacterAfterRunSettlementRules.MaximumTextLength);
        _contactLocation = AddText(body, "Contact location", "sr5-after-run-entry-contact-location", "Location", CharacterAfterRunSettlementRules.MaximumTextLength);
        _contactConnection = AddNumber(body, "Connection", "sr5-after-run-entry-contact-connection", signed: false);
        _contactLoyalty = AddNumber(body, "Loyalty", "sr5-after-run-entry-contact-loyalty", signed: false);
        body.Add(NativeTheme.FieldLabel("Contact origin"));
        _contactKind = NativeTheme.WithColors(new Picker
        {
            AutomationId = "sr5-after-run-entry-contact-kind",
            Title = "Contact origin",
            ItemsSource = new[] { "Run reward", "Karma purchase" },
            SelectedIndex = -1,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text,
            TitleColor = NativeTheme.Muted
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty, Picker.TitleColorProperty);
        _contactKind.SelectedIndexChanged += (_, _) => Changed();
        body.Add(_contactKind);
        _addContact = NativeTheme.SecondaryButton("Add contact");
        _addContact.AutomationId = "sr5-after-run-entry-contact-add";
        _addContact.Clicked += (_, _) => AddContact();
        body.Add(_addContact);
        _contactsSummary = NativeTheme.Body(Text("No contacts added."), NativeTheme.Muted);
        _contactsSummary.AutomationId = "sr5-after-run-entry-contacts-summary";
        body.Add(_contactsSummary);
        body.Add(_contactRows);

        body = _steps[2];
        body.Add(NativeTheme.Title("3 · Campaign policy", 20));
        body.Add(NativeTheme.Body("Enter the campaign limits agreed with your GM. These settings apply to this run result.", NativeTheme.Muted));
        _maximumHeat = AddNumber(body, "Maximum Heat", "sr5-after-run-entry-maximum-heat", signed: false);
        _maximumReputation = AddNumber(body, "Maximum reputation", "sr5-after-run-entry-maximum-reputation", signed: false);
        _maximumConnection = AddNumber(body, "Maximum contact Connection", "sr5-after-run-entry-maximum-connection", signed: false);
        _maximumLoyalty = AddNumber(body, "Maximum contact Loyalty", "sr5-after-run-entry-maximum-loyalty", signed: false);
        _karmaPerContactPoint = AddNumber(body, "Karma per purchased contact point", "sr5-after-run-entry-contact-karma-rate", signed: false);
        _allowRewardContacts = AddSwitch(body, "Allow run-reward contacts", "sr5-after-run-entry-allow-reward-contacts");
        _allowPurchasedContacts = AddSwitch(body, "Allow Karma-purchased contacts", "sr5-after-run-entry-allow-purchased-contacts");
        _calculatePublicAwareness = AddSwitch(body, "Calculate Public Awareness from reputation", "sr5-after-run-entry-calculate-awareness");

        body = _steps[3];
        body.Add(NativeTheme.Title("4 · Named local approvals", 20));
        body.Add(NativeTheme.Body("These are local attestations by the named people. The app cannot verify their identity or campaign role. Do not enter a remote approval that you have not obtained. Core reviews the same complete proposal after both people approve it.", NativeTheme.Muted));
        body.Add(NativeTheme.Title("GM approval", 20));
        _gmName = AddText(body, "GM name", "sr5-after-run-entry-gm-name", "Name of the approving GM", CharacterAfterRunSettlementRules.MaximumTextLength);
        body.Add(NativeTheme.FieldLabel("GM review reason / note"));
        _gmReason = NativeTheme.TextArea("sr5-after-run-entry-gm-reason", string.Empty, "Optional bounded note");
        _gmReason.MaxLength = CharacterAfterRunSettlementRules.MaximumTextLength;
        _gmReason.TextChanged += (_, _) => Changed();
        body.Add(_gmReason);
        _gmApproved = AddCheck(
            body,
            "As the named GM, I approve this exact run result and policy",
            "sr5-after-run-entry-gm-approved");

        body.Add(NativeTheme.Title("Character-owner approval", 20));
        _ownerName = AddText(body, "Character owner name", "sr5-after-run-entry-owner-name", "Name of the approving owner", CharacterAfterRunSettlementRules.MaximumTextLength);
        body.Add(NativeTheme.FieldLabel("Owner review reason / note"));
        _ownerReason = NativeTheme.TextArea("sr5-after-run-entry-owner-reason", string.Empty, "Optional bounded note");
        _ownerReason.MaxLength = CharacterAfterRunSettlementRules.MaximumTextLength;
        _ownerReason.TextChanged += (_, _) => Changed();
        body.Add(_ownerReason);
        _ownerApproved = AddCheck(
            body,
            "As the named character owner, I approve this exact run result",
            "sr5-after-run-entry-owner-approved");

        _status = NativeTheme.Body(
            "Select a recorded reward to begin. Nothing changes until the final Core review is confirmed.",
            NativeTheme.Muted);
        _status.AutomationId = "sr5-after-run-entry-status";
        shell.Add(_status);
        // Kept outside the stale form so the original child remains reachable
        // after an uncertain outcome or a canceled saved-read refresh.
        shell.Add(_recordReward);
        _publish = NativeTheme.PrimaryButton(Text("Review run consequences"));
        _publish.AutomationId = "sr5-after-run-entry-publish";
        _publish.Clicked += async (_, _) => await RunAsync(PublishAsync);
        shell.Add(_previous); shell.Add(_next); shell.Add(_publish);
        _proposalProgress.AutomationId = "sr5-after-run-entry-proposal-progress";
        shell.Add(_proposalActivity);
        shell.Add(_proposalProgress);
        _previous.AutomationId = "sr5-after-run-entry-previous";
        _next.AutomationId = "sr5-after-run-entry-next";
        _previous.Clicked += (_, _) => { _step = Math.Max(0, _step - 1); RefreshStepFeedback(); RefreshEnabledState(); };
        _next.Clicked += (_, _) => { if (!_busy && StageComplete(out _)) _step = Math.Min(3, _step + 1); RefreshStepFeedback(); RefreshEnabledState(); };
        Content = new ScrollView { Content = shell };
        _ready = true;
        RefreshOffsets();
        RefreshEnabledState();
    }

    protected override void Refresh() => RefreshEnabledState();

    private void AddContact()
    {
        if (!CanEditContacts()) return;
        if (!TryPendingContact(out CharacterAfterRunContactProposal contact))
        {
            _status.Text = "Enter a contact name, Connection, Loyalty and origin before adding it.";
            NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
            return;
        }
        if (_contacts.Count >= CharacterAfterRunSettlementRules.MaximumContactCount)
        { _status.Text = "The Core contact limit has been reached."; return; }
        _contacts.Add(contact);
        _pendingContactId = Guid.NewGuid();
        _contactName.Text = string.Empty;
        _contactRole.Text = string.Empty;
        _contactLocation.Text = string.Empty;
        _contactConnection.Text = string.Empty;
        _contactLoyalty.Text = string.Empty;
        RenderContacts();
        Changed();
    }

    private bool CanEditContacts()
        => _ready && _step == 1 && _lifetime?.IsCancellationRequested == false
            && !_busy && !_loading && _rewardChild?.HasRetainedIntent != true
            && _draft?.Dispatched is null && Coordinator.IsGuidedAfterRunSelectionCurrent(_selection)
            && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private void RemoveContact(Guid contactId, long renderVersion, Sr5AfterRunGuidedSelection? selection)
    {
        if (!CanEditContacts() || renderVersion != _contactsRenderVersion || selection != _selection) return;
        int index = _contacts.FindIndex(contact => contact.ContactId == contactId);
        if (index < 0) return;
        _contacts.RemoveAt(index);
        RenderContacts();
        Changed();
    }

    private void RenderContacts()
    {
        long renderVersion = ++_contactsRenderVersion;
        var selection = _selection;
        _contactsSummary.IsVisible = _contacts.Count == 0;
        _contactRows.Clear();
        foreach (var (contact, index) in _contacts.Select((contact, index) => (contact, index)))
        {
            var row = new VerticalStackLayout { Spacing = 8 };
            row.Add(NativeTheme.Body(Format("{0}. {1} · Connection {2} · Loyalty {3} · {4}",
                index + 1, contact.Name, contact.Connection, contact.Loyalty,
                Text(contact.Kind == CharacterAfterRunContactProposalKind.RunReward ? "Run reward" : "Karma purchase"))));
            string label = Format("Remove contact {0}: {1}", index + 1, contact.Name);
            var remove = NativeTheme.SecondaryButton(label);
            remove.AutomationId = "sr5-after-run-entry-contact-remove-" + contact.ContactId.ToString("N");
            SemanticProperties.SetDescription(remove, label);
            remove.IsEnabled = CanEditContacts();
            remove.Clicked += (_, _) => RemoveContact(contact.ContactId, renderVersion, selection);
            row.Add(remove);
            _contactRows.Add(NativeTheme.Card(row));
        }
    }

    private bool TryPendingContact(out CharacterAfterRunContactProposal contact)
    {
        contact = null!;
        if (string.IsNullOrWhiteSpace(_contactName.Text)
            || !TryInt(_contactConnection, out int connection)
            || !TryInt(_contactLoyalty, out int loyalty)
            || connection <= 0
            || loyalty <= 0
            || _contactKind.SelectedIndex is < 0 or > 1)
        {
            return false;
        }
        contact = new CharacterAfterRunContactProposal(
            _pendingContactId,
            _contactName.Text.Trim(),
            _contactRole.Text?.Trim() ?? string.Empty,
            _contactLocation.Text?.Trim() ?? string.Empty,
            connection,
            loyalty,
            _contactKind.SelectedIndex == 0
                ? CharacterAfterRunContactProposalKind.RunReward
                : CharacterAfterRunContactProposalKind.KarmaPurchase);
        return Sr5AfterRunManualProposalSource.ValidContact(contact);
    }

    private async Task PublishAsync()
    {
        if (_busy || _loading || _rewardChild?.HasRetainedIntent == true || _selection is null || _draft is null) return;
        var token = _lifetime?.Token ?? CancellationToken.None;
        bool observeOnly = _draft.Dispatched is not null;
        if (!observeOnly && !TryCreateSubmission(out _, out string validation))
        { RefreshStepFeedback(); _status.Text = validation; RefreshEnabledState(); return; }
        _busy = true;
        _proposalOperationText = observeOnly
            ? Text("Checking original saved proposal…")
            : Text("Preparing run consequence review…");
        RefreshEnabledState();
        try
        {
            var fresh = await Coordinator.ReadGuidedAfterRunAsync(_selection, token);
            token.ThrowIfCancellationRequested();
            if (fresh.Snapshot is null || !_draft.IsCurrent(fresh.Snapshot))
            { _status.Text = string.IsNullOrWhiteSpace(fresh.Blocker) ? "The saved runner changed. Your inputs remain here; reopen After Run." : fresh.Blocker; return; }
            if (!observeOnly)
            {
                if (!TryCreateSubmission(out var submission, out var blocker)) { _status.Text = blocker; return; }
                _draft.Freeze(submission);
                _proposalOperationText = Text("Saving run proposal…");
                RefreshEnabledState();
            }
            var result = await Coordinator.PublishGuidedAfterRunAsync(_selection, _draft.Dispatched!, observeOnly, token);
            _draft.Observe(result); // Only known no-write rejection releases the frozen input.
            token.ThrowIfCancellationRequested();
            if (!Coordinator.IsGuidedAfterRunSelectionCurrent(_selection)) return;
            if (!result.Published || result.Proposal is null) { _status.Text = result.Blocker; return; }
            _proposalOperationText = Text("Loading run consequence review…");
            RefreshEnabledState();
            var authority = new Sr5AfterRunSettlementCoordinator(
                new RunnerSessionSr5AfterRunSettlementPresenter(Coordinator),
                new PreferencesSr5CareerCheckpointOwnerAuthority());
            var editor = await authority.PrepareAsync(token);
            token.ThrowIfCancellationRequested();
            if (!Coordinator.IsGuidedAfterRunSelectionCurrent(_selection)
                || editor.WorkspaceId != _workspaceId || editor.WorkspaceRevision != _workspaceRevision
                || editor.Status != Sr5AfterRunCatalogStatus.Available
                || editor.Candidates.Count(c => c.Binding.Identity == result.Proposal.Projection.Identity) != 1)
            { _status.Text = "Your run result is saved, but its review could not be loaded. Reopen After Run for this runner; no character changes have been applied."; return; }
            Page? previous = Navigation.NavigationStack.Count >= 2 ? Navigation.NavigationStack[^2] : null;
            Navigation.InsertPageBefore(new Sr5AfterRunSettlementWizardPage(Coordinator, editor), this);
            if (previous is Sr5AfterRunSettlementWizardPage) Navigation.RemovePage(previous);
            await Navigation.PopAsync();
        }
        catch (OperationCanceledException)
        { _status.Text = "The screen closed or was canceled. Your input is retained; any dispatched proposal keeps its original identity."; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        { _status.Text = "The result is unavailable. Keep this draft. If dispatched, check the original proposal; no replacement will be sent."; }
        finally { _proposalOperationText = null; _busy = false; RefreshEnabledState(); }
    }

    private bool TryCreateSubmission(out Sr5AfterRunManualProposalSubmission submission, out string blocker)
    {
        submission = null!;
        blocker = "Choose a saved reward and complete the run, consequences, policy and both named approvals.";
        // Validate the same inputs before asking for either attestation or
        // dispatching. The source still independently validates the submission.
        for (int step = 0; step < 3; step++)
            if (!StepComplete(step, out blocker)) return false;
        blocker = "Enter both named approvals for this exact run result and policy.";
        if (_gmApproved.IsChecked && _ownerApproved.IsChecked
            && (!Sr5AfterRunGuidedDraft.TryManualReview(_gmName.Text ?? "", _gmReason.Text ?? "", out _)
                || !Sr5AfterRunGuidedDraft.TryManualReview(_ownerName.Text ?? "", _ownerReason.Text ?? "", out _)))
        { blocker = "Enter each person's name and shorten the combined name/note to fit the Core review limit."; return false; }
        if (string.Equals(_gmName.Text?.Trim(), _ownerName.Text?.Trim(), StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(_gmName.Text))
        { blocker = "This settlement requires separate GM and character-owner reviewers."; return false; }
        if (_draft?.Selected is not { } reward || _draft.Identity is not { } identity
            || !TryReadConsequences(out var consequences, out _)
            || !TryReadPolicy(out var settings, out _)
            || _offset.SelectedIndex < 0
            || _offset.SelectedIndex >= _offsets.Count || _date.Date is not DateTime date || _time.Time is not TimeSpan time
            || string.IsNullOrWhiteSpace(_runTitle.Text) || !_runCompleted.IsChecked
            || !_gmApproved.IsChecked || !_ownerApproved.IsChecked
            || !Sr5AfterRunGuidedDraft.TryManualReview(_gmName.Text ?? "", _gmReason.Text ?? "", out var gmReason)
            || !Sr5AfterRunGuidedDraft.TryManualReview(_ownerName.Text ?? "", _ownerReason.Text ?? "", out var ownerReason)
            || string.Equals(_gmName.Text?.Trim(), _ownerName.Text?.Trim(), StringComparison.OrdinalIgnoreCase)) return false;
        var wall = DateTime.SpecifyKind(date.Date.Add(time), DateTimeKind.Unspecified);
        submission = new(_workspaceId, _workspaceRevision, identity, _runTitle.Text,
            new DateTimeOffset(wall, _offsets[_offset.SelectedIndex]), reward.Command.KarmaAmount, reward.Command.NuyenAmount,
            reward.ReceiptDigest, true, true, consequences.CurrentHeat, consequences.HeatDelta,
            consequences.StreetCredDelta, consequences.NotorietyDelta, consequences.PublicAwarenessDelta, settings,
            _contacts.ToArray(), Sr5AfterRunGuidedDraft.ManualActor(_draft.GmReviewId), _draft.GmReviewId, gmReason, true,
            Sr5AfterRunGuidedDraft.ManualActor(_draft.OwnerReviewId), _draft.OwnerReviewId, ownerReason, true)
        {
            RecordedRewardId = reward.RewardId, ExpectedOwner = _draft.Snapshot.GuidedFacts!.Owner,
            ExpectedCurrentContextDigest = _draft.Snapshot.CurrentContextDigest
        };
        blocker = string.Empty;
        return true;
    }

    protected override void OnAppearing()
    {
        _lifetime?.Cancel(); _lifetime?.Dispose(); _lifetime = new();
        base.OnAppearing();
    }

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
        // Returning from the reward child must revalidate its saved receipt.
        // An ordinary appearance retains this interaction, including a frozen
        // publication whose outcome is unknown. Only initial intake loads here.
    {
        await (_rewardChild is not null ? ReturnFromRewardAsync(cancellationToken)
            : _draft is null ? LoadRewardsAsync() : Task.CompletedTask);
        await _injuries.LoadAsync(cancellationToken);
    }

    protected override void OnDisappearing()
    {
        _lifetime?.Cancel();
        // Hide departed-page feedback immediately; the admitted operation still
        // owns _busy and its frozen proposal until its original await settles.
        _proposalOperationText = null;
        RefreshEnabledState();
        base.OnDisappearing();
    }

    private async Task LoadRewardsAsync()
    {
        if (_loading || _busy || _draft is not null) return;
        if (_selection is null) { _status.Text = Text("Reopen this runner under its current account before entering a run result."); return; }
        _loading = true;
        RefreshEnabledState();
        var token = _lifetime?.Token ?? CancellationToken.None;
        try
        {
            var result = await Coordinator.ReadGuidedAfterRunAsync(_selection, token);
            token.ThrowIfCancellationRequested();
            if (!Coordinator.IsGuidedAfterRunSelectionCurrent(_selection)) return;
            if (result.Snapshot is null) { _status.Text = result.Blocker; return; }
            _draft = new(result.Snapshot);
            _runnerName.Text = string.IsNullOrWhiteSpace(result.Snapshot.GuidedFacts!.RunnerName) ? Text("Saved runner") : result.Snapshot.GuidedFacts.RunnerName;
            _receipt.ItemsSource = _draft.Choices.Select(r => Format("{0:g} · {1} · {2} Karma / {3} ¥ · saved revision {4}", r.Command.ExpenseDateLocal, r.Command.Reason, r.Command.KarmaAmount, r.Command.NuyenAmount, r.CommittedWorkspaceRevision)).ToArray();
            var previous = _draft.Snapshot.GuidedFacts!.Settlements.LastOrDefault();
            _rewardSummary.Text = RewardPrompt(_draft.Choices.Count, previous?.Receipt);
            if (previous is not null && string.IsNullOrWhiteSpace(_currentHeat.Text))
                _currentHeat.Text = previous.Receipt.HeatAfter.ToString(CultureInfo.InvariantCulture);
        }
        catch (OperationCanceledException) { /* No input or receipt selection is cleared. */ }
        finally { _loading = false; RefreshEnabledState(); }
    }

    private static string RewardPrompt(int availableRewards, CharacterAfterRunSettlementReceipt? lastSettlement)
    {
        if (availableRewards > 0)
            return PhoneStrings.Get("AfterRunChooseRecordedReward", "Choose the recorded reward for this run.");
        if (lastSettlement is null)
            return PhoneStrings.Get("AfterRunRecordFirstReward", "Record a reward or choose no award for this run, then return here.");
        return PhoneStrings.Format("AfterRunLastSavedSettlement",
            "Last settlement saved. Karma after settlement: {0}. Heat: {1}. Record a reward only when starting another run.",
            lastSettlement.KarmaAfter, lastSettlement.HeatAfter);
    }

    private void SelectReward()
    {
        if (_draft is null || _rewardChild?.HasRetainedIntent == true) return;
        if (_receipt.SelectedIndex < 0 || _receipt.SelectedIndex >= _draft.Choices.Count)
        { _draft.ClearSelection(); Changed(); return; }
        if (!_draft.Select(_draft.Choices[_receipt.SelectedIndex].RewardId)) return;
        var reward = _draft.Selected!;
        if (!_seeded)
        {
            if (string.IsNullOrWhiteSpace(_runTitle.Text) && reward.Command.Reason.Length <= CharacterAfterRunSettlementRules.MaximumTextLength)
                _runTitle.Text = reward.Command.Reason;
            if (!_completionEdited)
            {
                _seeding = true;
                try { _date.Date = reward.Command.ExpenseDateLocal.Date; _time.Time = reward.Command.ExpenseDateLocal.TimeOfDay; }
                finally { _seeding = false; }
            }
            _seeded = true;
        }
        _rewardSummary.Text = Format("Recorded locally: {0} Karma / {1} ¥ ({2}). These amounts will not be added again.\nCurrent saved Karma available for contacts: {3}. Saved reputation adjustments: Street Cred {4}; Notoriety {5}; Public Awareness {6}. Earned reputation is calculated separately from Career history and rules.", reward.Command.KarmaAmount, reward.Command.NuyenAmount, reward.Kind, _draft.Snapshot.CurrentKarma, _draft.Snapshot.CurrentStreetCred, _draft.Snapshot.CurrentNotoriety, _draft.Snapshot.CurrentPublicAwareness);
        RefreshOffsets(); Changed();
    }

    private void RefreshOffsets()
    {
        if (_date.Date is not DateTime date || _time.Time is not TimeSpan time) return;
        TimeSpan? previous = _offset.SelectedIndex >= 0 && _offset.SelectedIndex < _offsets.Count ? _offsets[_offset.SelectedIndex] : null;
        _offsets = Sr5AfterRunGuidedDraft.CompletionOffsets(date, time, TimeZoneInfo.Local);
        _offset.ItemsSource = _offsets.Select(value => $"UTC {value}").ToArray();
        _offset.SelectedIndex = _offsets.Count == 1 ? 0 : previous is { } value ? _offsets.ToList().IndexOf(value) : -1;
        if (_ready && _offsets.Count == 0) _status.Text = Text("This local time does not exist because of a clock change. Choose the actual completion time.");
    }

    private async Task OpenRewardAsync()
    {
        if (_selection is null || _busy || _loading || _draft?.Dispatched is not null
            || !Coordinator.IsGuidedAfterRunSelectionActive(_selection)) return;
        var token = _lifetime?.Token ?? CancellationToken.None;
        token.ThrowIfCancellationRequested();
        if (_rewardChild is { HasRetainedIntent: true } retained)
        {
            if (retained.CanContinue) { await ReturnFromRewardAsync(token); return; }
            // Reopen the SAME operation for the existing explicit read-only
            // recovery action. Appearance must not recover/retry it for us.
            if (retained.HasCurrentSelection && _rewardChildPage is not null)
                await Navigation.PushAsync(_rewardChildPage);
            return;
        }
        if (!Coordinator.IsGuidedAfterRunSelectionCurrent(_selection)) return;
        _busy = true;
        RefreshEnabledState();
        try
        {
            var model = await Coordinator.PrepareAfterRunRewardEntryAsync(true, token);
            token.ThrowIfCancellationRequested();
            if (model is null || !Coordinator.IsGuidedAfterRunSelectionCurrent(_selection)) return;
            _rewardChild = model;
            _rewardChildPage = new Sr5AfterRunRewardWizardPage(Coordinator, model, recoverAppliedOnAppearance: false);
            await Navigation.PushAsync(_rewardChildPage);
        }
        finally { _busy = false; RefreshEnabledState(); }
    }

    private async Task ReturnFromRewardAsync(CancellationToken token)
    {
        if (_loading || _busy || _selection is null || _rewardChild is not { } child) return;
        token.ThrowIfCancellationRequested();
        if (!child.HasRetainedIntent)
        {
            // Back/cancel without confirmation leaves the original form,
            // receipt choice, approvals and revision completely unchanged.
            _rewardChild = null; _rewardChildPage = null;
            return;
        }
        if (_draft?.Dispatched is not null) return; // Never rebase a frozen proposal.
        if (!Coordinator.IsGuidedAfterRunSelectionActive(_selection)) { RefreshEnabledState(); return; }
        if (!child.CanContinue || child.Handoff is not { } saved)
        {
            _status.Text = "The original reward needs checking. Your inputs and selection are kept. Use Check original local reward, then its read-only recovery action; no new award was started.";
            RefreshEnabledState();
            return;
        }
        _loading = true;
        _status.Text = "Reading the saved reward and refreshing this run result…";
        RefreshEnabledState();
        try
        {
            var original = _selection;
            var result = await Coordinator.ReadGuidedAfterRunRewardReturnAsync(original, saved, token);
            token.ThrowIfCancellationRequested();
            if (result.Snapshot is null) { _status.Text = result.Blocker; return; }
            var next = Coordinator.CaptureGuidedAfterRunSelection(_workspaceId, result.Snapshot.ContentRevision);
            if (next is null || next.Owner != original.Owner || next.Activation != original.Activation
                || !Coordinator.IsGuidedAfterRunSelectionActive(original)
                || !child.CanContinue || !ReferenceEquals(saved, child.Handoff)) return;
            var replacement = new Sr5AfterRunGuidedDraft(result.Snapshot);
            if (!replacement.Select(saved.Recorded.Command.RewardId))
            { _status.Text = "The saved reward is no longer available for new consequences. Your original inputs are kept."; return; }
            // Adopt only after all authoritative reads/guards. Controls retain
            // title, wall time/offset, consequences, policy and contact drafts.
            _selection = next; _workspaceRevision = next.Revision; _draft = replacement;
            _rewardChild = null; _rewardChildPage = null;
            _seeded = true; // Child-return selection must never reseed user inputs.
            _receipt.ItemsSource = replacement.Choices.Select(r => Format("{0:g} · {1} · {2} Karma / {3} ¥ · saved revision {4}", r.Command.ExpenseDateLocal, r.Command.Reason, r.Command.KarmaAmount, r.Command.NuyenAmount, r.CommittedWorkspaceRevision)).ToArray();
            _receipt.SelectedIndex = -1;
            _receipt.SelectedIndex = replacement.Choices.ToList().FindIndex(r => r.RewardId == saved.Recorded.Command.RewardId);
            _step = 0;
            Changed(); // Retire both approvals; the new saved context needs review.
            _status.Text = "Saved reward selected. Your inputs are kept; review the refreshed result and approve it again before Core review.";
        }
        catch (OperationCanceledException) { /* Keep original identity and the exact child for explicit refresh. */ }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
        { _status.Text = "The saved reward could not be read. Your original inputs are kept. Reload the saved reward here or check its original operation; nothing was retried."; }
        finally { _loading = false; RefreshEnabledState(); }
    }

    private void Changed()
    {
        if (!_ready) return;
        // Prior approval never silently survives an edit to the proposal.
        _gmApproved.IsChecked = false; _ownerApproved.IsChecked = false;
        RefreshStepFeedback();
        RefreshEnabledState();
    }

    private void RefreshStepFeedback()
    {
        // Return to the first input needing correction, including if a retained
        // callback changes an earlier field while approvals are displayed.
        for (int step = 0; step <= _step; step++)
        {
            if (StepComplete(step, out string hint)) continue;
            _step = step;
            _status.Text = hint;
            return;
        }
        _status.Text = Text("Review each step, then check the changes and budgets before applying them.");
    }

    private bool StageComplete(out string hint) => StepComplete(_step, out hint);

    private bool StepComplete(int step, out string hint)
    {
        hint = "";
        if (step == 0)
        {
            hint = Text("Choose a saved reward, enter the run title and completion time, then confirm the run is complete.");
            return _draft?.Selected is not null && !string.IsNullOrWhiteSpace(_runTitle.Text)
                && _date.Date is DateTime && _time.Time is TimeSpan
                && _offset.SelectedIndex >= 0 && _offset.SelectedIndex < _offsets.Count && _runCompleted.IsChecked;
        }
        if (step == 1)
        {
            if (!TryReadConsequences(out _, out hint)) return false;
            hint = "Add the pending contact or clear its fields before continuing.";
            return string.IsNullOrWhiteSpace(_contactName.Text) && string.IsNullOrWhiteSpace(_contactConnection.Text)
                && string.IsNullOrWhiteSpace(_contactLoyalty.Text)
                && string.IsNullOrWhiteSpace(_contactRole.Text) && string.IsNullOrWhiteSpace(_contactLocation.Text);
        }
        if (step == 2) return TryReadPolicy(out _, out hint);
        return TryCreateSubmission(out _, out hint);
    }

    private bool TryReadConsequences(
        out (int CurrentHeat, int HeatDelta, int StreetCredDelta, int NotorietyDelta, int PublicAwarenessDelta) values,
        out string hint)
    {
        values = default;
        int minimumDelta = -CharacterAfterRunSettlementRules.MaximumValue;
        if (!TryNumber(_currentHeat, "Current Heat", 0, out int heat, out hint)
            || !TryNumber(_heatDelta, "Heat change", minimumDelta, out int heatDelta, out hint)
            || !TryNumber(_streetCredDelta, "Street Cred change", minimumDelta, out int streetCredDelta, out hint)
            || !TryNumber(_notorietyDelta, "Notoriety change", minimumDelta, out int notorietyDelta, out hint)
            || !TryNumber(_publicAwarenessDelta, "Public Awareness change", minimumDelta, out int awarenessDelta, out hint))
            return false;
        values = (heat, heatDelta, streetCredDelta, notorietyDelta, awarenessDelta);
        return true;
    }

    private bool TryReadPolicy(out CharacterAfterRunSettlementSettings settings, out string hint)
    {
        settings = null!;
        if (!TryNumber(_maximumHeat, "Maximum Heat", 0, out int heat, out hint)
            || !TryNumber(_maximumReputation, "Maximum reputation", 0, out int reputation, out hint)
            || !TryNumber(_maximumConnection, "Maximum contact Connection", 1, out int connection, out hint)
            || !TryNumber(_maximumLoyalty, "Maximum contact Loyalty", 1, out int loyalty, out hint)
            || !TryNumber(_karmaPerContactPoint, "Karma per purchased contact point", 0, out int karmaRate, out hint))
            return false;
        hint = "Choose Yes or No for each campaign policy.";
        if (_allowRewardContacts.SelectedIndex is < 0 or > 1 || _allowPurchasedContacts.SelectedIndex is < 0 or > 1
            || _calculatePublicAwareness.SelectedIndex is < 0 or > 1) return false;
        settings = new(heat, reputation, connection, loyalty, karmaRate,
            _allowRewardContacts.SelectedIndex == 1, _allowPurchasedContacts.SelectedIndex == 1,
            _calculatePublicAwareness.SelectedIndex == 1);
        // Keep the source's policy predicate as the final authority on shape.
        return Sr5AfterRunManualProposalSource.ValidSettings(settings);
    }

    private static bool TryNumber(Entry entry, string label, int minimum, out int value, out string hint)
    {
        int maximum = CharacterAfterRunSettlementRules.MaximumValue;
        hint = string.Create(CultureInfo.InvariantCulture, $"{label}: enter a whole number from {minimum} to {maximum}.");
        return TryInt(entry, out value) && value >= minimum && value <= maximum;
    }

    private async Task OpenSavedReceiptAsync()
    {
        if (_busy || _loading || _draft is null || _selection is null
            || !Coordinator.IsGuidedAfterRunSelectionCurrent(_selection)) return;
        _busy = true;
        RefreshEnabledState();
        try
        {
            var token = _lifetime?.Token ?? CancellationToken.None;
            var fresh = await Coordinator.ReadGuidedAfterRunAsync(_selection, token);
            token.ThrowIfCancellationRequested();
            if (!Coordinator.IsGuidedAfterRunSelectionCurrent(_selection)) return;
            if (fresh.Snapshot is null || !_draft.IsCurrent(fresh.Snapshot)
                || fresh.Snapshot.GuidedFacts?.Settlements.LastOrDefault() is not { } saved
                || !Sr5AfterRunSavedReceiptPage.MatchesSavedResult(fresh.Snapshot, _selection, saved))
            {
                _status.Text = PhoneStrings.Get("AfterRunSavedReceiptChanged",
                    "The saved runner changed. Reopen After Run to view its saved receipt.");
                return;
            }
            await Navigation.PushAsync(new Sr5AfterRunSavedReceiptPage(Coordinator, _selection, fresh.Snapshot));
        }
        finally { _busy = false; RefreshEnabledState(); }
    }

    private void RefreshEnabledState()
    {
        _injuries.Refresh();
        if (!_ready) return;
        bool current = Coordinator.IsGuidedAfterRunSelectionCurrent(_selection);
        _savedSync.Text = current && _draft?.Snapshot.GuidedFacts is { } facts
            && (facts.Rewards.Count > 0 || facts.Settlements.Count > 0)
            ? Coordinator.AfterRunSavedSyncHint(_selection!.WorkspaceId, _selection.Owner) ?? string.Empty
            : string.Empty;
        _savedSync.IsVisible = !string.IsNullOrEmpty(_savedSync.Text);
        _savedReceipt.IsVisible = _draft?.Snapshot.GuidedFacts?.Settlements.Count > 0;
        _savedReceipt.IsEnabled = current && !_busy && !_loading
            && _draft?.Dispatched is null && _rewardChild?.HasRetainedIntent != true
            && _draft?.Snapshot.GuidedFacts?.Settlements.Count > 0;
        bool frozen = _draft?.Dispatched is not null;
        bool retainedReward = _rewardChild?.HasRetainedIntent == true;
        bool editing = current && !_busy && !_loading && !retainedReward;
        for (int i = 0; i < _steps.Length; i++) { _steps[i].IsVisible = current && !_loading && !retainedReward && i == _step; _steps[i].IsEnabled = editing && !frozen; }
        _loadProgress.IsVisible = _loading;
        _progress.Text = Format("Step {0} of 4", _step + 1);
        SemanticProperties.SetDescription(_progress, _progress.Text);
        _previous.IsVisible = _step > 0; _previous.IsEnabled = editing;
        _next.IsVisible = _step < 3; _next.IsEnabled = editing && StageComplete(out _);
        _publish.IsVisible = _step == 3 || frozen;
        bool proposalWorking = current && _proposalOperationText is not null
            && _lifetime?.IsCancellationRequested != true;
        _proposalActivity.IsVisible = _proposalActivity.IsRunning = proposalWorking;
        _proposalProgress.IsVisible = proposalWorking;
        _proposalProgress.Text = proposalWorking ? _proposalOperationText : string.Empty;
        SemanticProperties.SetDescription(_proposalProgress, _proposalProgress.Text);
        if (!proposalWorking)
            _publish.Text = frozen ? Text("Check original saved proposal") : Text("Review run consequences");
        _publish.IsEnabled = editing && (frozen || TryCreateSubmission(out _, out _));
        _addContact.IsEnabled = CanEditContacts() && TryPendingContact(out _);
        foreach (var card in _contactRows.Children.OfType<Border>())
            if (card.Content is VerticalStackLayout row)
                foreach (var remove in row.Children.OfType<Button>()) remove.IsEnabled = CanEditContacts();
        _reloadRewards.IsVisible = _draft is null;
        _reloadRewards.IsEnabled = current && !_loading && !_busy;
        _recordReward.IsVisible = _step == 0 || retainedReward;
        _recordReward.Text = retainedReward ? _rewardChild!.CanContinue ? Text("Reload saved reward into this result") : Text("Check original local reward") : Text("Record or recover local reward");
        _recordReward.IsEnabled = !_busy && !_loading && !frozen && Coordinator.SupportsAfterRunRewardEntry
            && (retainedReward ? Coordinator.IsGuidedAfterRunSelectionActive(_selection) && _rewardChild!.HasCurrentSelection : current);
        if (!current && !_loading && !retainedReward) _status.Text = Text("The runner or account changed. Your inputs are kept here; reopen After Run for the current saved runner.");
        if (retainedReward && !Coordinator.IsGuidedAfterRunSelectionActive(_selection))
            _status.Text = Text("The original runner or account activation changed. Your inputs and original reward are kept; reopen After Run under the original account and runner.");
    }

    private Entry AddText(
        VerticalStackLayout body,
        string label,
        string automationId,
        string placeholder,
        int maxLength)
    {
        body.Add(NativeTheme.FieldLabel(label));
        Entry entry = NativeTheme.TextField(automationId, string.Empty, placeholder);
        if (automationId == "sr5-after-run-entry-title") SemanticProperties.SetDescription(entry, label);
        entry.MaxLength = maxLength;
        entry.TextChanged += (_, _) => Changed();
        body.Add(entry);
        return entry;
    }

    private Entry AddNumber(
        VerticalStackLayout body,
        string label,
        string automationId,
        bool signed)
    {
        Entry entry = AddText(
            body,
            label,
            automationId,
            signed ? "Signed whole number" : "Non-negative number",
            32);
        entry.Keyboard = signed ? Keyboard.Text : Keyboard.Numeric;
        return entry;
    }

    private CheckBox AddCheck(
        VerticalStackLayout body,
        string label,
        string automationId)
    {
        var check = NativeTheme.WithColors(new CheckBox
        {
            AutomationId = automationId,
            Color = NativeTheme.Signal
        }, global::Microsoft.Maui.Controls.CheckBox.ColorProperty);
        check.CheckedChanged += (_, _) => { if (automationId == "sr5-after-run-entry-completed") Changed(); else { if (_ready) RefreshStepFeedback(); RefreshEnabledState(); } };
        if (automationId == "sr5-after-run-entry-completed") SemanticProperties.SetDescription(check, label);
        Grid row = ToggleRow(label, check);
        body.Add(NativeTheme.Card(row));
        return check;
    }

    private Picker AddSwitch(VerticalStackLayout body, string label, string automationId)
    {
        body.Add(NativeTheme.FieldLabel(label));
        var value = NativeTheme.WithColors(new Picker
        {
            AutomationId = automationId, Title = "Choose explicitly", ItemsSource = new[] { "No", "Yes" }, SelectedIndex = -1,
            BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text, TitleColor = NativeTheme.Muted
        }, VisualElement.BackgroundColorProperty, Picker.TextColorProperty, Picker.TitleColorProperty);
        value.SelectedIndexChanged += (_, _) => Changed();
        body.Add(value);
        return value;
    }

    private static Grid ToggleRow(string label, View control)
    {
        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            ColumnSpacing = 12
        };
        row.Add(NativeTheme.Body(label, NativeTheme.Text), 0, 0);
        row.Add(control, 1, 0);
        return row;
    }

    private static bool TryInt(Entry entry, out int value)
        => int.TryParse(
            entry.Text?.Trim(),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out value);

}
