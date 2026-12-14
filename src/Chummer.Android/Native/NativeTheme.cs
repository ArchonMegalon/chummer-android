using Microsoft.Maui.Controls.Shapes;

namespace Chummer.Android.Native;

internal static partial class NativeTheme
{
    // TypeUI Blackout geometry, adapted to native phone accessibility. Keep
    // system font scaling and let controls grow instead of clipping labels.
    private const double ActionHeight = 52;
    private const double ControlFontSize = 16;

    public static readonly Color Ink = Color.FromArgb("#102426");
    public static readonly Color InkRaised = Color.FromArgb("#173234");
    public static readonly Color Signal = Color.FromArgb("#54D6B3");
    public static readonly Color SignalSoft = Color.FromArgb("#D9F7EE");
    public static readonly Color Paper = Color.FromArgb("#F4F7F5");
    public static readonly Color Surface = Colors.White;
    public static readonly Color Text = Color.FromArgb("#142222");
    public static readonly Color Muted = Color.FromArgb("#61706E");
    public static readonly Color Line = Color.FromArgb("#DCE5E1");
    public static readonly Color Danger = Color.FromArgb("#B3261E");
    public static readonly Color Success = Color.FromArgb("#27715E");

    public static ActivityIndicator LoadingIndicator(string automationId, string status)
    {
        var spinner = new ActivityIndicator
        {
            IsRunning = true, Color = Success, AutomationId = automationId,
            HeightRequest = 32, WidthRequest = 32
        };
        SemanticProperties.SetDescription(spinner, status);
        return WithColors(spinner, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
    }

    public static Label Eyebrow(string text) => WithColors(new Label()
    {
        Text = text.ToUpperInvariant(),
        FontSize = 12,
        CharacterSpacing = 1.2,
        FontAttributes = FontAttributes.Bold,
        TextColor = Success
    }, global::Microsoft.Maui.Controls.Label.TextColorProperty);

    public static Label Title(string text, double size = 26) => WithColors(new Label()
    {
        Text = text,
        FontSize = size,
        FontAttributes = FontAttributes.Bold,
        TextColor = Text,
        LineBreakMode = LineBreakMode.WordWrap
    }, global::Microsoft.Maui.Controls.Label.TextColorProperty);

    public static Label Body(string text, Color? color = null) => WithColors(new Label()
    {
        Text = text,
        FontSize = ControlFontSize,
        TextColor = color ?? Text,
        LineBreakMode = LineBreakMode.WordWrap
    }, global::Microsoft.Maui.Controls.Label.TextColorProperty);

    public static Label RequiredChoiceNotice(string automationId)
    {
        Label notice = Body(
            CreationFlowStrings.Get("Common.RequiredChoiceMissing", "Required choice missing"), Danger);
        notice.FontSize = 13;
        notice.FontAttributes = FontAttributes.Bold;
        notice.AutomationId = automationId;
        return notice;
    }

    public static Label BookProse(string text)
    {
        var label = Body(text);
        label.FontSize = 18;
        label.LineHeight = 1.4;
        return label;
    }

    public static Button ReadingButton(string text)
    {
        var button = SecondaryButton(text);
        button.HeightRequest = -1;
        button.MinimumHeightRequest = ActionHeight;
        button.LineBreakMode = LineBreakMode.WordWrap;
        return button;
    }

    public static Switch ReadableSwitch()
    {
        var toggle = WithColors(new Switch { OnColor = Success, ThumbColor = Ink }, global::Microsoft.Maui.Controls.Switch.OnColorProperty, global::Microsoft.Maui.Controls.Switch.ThumbColorProperty);
#if ANDROID
        // Android's default light off-track disappears against our white cards.
        // Keep an explicit off state; do not rely on OnColor (which only sets on).
        void ApplyContrast()
        {
            if (toggle.Handler?.PlatformView is not global::AndroidX.AppCompat.Widget.SwitchCompat view) return;
            view.TrackTintList = new global::Android.Content.Res.ColorStateList(
                new[] { new[] { global::Android.Resource.Attribute.StateChecked }, System.Array.Empty<int>() },
                new[] { global::Android.Graphics.Color.ParseColor(toggle.OnColor.ToArgbHex()).ToArgb(),
                    global::Android.Graphics.Color.ParseColor(
                        (Microsoft.Maui.Controls.Application.Current?.RequestedTheme == AppTheme.Dark ? DarkMuted : Muted).ToArgbHex()).ToArgb() });
        }
        toggle.HandlerChanged += (_, _) => ApplyContrast();
        toggle.Toggled += (_, _) => ApplyContrast();
        toggle.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Switch.OnColor)) ApplyContrast();
        };
