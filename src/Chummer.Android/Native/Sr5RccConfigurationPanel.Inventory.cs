using Chummer.Contracts.Characters;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed partial class Sr5RccConfigurationPanel
{
    // Read the Core-owned inventory even when no configuration can be proposed.
    // Labels grant no connection, running state, review or apply authority.
    private static void RenderOwnedRccInventory(VerticalStackLayout body, IReadOnlyList<CharacterRccAutosoftConsole> consoles)
    {
        // Number duplicate groups by stable identity once, then retain inventory order below.
        var consoleNumbers = consoles.GroupBy(c => c.Name)
            .Where(group => group.Count() > 1)
            .SelectMany(group => group.OrderBy(c => c.Id).Select((c, index) => (c.Id, Number: index + 1)))
            .ToDictionary(copy => copy.Id, copy => copy.Number);
        foreach (var console in consoles)
        {
            var name = console.Name;
            if (consoleNumbers.TryGetValue(console.Id, out var consoleNumber))
                name = Format("{0} · copy {1}", name, consoleNumber);
            var owned = NativeTheme.Body(Format("Owned RCC: {0}", name));
            owned.AutomationId = "rcc-configuration-owned-console-" + console.Id.ToString("N");
            body.Add(owned);
            if (console.Copies.Count == 0)
                body.Add(NativeTheme.Body(Text("No owned programs on this RCC.")));
            var copyNumbers = console.Copies.GroupBy(c => (c.Name, c.Model, c.Rating))
                .Where(group => group.Count() > 1)
                .SelectMany(group => group.OrderBy(c => c.Id).Select((c, index) => (c.Id, Number: index + 1)))
                .ToDictionary(copy => copy.Id, copy => copy.Number);
            foreach (var copy in console.Copies)
            {
                var description = Format("{0} · {1} · Rating {2}", copy.Name, copy.Model, copy.Rating);
                if (copyNumbers.TryGetValue(copy.Id, out var copyNumber))
                    description = Format("{0} · copy {1}", description, copyNumber);
                var item = NativeTheme.Body(description);
                item.AutomationId = "rcc-configuration-owned-program-" + copy.Id.ToString("N");
                body.Add(item);
            }
        }
    }
}
