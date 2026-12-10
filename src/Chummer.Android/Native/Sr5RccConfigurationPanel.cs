using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

/// <summary>Read-only, complete proposed play roster. Application belongs to the persisted Core operation.</summary>
internal sealed partial class Sr5RccConfigurationPanel(
    CharacterCareerGearEquipmentCatalog catalog,
    Func<CharacterRccConfigurationRequest, CancellationToken, Task<CharacterRccConfigurationReview>> review,
    Func<bool> isCurrent, Action refresh, Sr5RccConfigurationFlow? flow = null) : IDisposable
{
    private Guid? _console, _drone;
    private string _sharing = "", _noise = "";
    private readonly Dictionary<Guid, int> _connections = new(), _running = new(), _local = new();
    private readonly Dictionary<Guid, Guid?> _weapons = new();
    private int _otherPrograms;
    private long _version, _render;
    private CancellationTokenSource? _pending;
    private string? _message;
    private bool _slow;
    private CharacterRccConfigurationReview? _review;
    private CharacterRccConfigurationRequest? _request;
    internal CharacterRccConfigurationReview? Review { get => isCurrent() ? _review : null; private set => _review = value; }
    internal CharacterRccConfigurationRequest? Request { get => isCurrent() ? _request : null; private set => _request = value; }

    public void Dispose()
    {
        flow?.CancelQuote();
        _version++;
        _render++; // Retire controls even if the same owner/runner becomes current again.
        _pending?.Cancel();
        _pending = null;
        Review = null;
        Request = null;
    }

    internal void Render(VerticalStackLayout body)
    {
        var render = ++_render;
        bool Current() => render == _render && isCurrent();
        void Invalidate() { flow?.CancelQuote(); _version++; Review = null; Request = null; _message = null; }
        void PickerChoice(string title, string id, string[] values, int selected, Action<int> set)
        {
            var picker = new Picker { Title = Text(title), AutomationId = "rcc-configuration-" + id,
                IsEnabled = _pending is null && flow?.Busy != true && (flow?.Live != true || id == "console") };
            foreach (var value in values) picker.Items.Add(value);
            picker.SelectedIndex = selected;
            SemanticProperties.SetDescription(picker, Text(title));
            picker.SelectedIndexChanged += (_, _) =>
            {
                if (!Current() || !picker.IsEnabled || _pending is not null || picker.SelectedIndex < 0 || picker.SelectedIndex >= values.Length) return;
                Invalidate(); set(picker.SelectedIndex); refresh();
            };
            body.Add(picker);
        }
        void Input(string title, string id, string value, Action<string> set)
        {
            body.Add(NativeTheme.Body(Text(title)));
            var entry = new Entry { Text = value, Placeholder = Text(title), MaxLength = 10,
                Keyboard = Keyboard.Numeric, IsEnabled = _pending is null && flow?.Busy != true, AutomationId = "rcc-configuration-" + id };
            SemanticProperties.SetDescription(entry, Text(title));
            entry.TextChanged += (_, _) =>
            {
                if (!Current() || flow?.Busy == true || _pending is not null) return;
                Invalidate(); set(entry.Text ?? "");
                foreach (var old in body.Children.OfType<Button>().Where(b => b.AutomationId == "rcc-configuration-confirm").ToArray()) body.Children.Remove(old);
                // Retire a displayed quote immediately without replacing the focused input.
                foreach (var old in body.Children.OfType<Label>().Where(l => l.AutomationId?.StartsWith("rcc-configuration-result") == true || l.AutomationId == "rcc-configuration-message").ToArray())
                    body.Children.Remove(old);
            };
            body.Add(entry);
        }
        void Button(string title, string id, Func<Task> action)
        {
            var button = NativeTheme.SecondaryButton(Text(title));
            button.AutomationId = "rcc-configuration-" + id;
            button.Clicked += async (_, _) => { if (Current()) await action(); };
            body.Add(button);
        }
        body.Add(NativeTheme.Eyebrow(Text("RCC play configuration")));
        body.Add(NativeTheme.Body(Text("Choose the complete proposed connection and program roster. These choices are a review, not saved running state.")));
        if (!isCurrent()) { Dispose(); body.Add(NativeTheme.Body(Text("The runner or equipment changed. Reload before reviewing RCC configuration."))); return; }
        if (_message is not null)
        { var message = NativeTheme.Body(Text(_message)); message.AutomationId = "rcc-configuration-message"; body.Add(message); }
        if (RenderApplyState(body)) return;
        var autosofts = catalog.Autosofts;
        var consoles = (autosofts?.Consoles ?? []).Where(c => flow?.Live != true || flow.State?.Snapshot?.Play?.RccConfiguration?.Configurations.Any(s => s.Selection.ConsoleId == c.Id) == true).ToArray();
        var drones = autosofts?.Drones ?? [];
        if (consoles.Length == 0 || drones.Count == 0)
        {
            var ownedConsoles = autosofts?.Consoles ?? [];
            RenderOwnedRccInventory(body, ownedConsoles);
            var prerequisite = ownedConsoles.Count == 0
                ? drones.Count == 0 ? "An owned RCC and drone are required." : "An owned RCC is required."
                : drones.Count == 0
                    ? "An owned drone is required to configure the RCC or attack. Owned programs are shown for reference."
                    : "No saved RCC configuration is available for this Play session.";
            body.Add(NativeTheme.Body(Text(prerequisite)));
            return;
        }
        var console = consoles.FirstOrDefault(c => c.Id == _console) ?? consoles[0];
        var drone = drones.FirstOrDefault(d => d.Id == _drone) ?? drones[0];
        _console = console.Id; _drone = drone.Id;
        PickerChoice("Owned RCC", "console", consoles.Select(c => $"{c.Name} · {c.Id:D}").ToArray(), consoles.ToList().IndexOf(console), i =>
        {
                var next = consoles[i].Id;
                if (_console == next) return;
                _console = next;
                _drone = null;
                _sharing = _noise = string.Empty;
                _connections.Clear();
                _running.Clear();
                _local.Clear();
                _weapons.Clear();
                _otherPrograms = 0;
                SeedSavedRcc();
            });
        PickerChoice("Owned drone", "drone", drones.Select(d => $"{d.Name} · {d.Id:D}").ToArray(), drones.ToList().IndexOf(drone), i =>
        { _drone = drones[i].Id; _local.Clear(); _weapons.Clear(); _otherPrograms = 0; });
        body.Add(NativeTheme.Body(Format("Device Rating: {0} · Program slots: {1}", console.DeviceRating?.ToString() ?? "?", console.ProgramSlots?.ToString() ?? "?")));
        Input("Sharing allocation", "sharing", _sharing, s => _sharing = s);
        Input("Noise reduction allocation", "noise", _noise, s => _noise = s);
        body.Add(NativeTheme.Body(Text("Choose every owned drone's proposed connection to this RCC.")));
        foreach (var owned in drones)
        {
            body.Add(NativeTheme.Body(owned.Name + " · " + owned.Id.ToString("D")));
            PickerChoice(owned.Name, "connection-" + owned.Id.ToString("N"),
                [Text("Choose connection"), Text("Disconnected"), Text("Connected")], _connections.GetValueOrDefault(owned.Id), i => _connections[owned.Id] = i);
        }
        foreach (var copy in console.Copies)
        {
            body.Add(NativeTheme.Body(Format("{0} · {1} · Rating {2} · {3}", copy.Name, copy.Model, copy.Rating, copy.Id)));
            PickerChoice("RCC program state", "program-" + copy.Id.ToString("N"),
                [Text("Choose program state"), Text("Stopped"), Text("Running")], _running.GetValueOrDefault(copy.Id), i => _running[copy.Id] = i);
            if (_running.GetValueOrDefault(copy.Id) == 2 && copy.SourceId == CharacterDroneAutosoftTransaction.TargetingSourceId)
            {
                var weapons = drone.Weapons ?? [];
                var selected = weapons.ToList().FindIndex(w => w.Id == _weapons.GetValueOrDefault(copy.Id)) + 1;
                PickerChoice("Installed weapon for Targeting", "weapon-" + copy.Id.ToString("N"),
                    new[] { Text("Choose installed weapon") }.Concat(weapons.Select(w => $"{w.Name} · {w.Id:D}")).ToArray(), selected,
                    i => _weapons[copy.Id] = i == 0 ? null : weapons[i - 1].Id);
            }
        }
        body.Add(NativeTheme.Body(Text("Local programs on the selected drone")));
        foreach (var copy in drone.Assigned)
        {
            body.Add(NativeTheme.Body(copy.Name + " · " + copy.Id.ToString("D")));
            PickerChoice(copy.Name + " · " + copy.Id.ToString("D"), "local-" + copy.Id.ToString("N"),
                [Text("Choose program state"), Text("Stopped"), Text("Running")], _local.GetValueOrDefault(copy.Id), i => _local[copy.Id] = i);
        }
        PickerChoice("Other RCC and local programs", "other-programs",
            [Text("Choose other program state"), Text("All other RCC and local programs are stopped"), Text("Other programs are still running")],
            _otherPrograms, i => _otherPrograms = i);
        if (_pending is not null)
        {
            body.Add(new ActivityIndicator { IsRunning = true, AutomationId = "rcc-configuration-progress" });
            body.Add(NativeTheme.Body(Text(_slow ? "RCC review is taking longer. You can cancel or go back; the saved runner is unchanged." : "Reviewing RCC configuration…")));
        }
        else Button("Review RCC configuration", "review", () => ReviewAsync(console, drone));
        Button("Cancel configuration review", "cancel", () =>
        { Dispose(); _message = "Review canceled. The saved runner is unchanged."; refresh(); return Task.CompletedTask; });
        if (Review is not { } result) return;
        void Result(string text, string id)
        { var label = NativeTheme.Body(text); label.AutomationId = "rcc-configuration-result-" + id; body.Add(label); }
        Result(Text(result.CanConfigure ? "Configuration review is ready. No configuration has been applied." : "Configuration review is blocked."), "readiness");
        Result(Format("Remaining allocation: {0} · Sharing: {1} · Program slots: {2} · Connections: {3}",
            result.AllocationRemaining, result.SharingRemaining, result.ProgramSlotsRemaining, result.ConnectionSlotsRemaining), "capacity");
        foreach (var issue in result.Conflicts) Result(Text(issue.Message), "conflict-" + issue.Code);
        foreach (var issue in result.Requirements) Result(Text(issue.Message), "requirement-" + issue.Code);
        if (result.Policy is { } policy) Result(Format("Rules: {0} · {1}", policy.Book, policy.Pages), "policy");
        RenderRccConfirmation(body);
    }

    private async Task ReviewAsync(CharacterRccAutosoftConsole console, CharacterDroneAutosoftDrone drone)
    {
        if (_pending is not null || !isCurrent()) return;
        Review = null; Request = null;
        if (!int.TryParse(_sharing, out int sharing) || !int.TryParse(_noise, out int noise))
        { _message = "Enter whole numbers for sharing and noise reduction."; refresh(); return; }
        if (catalog.Autosofts!.Drones.Any(d => _connections.GetValueOrDefault(d.Id) == 0)
            || console.Copies.Any(p => _running.GetValueOrDefault(p.Id) == 0)
            || drone.Assigned.Any(p => _local.GetValueOrDefault(p.Id) == 0) || _otherPrograms != 1)
        { _message = "Choose every connection and program state, and stop all other RCC and local programs before reviewing."; refresh(); return; }
        var selection = new CharacterRccConfigurationSelection(console.Id, drone.Id, sharing, noise,
            catalog.Autosofts.Drones.Where(d => _connections[d.Id] == 2).Select(d => d.Id).ToArray(),
            console.Copies.Where(p => _running[p.Id] == 2).Select(p => new CharacterRccRunningAutosoft(p.Id,
                p.SourceId == CharacterDroneAutosoftTransaction.TargetingSourceId ? _weapons.GetValueOrDefault(p.Id) : null)).ToArray(),
            drone.Assigned.Where(p => _local[p.Id] == 2).Select(p => p.Id).ToArray());
        var request = new CharacterRccConfigurationRequest(CharacterRccConfigurationQuery.Parent(catalog), selection);
        using var pending = new CancellationTokenSource();
        _pending = pending; _slow = false; _message = null;
        long version = ++_version;
        refresh();
        var slow = ShowSlowAsync(pending, version);
        try
        {
            var result = await (flow is null ? review(request, pending.Token) : flow.ReviewAsync(request, pending.Token));
            if (version == _version && !pending.IsCancellationRequested && isCurrent()) { Request = request; Review = result; }
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        { if (version == _version && isCurrent()) _message = "The runner or equipment changed. Reload before reviewing RCC configuration."; }
        finally
        {
            pending.Cancel();
            await slow;
            if (ReferenceEquals(_pending, pending)) _pending = null;
            if (isCurrent()) refresh();
        }
    }

    private async Task ShowSlowAsync(CancellationTokenSource pending, long version)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(4), pending.Token); }
        catch (OperationCanceledException) { return; }
        if (version == _version && isCurrent()) { _slow = true; refresh(); }
    }
}