#endif
        return toggle;
    }

    public static Button PrimaryButton(string text) => WithActionStyle(new Button
    {
        Text = text,
        CornerRadius = 0,
        MinimumHeightRequest = ActionHeight,
        LineBreakMode = LineBreakMode.WordWrap,
        FontSize = ControlFontSize,
        Padding = new Thickness(18, 12),
        FontAttributes = FontAttributes.Bold
    }, "NativePrimaryActionStates");

    public static Button SecondaryButton(string text) => WithActionStyle(new Button
    {
        Text = text,
        BorderWidth = 1,
        CornerRadius = 0,
        MinimumHeightRequest = ActionHeight,
        LineBreakMode = LineBreakMode.WordWrap,
        FontSize = ControlFontSize,
        Padding = new Thickness(18, 12),
        FontAttributes = FontAttributes.Bold
    }, "NativeSecondaryActionStates");

    private static Button WithActionStyle(Button button, string styleKey)
    {
        button.SetDynamicResource(VisualElement.StyleProperty, styleKey);
        return button;
    }

    public static Border Card(View content, Thickness? padding = null) => WithColors(new Border()
    {
        BackgroundColor = Surface,
        Stroke = Line,
        StrokeThickness = 1,
        StrokeShape = new RoundRectangle { CornerRadius = 0 },
        Padding = padding ?? new Thickness(24),
        Content = content
    }, global::Microsoft.Maui.Controls.Border.BackgroundColorProperty, global::Microsoft.Maui.Controls.Border.StrokeProperty);

    // Proof builds inspect exact IDs and digests. Normal play needs only the
    // actionable guidance shown alongside each choice.
#if ANDROID && CHUMMER_API36_PROOF_INSTRUMENTATION
    internal static bool TechnicalDetailsEnabled => true;
#elif ANDROID
    internal static bool TechnicalDetailsEnabled => System.Diagnostics.Debugger.IsAttached;
#else
    // The managed interaction harness exercises both views without a device.
    internal static bool TechnicalDetailsEnabled { get; set; }
