using Chummer.Android.Platform;
using Chummer.Contracts.LifeModules;

namespace Chummer.Android.Native;

internal sealed partial class OriginDossierLifeModuleDecisionPage
{
    private Func<Task>? _refreshStorySuggestions;
    private bool _suggestionConsentGranted;
    private long _suggestionConsentGeneration;
    private readonly List<(Func<bool, Task> Load, Action Clear)> _suggestionQuestions = [];

    private void AddStorySuggestionConsent(VerticalStackLayout body, int generation)
    {
        _suggestionConsentGeneration++;
        _suggestionQuestions.Clear();
        _suggestionConsentGranted = false;
        _refreshStorySuggestions = null;
        var checkpoint = _storyCheckpoint;
        var session = _lifeSuggestions;
        if (checkpoint is null || session is not { SupportsStoryConsent: true })
        {
            body.Add(NativeTheme.Body(_copy["Origin.SuggestionsOffline"], NativeTheme.Muted));
            return;
        }
        bool Current() => generation == _renderGeneration && !_actionInFlight
            && ReferenceEquals(_storyCheckpoint, checkpoint) && session.IsCurrent(checkpoint);
        var summary = NativeTheme.Body(_copy["Origin.SuggestionsBaseline"], NativeTheme.Muted);
        summary.AutomationId = "origin-life-suggestions-story-state";
        var disclosure = NativeTheme.Body(_copy["Origin.SuggestionsStoryDisclosure"], NativeTheme.Muted);
        disclosure.AutomationId = "origin-life-suggestions-story-disclosure";
        disclosure.IsVisible = false;
        var allow = NativeTheme.SecondaryButton(_copy["Origin.SuggestionsStoryAllow"]);
        allow.AutomationId = "origin-life-suggestions-story-allow";
        allow.IsVisible = false;
        var details = new VerticalStackLayout { Spacing = 4, IsVisible = false };
        var show = NativeTheme.SecondaryButton(_copy["Origin.SuggestionsDetails"]);
        show.AutomationId = "origin-life-suggestions-story-details";
        show.Clicked += (_, _) => details.IsVisible = !details.IsVisible;
        var preferences = NativeTheme.SecondaryButton(_copy["Origin.SuggestionsPreferences"]);
        preferences.AutomationId = "origin-life-suggestions-story-preferences";
        preferences.IsVisible = _openAiPreference is not null;
        preferences.Clicked += async (_, _) => { if (Current() && _openAiPreference is not null) await _openAiPreference(); };
        var refresh = NativeTheme.SecondaryButton(_copy["Origin.SuggestionsStatus"]);
        refresh.AutomationId = "origin-life-suggestions-story-refresh";
        var revoke = NativeTheme.SecondaryButton(_copy["Origin.SuggestionsStoryRevoke"]);
        revoke.AutomationId = "origin-life-suggestions-story-revoke";
        // Local stop stays reachable before/during remote reads, including
        // offline reopen when persisted permission cannot be checked.
        revoke.IsVisible = true;
        details.Add(NativeTheme.Body(_copy["Origin.SuggestionsStoryDetail"], NativeTheme.Muted));
        details.Add(preferences); details.Add(refresh); details.Add(revoke);
        var panel = new VerticalStackLayout { Spacing = 4 };
        panel.Add(summary); panel.Add(disclosure); panel.Add(allow); panel.Add(show); panel.Add(details);
        body.Add(panel);
        bool busy = false, revoking = false, unresolvedStop = false;
        void ClearQuestions()
        {
            _suggestionConsentGranted = false;
            foreach (var question in _suggestionQuestions.ToArray()) question.Clear();
        }
        void Controls()
        {
            allow.IsEnabled = refresh.IsEnabled = !busy && !revoking && !unresolvedStop;
            preferences.IsEnabled = !busy && !revoking;
            revoke.IsEnabled = !revoking; // Independent of automatic requests.
        }
        async Task Refresh(bool? acknowledged)
        {
            if (busy || revoking || unresolvedStop || !Current()) return;
            long consentGeneration = ++_suggestionConsentGeneration;
            bool Active() => Current() && consentGeneration == _suggestionConsentGeneration;
            busy = true; Controls(); ClearQuestions();
            try
            {
                var result = await session.ConsentAsync(checkpoint, acknowledged, Active);
                if (!Active()) return;
                _suggestionConsentGranted = result.Granted;
                disclosure.IsVisible = allow.IsVisible = result.Status == "consent-required";
                summary.Text = _copy[result.Status switch
                {
                    "ready" => "Origin.SuggestionsStoryOn",
                    "consent-required" => "Origin.SuggestionsBaseline",
                    "account-disabled" => "Origin.SuggestionsAccountDisabled",
                    "consent-storage-unavailable" => "Origin.SuggestionsConsentUnresolved",
                    "unauthorized" => "Origin.SuggestionsPermission",
                    "stale" => "Origin.SuggestionsStale",
                    _ => "Origin.SuggestionsOffline"
                }];
                foreach (var question in _suggestionQuestions.ToArray())
                {
                    if (!Active() || !_suggestionConsentGranted) return;
                    await question.Load(false);
                }
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or OperationCanceledException
                or UnauthorizedAccessException or System.Text.Json.JsonException or HttpRequestException)
            {
                if (Active()) { ClearQuestions(); summary.Text = _copy["Origin.SuggestionsOffline"]; }
            }
            finally
            {
                if (Active()) { busy = false; Controls(); }
            }
        }
        async Task Revoke()
        {
            if (revoking || !Current()) return;
            // Retire UI continuations before any await. The old refresh can
            // neither display a late result nor dispatch the next question.
            long consentGeneration = ++_suggestionConsentGeneration;
            bool Active() => Current() && consentGeneration == _suggestionConsentGeneration;
            revoking = true; busy = false; unresolvedStop = true;
            ClearQuestions(); Controls();
            disclosure.IsVisible = allow.IsVisible = false;
            summary.Text = _copy["Origin.SuggestionsConsentUnresolved"];
            try
            {
                var result = await session.ConsentAsync(checkpoint, false, Active);
                if (!Active()) return;
                if (result.Status == "consent-required" && !result.Granted)
                {
                    unresolvedStop = false;
                    disclosure.IsVisible = allow.IsVisible = true;
                    summary.Text = _copy["Origin.SuggestionsBaseline"];
                }
                // A failed write is not a durable stop. Keep sharing blocked
                // and Stop enabled for a local reconciliation retry.
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or OperationCanceledException
                or UnauthorizedAccessException or System.Text.Json.JsonException or HttpRequestException) { }
            finally
            {
                if (Active()) { revoking = false; Controls(); }
            }
        }
        _refreshStorySuggestions = () => Refresh(null);
        allow.Clicked += async (_, _) => await Refresh(true);
        revoke.Clicked += async (_, _) => await Revoke();
        refresh.Clicked += async (_, _) => await Refresh(null);
        bool loaded = false;
        panel.Loaded += async (_, _) => { if (!loaded) { loaded = true; await Refresh(null); } };
    }

