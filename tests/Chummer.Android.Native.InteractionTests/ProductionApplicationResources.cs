using System.Reflection;
using System.Xml.Linq;
using Chummer.Android.Native;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Xaml;

// The managed compile deliberately substitutes App.cs and omits compiled App.xaml.
// Load the exact pinned production dictionary, including AppThemeBinding and VSM,
// rather than manufacture a disabled state or relax the real button assertions.
internal sealed class ProductionApplicationResources : IDisposable
{
    private readonly Application? _previous = Application.Current;

    public ProductionApplicationResources()
    {
        var application = new Application();
        Application.Current = application;
        application.UserAppTheme = AppTheme.Light;
        Apply(application);
    }

    internal static void Apply(Application application)
    {
        using var stream = Assembly.GetExecutingAssembly()
            .GetManifestResourceStream("Chummer.Test.ProductionApp.xaml")!;
        var document = XDocument.Load(stream);
        XNamespace maui = "http://schemas.microsoft.com/dotnet/2021/maui";
        var dictionary = new XElement(document.Root!.Element(maui + "Application.Resources")!.Elements().Single());
        dictionary.SetAttributeValue(XNamespace.Xmlns + "x", "http://schemas.microsoft.com/winfx/2009/xaml");
        application.Resources = new ResourceDictionary().LoadFromXaml(dictionary.ToString());
    }

    internal static void Verify()
    {
        var application = Application.Current!;
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            application.UserAppTheme = theme;
            foreach (var button in new[] { NativeTheme.PrimaryButton("Select"), NativeTheme.SecondaryButton("Previous") })
            {
                var background = button.BackgroundColor;
                var foreground = button.TextColor;
                bool primary = button.Text == "Select";
                var light = theme == AppTheme.Light;
                Check(background.Equals(primary ? Color.FromArgb(light ? "#102426" : "#54D6B3") : Colors.Transparent)
                    && foreground.Equals(Color.FromArgb(primary ? (light ? "#FFFFFF" : "#102426") : (light ? "#102426" : "#E7F1ED"))),
                    "Enabled action colors must match the application theme.");
                var border = button.BorderColor;
                var minimumHeight = button.MinimumHeightRequest;
                var height = button.HeightRequest;
                var padding = button.Padding;
                button.IsEnabled = false;
                Check(VisualStateManager.GoToState(button, "Disabled"), "Production Disabled state missing.");
                Check(button.BackgroundColor.Equals(Color.FromArgb(theme == AppTheme.Light ? "#DCE5E1" : "#173234"))
                    && button.TextColor.Equals(Color.FromArgb(theme == AppTheme.Light ? "#142222" : "#B0C3BC"))
                    && button.BorderColor.Equals(Color.FromArgb(theme == AppTheme.Light ? "#61706E" : "#839F94"))
                    && button.BorderWidth == 1 && button.Opacity == 1 && !button.IsEnabled
                    && button.MinimumHeightRequest == minimumHeight && button.HeightRequest == height && button.Padding == padding,
                    "Production disabled style lost theme colors, readability, geometry or admission.");
                button.IsEnabled = true;
                Check(VisualStateManager.GoToState(button, "Normal") && button.BackgroundColor.Equals(background)
                    && button.TextColor.Equals(foreground) && button.BorderColor.Equals(border) && button.IsEnabled,
                    "Normal state failed to restore the original production action colors.");
                button.BackgroundColor = NativeTheme.Signal;
                button.TextColor = NativeTheme.Ink;
                button.IsEnabled = false;
                VisualStateManager.GoToState(button, "Disabled");
                button.IsEnabled = true;
                VisualStateManager.GoToState(button, "Normal");
                Check(button.BackgroundColor.Equals(NativeTheme.Signal) && button.TextColor.Equals(NativeTheme.Ink),
                    "Production action states replaced caller-assigned enabled colors.");
            }
            Console.WriteLine($"PASS exact production App.xaml action states: {theme}; both button roles; disabled and restored.");
        }
        application.UserAppTheme = AppTheme.Light;
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }

    public void Dispose() => Application.Current = _previous;
}