#endif

    public static VerticalStackLayout TechnicalDetails(View content, string automationId, Func<bool>? canToggle = null)
    {
        VerticalStackLayout panel = new() { Spacing = 8, AutomationId = automationId };
        content.IsVisible = false;
        if (!TechnicalDetailsEnabled)
        {
            panel.IsVisible = false;
            return panel;
        }
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        content.IsVisible = true;
#endif
        string Copy() => CreationFlowStrings.Get(
            content.IsVisible ? "Qualities.HideDetails" : "Qualities.ShowDetails",
            content.IsVisible ? "Hide technical details" : "Show technical details");
        Button toggle = ReadingButton(Copy());
        toggle.AutomationId = automationId + "-toggle";
        toggle.Clicked += (_, _) =>
        {
            if (panel.Parent is null || !ReferenceEquals(toggle.Parent, panel)
                || canToggle is not null && !canToggle()) return;
            content.IsVisible = !content.IsVisible;
            toggle.Text = Copy();
        };
        panel.Add(toggle);
        panel.Add(content);
        return panel;
    }

    public static Border NavigationRow(
        string title,
        string? detail,
        Func<Task> selected,
        bool enabled = true,
        string? automationId = null,
        Action? pressed = null,
        Action? released = null,
        string? value = null,
        bool missingRequired = false)
    {
        Grid row = new()
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            ColumnSpacing = 16,
            MinimumHeightRequest = 58
        };
        VerticalStackLayout copy = new() { Spacing = 3, VerticalOptions = LayoutOptions.Center };
        Label titleLabel = Body(title, missingRequired ? Danger : Text);
        titleLabel.FontAttributes = FontAttributes.Bold;
        copy.Add(titleLabel);
        if (!string.IsNullOrWhiteSpace(detail))
        {
            Label detailLabel = Body(detail, Muted);
            detailLabel.FontSize = 13;
            copy.Add(detailLabel);
        }
        if (missingRequired)
            copy.Add(RequiredChoiceNotice((automationId ?? "required-choice") + "-missing"));

        row.Add(copy);
        Label chevron = value is null ? Body("›", enabled ? Muted : Line) : Title(value, 28);
        if (value is not null && automationId is not null)
            chevron.AutomationId = automationId + "-value";
        chevron.FontSize = 28;
        chevron.VerticalOptions = LayoutOptions.Center;
        row.Add(chevron, 1);

        Border card = Card(row, new Thickness(16, 12));
        if (missingRequired)
            card.Stroke = Danger;
        // Missing choices must remain legible even while their route is locked.
        // This does not change admission or enable the interaction.
        card.Opacity = enabled || missingRequired ? 1 : 0.55;
        string description = string.IsNullOrWhiteSpace(detail) ? title : $"{title}. {detail}";
        if (missingRequired)
            description += ". " + CreationFlowStrings.Get("Common.RequiredChoiceMissing", "Required choice missing");
        SemanticProperties.SetDescription(card, description);

        Button interaction = new()
        {
            AutomationId = automationId,
            Text = string.Empty,
            BackgroundColor = Colors.Transparent,
            BorderWidth = 0,
            Padding = 0,
            IsEnabled = enabled,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            ZIndex = 1
        };
        SemanticProperties.SetDescription(interaction, description);
        if (pressed is not null)
            interaction.Pressed += (_, _) => pressed();
        if (released is not null)
            interaction.Released += (_, _) => released();
        interaction.Clicked += async (_, _) => await selected();
        row.Add(interaction);
        Grid.SetColumnSpan(interaction, 2);

        return card;
    }

    public static Label FieldLabel(string text)
    {
        Label label = Body(text);
        label.FontSize = 14;
        label.FontAttributes = FontAttributes.Bold;
        return label;
    }

    public static Entry TextField(string automationId, string? value, string placeholder = "") => WithColors(new Entry()
    {
        AutomationId = automationId,
        Text = value ?? string.Empty,
        Placeholder = placeholder,
        BackgroundColor = Surface,
        TextColor = Text,
        PlaceholderColor = Muted,
        FontSize = ControlFontSize,
        MinimumHeightRequest = ActionHeight,
        ClearButtonVisibility = ClearButtonVisibility.WhileEditing
    }, global::Microsoft.Maui.Controls.Entry.BackgroundColorProperty, global::Microsoft.Maui.Controls.Entry.TextColorProperty, global::Microsoft.Maui.Controls.Entry.PlaceholderColorProperty);

    public static SearchBar SearchField(string automationId, string? value, string placeholder = "") => WithColors(new SearchBar()
    {
        AutomationId = automationId,
        Text = value ?? string.Empty,
        Placeholder = placeholder,
        BackgroundColor = Surface,
        TextColor = Text,
        PlaceholderColor = Muted,
        FontSize = ControlFontSize,
        MinimumHeightRequest = ActionHeight,
        CancelButtonColor = Text
    }, global::Microsoft.Maui.Controls.SearchBar.BackgroundColorProperty, global::Microsoft.Maui.Controls.SearchBar.TextColorProperty, global::Microsoft.Maui.Controls.SearchBar.PlaceholderColorProperty, global::Microsoft.Maui.Controls.SearchBar.CancelButtonColorProperty);

    public static Editor TextArea(string automationId, string? value, string placeholder = "") => WithColors(new Editor()
    {
        AutomationId = automationId,
        Text = value ?? string.Empty,
        Placeholder = placeholder,
        BackgroundColor = Surface,
        TextColor = Text,
        PlaceholderColor = Muted,
        FontSize = ControlFontSize,
        AutoSize = EditorAutoSizeOption.TextChanges,
        MinimumHeightRequest = 112
    }, global::Microsoft.Maui.Controls.Editor.BackgroundColorProperty, global::Microsoft.Maui.Controls.Editor.TextColorProperty, global::Microsoft.Maui.Controls.Editor.PlaceholderColorProperty);

    public static Grid Metric(string label, string value)
    {
        Grid grid = new()
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                // Reserve space for both sides. An Auto value column can
                // measure a GUID at full width and squeeze the caption away.
                new ColumnDefinition(GridLength.Star)
            },
            ColumnSpacing = 12
        };
        grid.Add(Body(label, Muted));
        Label valueLabel = Body(string.IsNullOrWhiteSpace(value) ? "—" : value);
        valueLabel.FontAttributes = FontAttributes.Bold;
        valueLabel.LineBreakMode = LineBreakMode.CharacterWrap;
        valueLabel.HorizontalTextAlignment = TextAlignment.End;
        grid.Add(valueLabel, 1);
        return grid;
    }
}