    private void AddContextSuggestions(VerticalStackLayout card, string choiceId, LifeModuleFollowUpPromptDto prompt,
        Label label, Label hint, Entry entry, string? previous, string[] examples, int generation,
        Action<Label, Label, View, string> addField, Action<View> focusField, Action updateReady)
    {
        var checkpoint = _storyCheckpoint;
        var session = _lifeSuggestions!;
        var input = checkpoint is not null && HasCurrentAnswerHistory() && session.IsCurrent(checkpoint)
            ? OriginLifeModuleSuggestionProjection.Create(checkpoint, _state, choiceId, prompt, session.SettingYear, session.Catalog.Options) : null;
        bool Current() => generation == _renderGeneration && !_actionInFlight && _editingChoiceId == choiceId
            && ReferenceEquals(_storyCheckpoint, checkpoint) && checkpoint is not null && HasCurrentAnswerHistory()
            && session.IsCurrent(checkpoint);
        var values = new OriginSuggestionChoices(examples, previous);
        values.Initialize();
        var picker = NativeTheme.WithColors(new Picker
        {
            Title = label.Text, TextColor = NativeTheme.Text, TitleColor = NativeTheme.Muted,
            BackgroundColor = NativeTheme.Surface, AutomationId = "origin-life-answer-suggestions-" + prompt.PromptId
        }, global::Microsoft.Maui.Controls.Picker.TextColorProperty, global::Microsoft.Maui.Controls.Picker.TitleColorProperty,
            global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
        var customLabel = NativeTheme.Body(label.Text + " · " + _copy["Origin.SetupCustom"]);
        customLabel.AutomationId = "origin-life-answer-custom-label-" + prompt.PromptId;
        var status = NativeTheme.Body(_copy["Origin.SuggestionsBaseline"], NativeTheme.Muted);
        status.AutomationId = "origin-life-suggestion-status-" + prompt.PromptId;
        var details = new VerticalStackLayout { Spacing = 2, IsVisible = false };
        var detail = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        detail.AutomationId = "origin-life-suggestion-context-" + prompt.PromptId;
        details.Add(detail);
        var show = NativeTheme.SecondaryButton(_copy["Origin.SuggestionsDetails"]);
        show.AutomationId = "origin-life-suggestion-details-" + prompt.PromptId;
        show.Clicked += (_, _) => details.IsVisible = !details.IsVisible;
        var resume = NativeTheme.SecondaryButton(_copy["Origin.SuggestionsResume"]);
        resume.AutomationId = "origin-life-suggestions-resume-" + prompt.PromptId;
        resume.IsVisible = false;
        details.Add(resume);
        bool rendering = false, busy = false, recoverable = false;
        Chummer.Run.Contracts.Community.LifeModuleSuggestionResponse? received = null;
        void Populate()
        {
            rendering = true;
            try
            {
                picker.Items.Clear();
                foreach (string answer in values.Answers) picker.Items.Add(answer);
                picker.Items.Add(_copy["Origin.SetupCustom"]);
                picker.SelectedIndex = values.SelectedIndex;
                customLabel.IsVisible = entry.IsVisible = picker.SelectedIndex == values.CustomIndex;
                focusField(entry.IsVisible ? entry : picker);
            }
            finally { rendering = false; }
        }
        void Clear()
        {
            received = null; recoverable = false; resume.IsVisible = false;
            values.Receive(examples); Populate(); detail.Text = string.Empty;
            status.Text = _copy["Origin.SuggestionsBaseline"];
        }
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (rendering) return;
            if (!Current()) { Clear(); return; }
            values.Select(picker.SelectedIndex);
            customLabel.IsVisible = entry.IsVisible = values.SelectedIndex == values.CustomIndex;
            entry.Text = values.Answer; // Selection fills an answer; Core review/confirm stays manual.
            if (string.IsNullOrWhiteSpace(entry.Text)) _answers.Remove(prompt.PromptId);
            else _answers[prompt.PromptId] = entry.Text.Trim();
            detail.Text = received is not null && picker.SelectedIndex >= 0 && picker.SelectedIndex < received.Suggestions.Count
                ? received.Suggestions[picker.SelectedIndex].Context : string.Empty;
            focusField(entry.IsVisible ? entry : picker);
            updateReady();
            if (entry.IsVisible) entry.Focus();
        };
        entry.TextChanged += (_, _) => { if (!rendering && Current()) values.Edit(entry.Text); };
        addField(label, hint, picker, prompt.PromptId);
        SemanticProperties.SetDescription(entry, customLabel.Text + ". " + hint.Text);
        card.Add(customLabel); card.Add(entry); Populate(); card.Add(status);
        if (input is not null)
        {
            details.Add(NativeTheme.Body(_copy["Origin.SuggestionsShowContext"], NativeTheme.Muted));
            details.Add(NativeTheme.Body(input.Context.ExpectedAnswer + " · " + input.Context.Edition.ToUpperInvariant()
                + " · " + input.Context.SettingYear + " · " + input.Context.Locale, NativeTheme.Muted));
            foreach (var fact in input.Context.Facts) details.Add(NativeTheme.Body(fact.Text, NativeTheme.Muted));
        }
        card.Add(show); card.Add(details);
        async Task Load(bool explicitRecovery)
        {
            if (busy || input is null || checkpoint is null || !Current() || !_suggestionConsentGranted) return;
            long consentGeneration = _suggestionConsentGeneration;
            bool Active() => Current() && _suggestionConsentGranted && consentGeneration == _suggestionConsentGeneration;
            busy = true; resume.IsEnabled = false; status.Text = _copy["Origin.SuggestionsLoading"];
            try
            {
                var result = await session.ReadPreparedAsync(checkpoint, input, Active, explicitRecovery);
                if (!Active()) return;
                recoverable = result.Status == "admitted-not-started" && result.Response?.AdmissionState == "admitted";
                if (result.Response is { Status: "completed" } response && AndroidLifeModuleSuggestions.Matches(response, input))
                {
                    received = response; values.Receive(response.Suggestions.Select(s => s.Answer));
                    Populate(); detail.Text = string.Empty; // Never writes entry/_answers or prepares a preview.
                }
                else Clear();
                // Clear only removes display data, never the durable admission.
                recoverable = result.Status == "admitted-not-started" && result.Response?.AdmissionState == "admitted";
                resume.IsVisible = recoverable;
                status.Text = _copy[result.Status switch
                {
                    "completed" => received is null ? "Origin.SuggestionsOffline" : "Origin.SuggestionsReady",
                    "context-needed" => "Origin.SuggestionsLocationMissing",
                    "outcome-unknown" or "not-dispatched" => "Origin.SuggestionsUnknown",
                    "not-requested" => result.Admitted ? "Origin.SuggestionsUnknown" : "Origin.SuggestionsBaseline",
                    "provider-not-ready" => "Origin.SuggestionsProviderNotReady",
                    "admitted-not-started" => "Origin.SuggestionsNotStarted",
                    "account-disabled" => "Origin.SuggestionsAccountDisabled",
                    "consent-required" => "Origin.SuggestionsBaseline",
                    "consent-storage-unavailable" => "Origin.SuggestionsConsentUnresolved",
                    "unauthorized" => "Origin.SuggestionsPermission", "conflict" or "stale" => "Origin.SuggestionsStale",
                    _ => "Origin.SuggestionsOffline"
                }];
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or OperationCanceledException
                or UnauthorizedAccessException or System.Text.Json.JsonException or HttpRequestException)
            { if (Active()) { Clear(); status.Text = _copy["Origin.SuggestionsOffline"]; } }
            finally { busy = false; if (Active()) resume.IsEnabled = true; }
        }
        _suggestionQuestions.Add((Load, Clear));
        resume.Clicked += async (_, _) => { if (recoverable) await Load(true); };
    }
}
