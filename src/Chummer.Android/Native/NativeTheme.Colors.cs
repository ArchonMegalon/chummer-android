namespace Chummer.Android.Native;

internal static partial class NativeTheme
{
    // Keep the original light tokens as semantic inputs for existing screens.
    // MAUI owns theme subscriptions; changing appearance never recreates a page,
    // reloads a runner, or replays a command.
    internal static readonly Color DarkPaper = Color.FromArgb("#0C1C1E");
    internal static readonly Color DarkSurface = Color.FromArgb("#142B2D");
    internal static readonly Color DarkText = Color.FromArgb("#E7F1ED");
    internal static readonly Color DarkMuted = Color.FromArgb("#B0C3BC");
    internal static readonly Color DarkLine = Color.FromArgb("#839F94");
    internal static readonly Color DarkDanger = Color.FromArgb("#FFB4AB");
    internal static readonly Color DarkSuccess = Color.FromArgb("#76DDBD");
    internal static readonly Color DarkSignalSoft = Color.FromArgb("#244C41");
    internal static readonly Color ControlEdge = Color.FromArgb("#72867E");

    internal static Color DarkColor(Color light, BindableProperty property)
    {
        // White/near-white copy on a fixed dark banner shares the surface
        // token's RGB value. Only its background role becomes a dark surface.
        bool isBackground = property.PropertyName is "BackgroundColor" or "Background" or "TabBarBackgroundColor";
        if (light.Equals(Paper) && isBackground) return DarkPaper;
        if (light.Equals(Surface) && isBackground) return DarkSurface;
        if (light.Equals(Text)) return DarkText;
        if (light.Equals(Muted)) return DarkMuted;
        if (light.Equals(Line)) return DarkLine;
        if (light.Equals(Danger)) return DarkDanger;
        if (light.Equals(Success)) return DarkSuccess;
        if (light.Equals(SignalSoft)) return DarkSignalSoft;
        if (light.Equals(Ink) && property == Slider.ThumbColorProperty) return Signal;
        if (light.Equals(Ink) && !isBackground && property.PropertyName != "ThumbColor")
            return DarkText;
        return light;
    }

    internal static void BindColor(BindableObject element, BindableProperty property, Color color)
    {
        Color light = color.Equals(Ink) && property == Switch.ThumbColorProperty ? Colors.White
            : color.Equals(Line) && property.PropertyName is "BorderColor" or "MaximumTrackColor" ? ControlEdge
            : color.Equals(Signal) && property.PropertyName is "OnColor" or "Color" or "MinimumTrackColor" ? Success : color;
        Color dark = DarkColor(color, property);
        if (property.ReturnType == typeof(Brush))
            element.SetAppTheme<Brush>(property, new SolidColorBrush(light), new SolidColorBrush(dark));
        else
            element.SetAppThemeColor(property, light, dark);
    }

    internal static void BindColor(BindableObject element, BindableProperty property, Brush brush)
    {
        if (brush is SolidColorBrush solid) BindColor(element, property, solid.Color);
        else element.SetValue(property, brush);
    }

    // Object initializers evaluate each expression once, before binding its
    // selected colors. The caller explicitly names the properties it owns.
    internal static T WithColors<T>(T element, params BindableProperty[] properties)
        where T : BindableObject
    {
        if (element is InputView or Picker or DatePicker or TimePicker or SearchBar or Switch or CheckBox)
        {
            var control = (VisualElement)(object)element;
            control.MinimumHeightRequest = Math.Max(control.MinimumHeightRequest, ActionHeight);
            if (control is Switch or CheckBox)
                control.MinimumWidthRequest = Math.Max(control.MinimumWidthRequest, ActionHeight);
        }
        foreach (BindableProperty property in properties)
        {
            object value = element.GetValue(property);
            if (value is Color color) BindColor(element, property, color);
            else if (value is SolidColorBrush brush) BindColor(element, property, brush.Color);
        }
        return element;
    }

}
