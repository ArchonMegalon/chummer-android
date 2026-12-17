using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed class RookConversationPage : NativePageBase
{
    private readonly VerticalStackLayout _messages = new()
    {
        Padding = new Thickness(20, 18, 20, 28),
        Spacing = 12
    };
    private readonly Editor _question = NativeTheme.TextArea(
        "rook-question",
        string.Empty,
        PhoneStrings.Get("EditorUXRookQuestionHint", "Ask about this step, remaining budgets or available choices…"));
    private readonly Button _send = NativeTheme.PrimaryButton(PhoneStrings.Get("EditorUXAskRook", "Ask Rook"));

    public RookConversationPage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        Title = "Rook";
        AutomationId = "creation-rook-conversation";
        _question.MinimumHeightRequest = 76;
        _send.AutomationId = "rook-send-question";
        _send.Clicked += async (_, _) => await RunAsync(() =>
        {
            Coordinator.AskRook(_question.Text ?? string.Empty);
            _question.Text = string.Empty;
            return Task.CompletedTask;
        });

        VerticalStackLayout composer = NativeTheme.WithColors(new VerticalStackLayout()
        {
            Padding = new Thickness(16, 10, 16, 18),
            Spacing = 8,
            BackgroundColor = NativeTheme.Surface,
            Children =
            {
                NativeTheme.FieldLabel(PhoneStrings.Get("EditorUXFollowUpQuestion", "Follow-up question")),
                _question,
                _send
            }
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
        Grid layout = new()
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto)
            }
        };
        layout.Add(new ScrollView { Content = _messages });
        layout.Add(composer, 0, 1);
        Content = layout;
    }

    protected override void Refresh()
    {
        _messages.Clear();
        CharacterCreationWizardSnapshot? snapshot = Coordinator.State.CreationWizard;
        bool hasCurrentBinding = snapshot is not null
            && Coordinator.State.WorkspaceId is { } workspaceId
            && string.Equals(snapshot.WorkspaceId, workspaceId.Value, StringComparison.Ordinal)
            && snapshot.WorkspaceRevision == Coordinator.State.ContentRevision;
        _send.IsEnabled = hasCurrentBinding && !string.IsNullOrWhiteSpace(_question.Text);
        _question.TextChanged -= QuestionTextChanged;
        _question.TextChanged += QuestionTextChanged;

        _messages.Add(NativeTheme.Eyebrow(PhoneStrings.Get("EditorUXRookCompanion", "Character creation help")));
        _messages.Add(NativeTheme.Title(PhoneStrings.Get("EditorUXAskRook", "Ask Rook"), 25));
        Label fallback = NativeTheme.Body(
            PhoneStrings.Get("EditorUXRookLocalHelp", "Rook answers locally using only your current character creation details. It cannot change your character or carry out suggestions."),
            NativeTheme.Muted);
        fallback.AutomationId = "rook-local-grounded-fallback";
        _messages.Add(NativeTheme.Card(fallback));

        if (!hasCurrentBinding)
        {
            _messages.Add(NativeTheme.Body(
                PhoneStrings.Get("EditorUXRookUnavailable", "Current character details are unavailable. Return to character creation and reopen Rook to ask a question."),
                NativeTheme.Danger));
            return;
        }

        CharacterCreationWizardSnapshot currentSnapshot = snapshot!;
        Label currentBinding = NativeTheme.Body(
            PhoneStrings.Get("EditorUXRookCurrentCharacter", "Answers use your current character details."),
            NativeTheme.Muted);
        currentBinding.AutomationId = "rook-current-binding";
        _messages.Add(currentBinding);

        RookConversationThreadState thread = Coordinator.RookConversation;
        if (thread.Messages.Count == 0)
        {
            _messages.Add(NativeTheme.Body(
                PhoneStrings.Get("EditorUXRookFirstQuestion", "Ask about your current step, remaining budgets, anything blocking progress or available next steps."),
                NativeTheme.Muted));
            return;
        }

        for (int index = 0; index < thread.Messages.Count; index++)
        {
            RookConversationMessage message = thread.Messages[index];
            bool stale = message.IsStale(currentSnapshot.WorkspaceRevision, currentSnapshot.SnapshotDigest);
            VerticalStackLayout card = new() { Spacing = 7 };
            string author = string.Equals(message.Role, RookConversationRoles.User, StringComparison.Ordinal)
                ? PhoneStrings.Get("EditorUXRookYou", "You")
                : PhoneStrings.Get("EditorUXRookLocalAuthor", "Rook · local");
            Label binding = NativeTheme.Eyebrow(
                stale
                    ? PhoneStrings.Format("EditorUXRookEarlierAnswer", "{0} · earlier character version", author)
                    : author);
            binding.AutomationId = $"rook-message-binding-{index}";
            card.Add(binding);
            card.Add(NativeTheme.Body(message.Text, stale ? NativeTheme.Muted : NativeTheme.Text));
            if (stale)
            {
                card.Add(NativeTheme.Body(
                    PhoneStrings.Get("EditorUXRookStaleHelp", "Your character has changed since this answer. Ask again for current information."),
                    NativeTheme.Danger));
            }
            _messages.Add(NativeTheme.Card(card));
        }
    }

    private void QuestionTextChanged(object? sender, TextChangedEventArgs args)
    {
        CharacterCreationWizardSnapshot? snapshot = Coordinator.State.CreationWizard;
        _send.IsEnabled = snapshot is not null
            && Coordinator.State.WorkspaceId is { } workspaceId
            && string.Equals(snapshot.WorkspaceId, workspaceId.Value, StringComparison.Ordinal)
            && snapshot.WorkspaceRevision == Coordinator.State.ContentRevision
            && !string.IsNullOrWhiteSpace(args.NewTextValue);
    }

}
