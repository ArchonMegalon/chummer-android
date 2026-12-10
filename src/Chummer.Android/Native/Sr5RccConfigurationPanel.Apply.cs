using Chummer.Contracts.Characters;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed partial class Sr5RccConfigurationPanel
{
    private bool RenderApplyState(VerticalStackLayout body)
    {
        if (flow is null) return false; // Compatibility with the quote-only host; no Apply control without production wiring.
        void Label(string text) { var label = NativeTheme.Body(text); label.AutomationId = "rcc-configuration-state"; body.Add(label); }
        void ReadButton(string text)
        {
            var generation = _render;
            var button = NativeTheme.SecondaryButton(Text(text)); button.AutomationId = "rcc-configuration-load";
            button.Clicked += async (_, _) =>
            {
                if (generation != _render || !isCurrent() || flow.Busy) return;
                await RunRccFlowAsync(() => flow.LoadAsync(CancellationToken.None));
                if (isCurrent()) { SeedSavedRcc(); refresh(); }
            };
            body.Add(button);
        }
        Label(Text(flow.Live ? "Live Play: change Sharing and Noise Reduction on a prepared RCC. Connections and programs stay as saved."
            : "Before Run: prepare RCC connections, programs and allocation outside initiative."));
        Label(Text("RCC setup is stored in local Play. Shared attacks and turn action budget enforcement are unavailable."));
        if (flow.Busy)
        {
            body.Add(new ActivityIndicator { IsRunning = true, AutomationId = "rcc-configuration-progress" });
            Label(Text("Checking the original RCC setup. Back remains available; an issued operation is retained."));
            return true;
        }
        if (flow.State?.Message is { } message) Label(Text(message));
        if (flow.State?.Pending is { } pending)
        {
            Label(Format("Original RCC operation: {0}", pending.Command.OperationId));
            ReadButton("Check original RCC outcome (read only)"); return true;
        }
        if (flow.State?.Outcome is { } result)
        {
            Label(Text(result.Failure is null ? "Core saved the RCC setup on this device." : "Core rejected the RCC setup; no configuration was applied."));
            if (result.Failure is not null) Label(result.Failure.Code);
            var applied = result.Snapshot?.Play?.RccConfiguration;
            var state = applied?.Configurations.SingleOrDefault(c => c.OperationId == result.OperationId);
            if (state is not null)
            {
                Label(SelectionText(state.Selection));
                var action = applied!.Actions.SingleOrDefault(a => a.EventId == state.EventId);
                if (action is not null) Label($"{action.Action} · {action.Count} {action.ActionClass} · {action.Book} {action.Pages}");
            }
        }
        if (flow.State?.Snapshot is null) { ReadButton("Read saved RCC setup"); return true; }
        if (flow.Live && flow.State.Snapshot.Play?.RccConfiguration?.Configurations.Any() != true)
        { Label(Text("Prepare an RCC setup in Before Run before changing live allocation.")); ReadButton("Read saved RCC setup"); return true; }
        if (!flow.Live && flow.State.Snapshot.Play?.InitiativeScore is not null)
        { Label(Text("Preparation is unavailable during initiative. Use live Play to change allocation.")); ReadButton("Read saved RCC setup"); return true; }
        return false;
    }

    private async Task RunRccFlowAsync(Func<Task> action)
    {
        var task = action(); refresh();
        try { await task; }
        catch (Exception error) when (error is not OutOfMemoryException)
        { if (isCurrent()) _message = "The original RCC setup could not be read. Reload the current runner; no action was resent."; }
        finally { if (isCurrent()) refresh(); }
    }

    private void SeedSavedRcc()
    {
        var states = flow?.State?.Snapshot?.Play?.RccConfiguration?.Configurations;
        // Default only on the initial read. An explicitly chosen, unprepared RCC
        // must stay selected so its first setup can be reviewed and confirmed.
        var saved = _console is { } consoleId
            ? states?.FirstOrDefault(s => s.Selection.ConsoleId == consoleId)
            : states?.FirstOrDefault();
        if (saved is null) return;
        var s = saved.Selection; _console = s.ConsoleId; _drone = s.DroneId;
        _sharing = s.Sharing.ToString(); _noise = s.NoiseReduction.ToString();
        foreach (var d in catalog.Autosofts!.Drones) _connections[d.Id] = s.ConnectedDroneIds.Contains(d.Id) ? 2 : 1;
        foreach (var p in catalog.Autosofts.Consoles.Single(c => c.Id == s.ConsoleId).Copies)
        {
            var running = s.RunningAutosofts.SingleOrDefault(r => r.ProgramId == p.Id);
            _running[p.Id] = running is not null ? 2 : 1; _weapons[p.Id] = running?.WeaponId;
        }
        foreach (var p in catalog.Autosofts.Drones.Single(d => d.Id == s.DroneId).Assigned)
            _local[p.Id] = s.LocalProgramIds.Contains(p.Id) ? 2 : 1;
        _otherPrograms = 1;
    }

    private string SelectionText(CharacterRccConfigurationSelection s)
    {
        string ConsoleName(Guid id) => catalog.Autosofts?.Consoles.FirstOrDefault(c => c.Id == id)?.Name ?? id.ToString();
        string DroneName(Guid id) => catalog.Autosofts?.Drones.FirstOrDefault(d => d.Id == id)?.Name ?? id.ToString();
        string ProgramName(Guid id)
        {
            var copy = catalog.Autosofts?.Consoles.SelectMany(c => c.Copies).Concat(catalog.Autosofts.Drones.SelectMany(d => d.Assigned)).FirstOrDefault(p => p.Id == id);
            return copy is null ? id.ToString() : $"{copy.Name} · {copy.Model} · {copy.Rating} · {id}";
        }
        string WeaponName(Guid id) => catalog.Autosofts?.Drones.SelectMany(d => d.Weapons ?? []).FirstOrDefault(w => w.Id == id)?.Name + " · " + id;
        string List(IEnumerable<string> items) { var values = items.ToArray(); return values.Length == 0 ? Text("None") : string.Join(", ", values); }
        return $"{ConsoleName(s.ConsoleId)} · {s.ConsoleId:D}\n{Text("Owned drone")}: {DroneName(s.DroneId)} · {s.DroneId:D}\n"
            + $"{Text("Sharing allocation")}: {s.Sharing} · {Text("Noise reduction allocation")}: {s.NoiseReduction}\n"
            + $"{Text("Connected drones")}: {List(s.ConnectedDroneIds.Select(id => DroneName(id) + " · " + id))}\n"
            + $"{Text("Running RCC programs")}: {List(s.RunningAutosofts.Select(p => ProgramName(p.ProgramId) + (p.WeaponId is { } w ? " → " + WeaponName(w) : "")))}\n"
            + $"{Text("Local programs on the selected drone")}: {List(s.LocalProgramIds.Select(ProgramName))}\n"
            + Text("All other listed connections and programs are stopped or disconnected.");
    }

    private void RenderRccConfirmation(VerticalStackLayout body)
    {
        if (flow?.Quote is not { } quote || flow.Busy || Review?.CanConfigure != true) return;
        var generation = _render;
        void Label(string value) { var label = NativeTheme.Body(value); label.AutomationId = "rcc-configuration-result-exact"; body.Add(label); }
        Label(Text("Saved RCC setup") + ":\n" + (quote.Before is null ? Text("None") : SelectionText(quote.Before.Selection)));
        Label(Text("Exact proposed RCC setup") + ":\n" + SelectionText(quote.Command.Configuration.Selection));
        Label(Text(flow.Live ? "Change Device Mode: 1 Simple action (SR5 164, 267). The action is recorded; turn budget enforcement is unavailable."
            : "Preparation outside initiative (SR5 267, 269–270). Setup actions are resolved outside this ledger; this is not a free combat action."));
        var button = NativeTheme.SecondaryButton(Text("Confirm this exact RCC setup")); button.AutomationId = "rcc-configuration-confirm";
        button.Clicked += async (_, _) =>
        {
            if (generation != _render || !isCurrent() || !ReferenceEquals(flow.Quote, quote)) return;
            await RunRccFlowAsync(() => flow.ConfirmAsync(quote));
            Review = null; Request = null;
            if (isCurrent()) { SeedSavedRcc(); refresh(); }
        };
        body.Add(button);
    }
}
