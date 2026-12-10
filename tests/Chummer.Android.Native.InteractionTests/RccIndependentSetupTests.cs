using System.Reflection;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Microsoft.Maui.Controls;

internal static class RccIndependentSetupTests
{
    public static async Task RunAsync()
    {
        using var resources = new ProductionApplicationResources();
        var a = Id(1); var b = Id(2); var droneA = Id(3); var droneB = Id(4);
        var programA = Id(5); var programB = Id(6); var localA = Id(7); var localB = Id(8);
        CharacterDroneAutosoftCopy Copy(Guid id) => new(id, Guid.Empty, "Clearsight", "", 3, "test", null);
        CharacterRccAutosoftConsole Console(Guid id, Guid program) => new(id, Guid.Empty, "Console", "test", 5, 5, 5, true, [Copy(program)], null);
        var catalog = new CharacterCareerGearEquipmentCatalog(null!, []) {
            Autosofts = new([
                new(droneA, Guid.Empty, "Drone A", "test", [Copy(localA)], null),
                new(droneB, Guid.Empty, "Drone B", "test", [Copy(localB)], null)], []) {
                Consoles = [Console(a, programA), Console(b, programB)]
            }
        };
        var savedA = new CharacterRccConfigurationSelection(a, droneA, 1, 0, [droneA], [new(programA)], [localA]);
        var savedB = new CharacterRccConfigurationSelection(b, droneB, 2, 1, [droneB], [new(programB)], [localB]);

        async Task<Sr5RccConfigurationFlow> Flow(params CharacterRccConfigurationSelection[] selections)
        {
            var snapshot = new SessionOverlaySnapshot("test", null!, [], [], [], [], null!) {
                Play = new("test", "test", null!, null, [], [], []) {
                    RccConfiguration = new(selections.Select(s => new SessionRccConfigurationState("test", "test", null!, s, "test", "test")).ToArray(), [])
                }
            };
            var flow = new Sr5RccConfigurationFlow(SessionRccConfigurationContext.Preparation, () => true,
                _ => Task.FromResult(new Sr5RccRead(snapshot, null, null)),
                (_, _) => throw new InvalidOperationException("Selection must not quote."),
                _ => throw new InvalidOperationException("Selection must not apply."));
            await flow.LoadAsync(CancellationToken.None);
            return flow;
        }
        Sr5RccConfigurationPanel Panel(Sr5RccConfigurationFlow? flow) => new(catalog,
            (_, _) => throw new InvalidOperationException("Selection must not quote."), () => true, () => { }, flow);
        static void Read(Sr5RccConfigurationPanel panel) => typeof(Sr5RccConfigurationPanel)
            .GetMethod("SeedSavedRcc", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(panel, null);
        static VerticalStackLayout Render(Sr5RccConfigurationPanel panel)
        {
            var body = new VerticalStackLayout(); panel.Render(body); return body;
        }
        static Picker Picker(VerticalStackLayout body, string id) => body.Children.OfType<Picker>()
            .Single(p => p.AutomationId == "rcc-configuration-" + id);
        static void Select(Sr5RccConfigurationPanel panel, int index) => Picker(Render(panel), "console").SelectedIndex = index;
        static void Empty(Sr5RccConfigurationPanel panel, Guid selected)
        {
            Check((Guid?)Field(panel, "_console") == selected && Field(panel, "_drone") is null, "Unprepared RCC must remain selected with no previous drone.");
            Check((string)Field(panel, "_sharing")! == "" && (string)Field(panel, "_noise")! == "", "Allocation must not leak between RCCs.");
            foreach (var name in new[] { "_connections", "_running", "_local", "_weapons" })
                Check(((System.Collections.IDictionary)Field(panel, name)!).Count == 0, name + " must be cleared.");
            Check((int)Field(panel, "_otherPrograms")! == 0, "Other-program acknowledgement must be reset.");
        }
        using (var panel = Panel(await Flow(savedA)))
        {
            Read(panel); Select(panel, 1); Empty(panel, b); Read(panel); Empty(panel, b);
            Check(Picker(Render(panel), "console").SelectedIndex == 1, "Rerender must retain the explicitly selected RCC.");
        }
        using (var panel = Panel(await Flow(savedA, savedB)))
        {
            Read(panel); Select(panel, 1);
            Check((Guid?)Field(panel, "_drone") == droneB && (string)Field(panel, "_sharing")! == "2", "Matching saved configuration must restore its own drone and allocation.");
            var body = Render(panel);
            Check(Picker(body, "connection-" + droneB.ToString("N")).SelectedIndex == 2
                && Picker(body, "program-" + programB.ToString("N")).SelectedIndex == 2
                && Picker(body, "local-" + localB.ToString("N")).SelectedIndex == 2, "Matching saved connection and program choices must be restored.");
        }
        using (var panel = Panel(await Flow(savedB)))
        {
            Read(panel);
            Check((Guid?)Field(panel, "_console") == b && (Guid?)Field(panel, "_drone") == droneB, "Initial read must select the first saved configuration.");
        }
        foreach (var flow in new Sr5RccConfigurationFlow?[] { await Flow(), null })
        {
            using var panel = Panel(flow); Select(panel, 1); Read(panel); Empty(panel, b);
        }
        System.Console.WriteLine("PASS RCC independent setup selection/reset (managed controls; no native device or persistence).");
    }

    private static Guid Id(int n) => Guid.Parse($"75500000-0000-4000-8000-{n:D12}");
    private static object? Field(object value, string name) => value.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(value);
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
