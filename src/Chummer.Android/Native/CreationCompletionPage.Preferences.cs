using System.Globalization;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class CreationCompletionPage
{
    // Only the existing wire values: null means no preference. This is local
    // new-request state, never an account setting or a source for recovery.
    private const string StrengthsPlayStyle = "min-max";
    private string? _playStyle;
    private CharacterOverviewState? _playStyleDisplay;
    private long _playStyleSelectionGeneration;

    private void ResetPlayStylePreference()
    {
        _playStyle = null;
        _playStyleDisplay = null;
        _playStyleSelectionGeneration = 0;
    }

    private bool PlayStylePreferenceCurrent()
        => _playStyle is null || _playStyle == StrengthsPlayStyle
            && _playStyleDisplay is not null && ReferenceEquals(_playStyleDisplay, _display)
            && _playStyleSelectionGeneration == _completionSelectionGeneration;

    private void RenderPlayStylePreference(long appearance, long render)
    {
        if (_proposal is { } proposal)
        {
            // A recovered proposal owns its captured style, including older
            // values which this picker does not offer. Never remap that scope.
            _body.Add(PlayStyleSummary(proposal.Intent.PlayStyle));
            return;
        }
        if (!CanStartHostedRequest() || _display is null || _inputs is null) return;
        _body.Add(NativeTheme.FieldLabel(PlayStyleTitle));
        _body.Add(CreatePlayStylePicker(appearance, render));
        _body.Add(PlayStyleSummary(_playStyle));
        _body.Add(NativeTheme.Body(PhoneStrings.Get("CompletionPlayStyleHelp",
            "Optional guidance for suggestions. Your saved choices and Core rules still apply. Nothing changes until Apply."), NativeTheme.Muted));
    }

    private Picker CreatePlayStylePicker(long appearance, long render)
    {
        if (!PlayStylePreferenceCurrent()) ResetPlayStylePreference();
        var display = _display;
        var inputs = _inputs;
        long version = _inputVersion;
        Picker picker = NativeTheme.WithColors(new Picker
        {
            Title = PlayStyleTitle, AutomationId = "creation-completion-play-style",
            ItemsSource = new[] { PlayStyleLabel(null), PlayStyleLabel(StrengthsPlayStyle) },
            SelectedIndex = _playStyle is null ? 0 : 1,
            TextColor = NativeTheme.Text, TitleColor = NativeTheme.Muted, BackgroundColor = NativeTheme.Surface
        }, global::Microsoft.Maui.Controls.Picker.TextColorProperty,
            global::Microsoft.Maui.Controls.Picker.TitleColorProperty,
            global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
        SemanticProperties.SetDescription(picker, PlayStyleTitle);
        picker.SelectedIndexChanged += (_, _) =>
        {
            // Detached, replaced, pending and departed controls cannot rewrite
            // either the new choice or an original request's captured intent.
            if (!ReferenceEquals(picker.Parent, _body) || !ReferenceEquals(_display, display)
                || !ReferenceEquals(_inputs, inputs) || render != _render || version != _inputVersion
                || !Suggestions.CanSend || !Current(appearance, render) || !CanStartHostedRequest()
                || picker.SelectedIndex is < 0 or > 1) return;
            _playStyle = picker.SelectedIndex == 1 ? StrengthsPlayStyle : null;
            _playStyleDisplay = _playStyle is null ? null : display;
            _playStyleSelectionGeneration = _completionSelectionGeneration;
            InvalidateProposal();
        };
        return picker;
    }

    private static string PlayStyleTitle => PhoneStrings.Get("CompletionPlayStyleTitle", "Play style (optional)");

    private static string PlayStyleLabel(string? style) => style switch
    {
        null => PhoneStrings.Get("CompletionPlayStyleNone", "No preference"),
        StrengthsPlayStyle => PhoneStrings.Get("CompletionPlayStyleStrengths", "Focus on strengths (min-max)"),
        _ => style
    };

    private static Label PlayStyleSummary(string? style)
    {
        var label = NativeTheme.Body(string.Format(CultureInfo.CurrentUICulture,
            PhoneStrings.Get("CompletionPlayStyleScope", "Play style for this request: {0}"), PlayStyleLabel(style)), NativeTheme.Muted);
        label.AutomationId = "creation-completion-play-style-scope";
        return label;
    }
}
