using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using Chummer.Android.Native;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static class CollectionToggleLabelRuntimeTests
{
    public static void Run()
    {
        JsonObject section = new()
        {
            ["spirits"] = new JsonArray(
                new JsonObject
                {
                    ["guid"] = "spirit-1", ["name"] = "Air", ["entityType"] = "Spirit",
                    ["services"] = 2, ["force"] = 3, ["bound"] = true
                },
                new JsonObject
                {
                    ["guid"] = "sprite-1", ["name"] = "Machine Sprite", ["entityType"] = "Sprite",
                    ["services"] = 4, ["force"] = 3, ["bound"] = false
                })
        };
        WorkspaceCollectionEditorState editor = WorkspaceCollectionEditorProjector.TryProject("spirits", section)
            ?? throw new InvalidOperationException("The shared Spirit/Sprite projection is unavailable.");
        WorkspaceCollectionItemEditorState spirit = editor.Items[0];
        WorkspaceCollectionItemEditorState sprite = editor.Items[1];
        CultureInfo original = CultureInfo.CurrentUICulture;
        int cases = 0;
        try
        {
            foreach (var (culture, registered, bound) in new[]
            {
                ("en-US", "Registered", "Bound"),
                ("de-DE", "Registriert", "Gebunden"),
                ("es-ES", "Registrado", "Vinculado")
            })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                foreach (bool tablet in new[] { false, true })
                {
                    Check(tablet, sprite.Target, sprite.ToggleValues.Single(), registered);
                    Check(tablet, spirit.Target, spirit.ToggleValues.Single(), bound);
                    foreach (string? missing in new string?[] { null, "", " \t" })
                    {
                        Check(tablet, spirit.Target, spirit.ToggleValues.Single() with
                        {
                            Label = missing,
                            IsEnabled = false
                        }, "Bound");
                    }
                    Check(tablet, spirit.Target, spirit.ToggleValues.Single() with
                    {
                        Field = WorkspaceCollectionToggleField.Equipped,
                        Label = null
                    }, "Equipped");
                    Check(tablet, sprite.Target, sprite.ToggleValues.Single() with
                    {
                        Label = "Custom toggle label"
                    }, "Custom toggle label");
                    cases += 7;
                }
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
        Console.WriteLine($"PASS collection toggle labels: {cases} native control cases (phone/tablet, en/de/es).");
    }

    private static void Check(bool tablet, WorkspaceCollectionItemTarget target,
        WorkspaceCollectionToggleValueState value, string expected)
    {
        // Exercise the existing renderer in isolation; no coordinator or page lifecycle is invoked.
        ContentPage page = tablet ? new TabletBuildPage(null!) : new CollectionItemEditorPage(null!, target);
        Type type = page.GetType();
        type.GetMethod("AddToggle", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, [value]);
        var body = (VerticalStackLayout)type.GetField(tablet ? "_inspector" : "_body",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
        var card = body.Children.OfType<Border>().Single();
        var row = (Grid)card.Content!;
        Label label = row.Children.OfType<Label>().Single();
        Switch toggle = row.Children.OfType<Switch>().Single();
        string fieldToken = value.Field.ToString().ToLowerInvariant();
        string expectedId = tablet ? $"tablet-toggle-{fieldToken}" : $"collection-toggle-{fieldToken}-{target.ItemId}";
        Require(label.Text == expected,
            $"{type.Name} ({CultureInfo.CurrentUICulture.Name}): expected '{expected}', got '{label.Text}'.");
        Require(toggle.AutomationId == expectedId, "The toggle's existing field-based automation ID changed.");
        Require(toggle.IsToggled == value.Value && toggle.IsEnabled == value.IsEnabled,
            "The label must preserve the toggle's projected value and editability.");
        var inputs = (Dictionary<WorkspaceCollectionToggleField, Switch>)type.GetField("_toggleInputs",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
        Require(inputs.Count == 1 && ReferenceEquals(inputs[value.Field], toggle),
            "The toggle must stay registered under its original mutation field.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
