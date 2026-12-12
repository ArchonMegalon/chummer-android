using Microsoft.Maui.Dispatching;

namespace Chummer.Contracts.Rulesets
{
    public static class RulesetDefaults
    {
        public const string Sr5 = "sr5";
        public static string? NormalizeOptional(string? value) => value?.Trim().ToLowerInvariant();
    }
}

namespace Chummer.Android.Platform
{
    public sealed record AndroidLinkedGroup(string GroupId, string Name);
}

namespace Microsoft.Maui.Storage
{
    // Managed preference adapter: no Android provider or user preferences accessed.
    public sealed class Preferences
    {
        public static Preferences Default { get; } = new();
        public Dictionary<string, object> Values { get; } = [];
        public int Writes { get; private set; }
        public T Get<T>(string key, T fallback) => Values.TryGetValue(key, out var value) ? (T)value : fallback;
        public void Set<T>(string key, T value) { Writes++; Values[key] = value!; }
        public void Reset() { Values.Clear(); Writes = 0; }
    }
}

namespace Microsoft.Maui.ApplicationModel
{
    public static class MainThread
    {
        public static Task InvokeOnMainThreadAsync(Func<Task> action) => action();
    }
}

namespace Chummer.Android.Native
{
    internal sealed class DiceTestApplication(Page root) : Microsoft.Maui.Controls.Application
    {
        protected override Window CreateWindow(Microsoft.Maui.IActivationState? activationState) => new(root);
    }
    public sealed record TestProfile(string Name, string? Alias = null);
    public sealed record TestRules(string GameEdition);
    public sealed record TestWorkspace(string RulesetId);
    public sealed record TestSession(string? ActiveWorkspaceId);
    public sealed class TestState
    {
        public TestProfile? Profile { get; set; } = new("Runner");
        public string? WorkspaceId { get; set; } = "runner-a";
        public TestRules Rules { get; set; } = new("sr5");
        public TestWorkspace ActiveWorkspace { get; set; } = new("sr5");
        public TestSession Session { get; set; } = new("runner-a");
    }
    public sealed record NativePlaySnapshot(int PhysicalDamage, int StunDamage, int LastPool,
        IReadOnlyList<int> LastRoll, int Hits, bool Glitch, string Notes);

    public sealed partial class RunnerSessionCoordinator
    {
        private bool _disposed;
        private NativePlaySnapshot _play = new(3, 4, 6, [], 0, false, "unchanged notes");
        public NativePlaySnapshot Play => _play;
        public TestState State { get; } = new();
        public string Owner { get; set; } = "owner-a.epoch-1";
        public string Group { get; set; } = "solo";
        public int GenericRolls { get; private set; }
        public int Publications { get; private set; }
        public event EventHandler? Changed;
        public IReadOnlyList<Platform.AndroidLinkedGroup> Groups => [];
        public Platform.AndroidLinkedGroup? SelectedGroup => null;
        public TestAccount Account { get; } = new();
        public sealed record TestAccount(bool IsLinked = false);
        private bool TryCaptureNativeDisplayOwner(out string owner) { owner = Owner; return true; }
        private string PlayPreferenceKey(string suffix) => $"chummer.android.play.{State.WorkspaceId}.{Group}.{suffix}";
        private void NotifyChanged() { Publications++; Changed?.Invoke(this, EventArgs.Empty); }
        public void ChangeContext() { _quickDiceContext++; LastSr5QuickDiceRoll = null; NotifyChanged(); }
        public void DisposeOwner() { _disposed = true; NotifyChanged(); }
        public void RollDice(int pool) => GenericRolls++;
        public void SelectGroup(Platform.AndroidLinkedGroup group) { }
        public void SetDamage(int physical, int stun) => throw new Exception("Unexpected resource write");
        public void SetPlayNotes(string? notes) => throw new Exception("Unexpected note write");
        public Task ExecuteCommandAsync(string command) => Task.CompletedTask;
    }

    public abstract class NativePageBase(RunnerSessionCoordinator coordinator) : ContentPage
    {
        protected RunnerSessionCoordinator Coordinator { get; } = coordinator;
        public long Appearance { get; set; } = 1;
        public bool Current { get; set; } = true;
        public Task? LastAction { get; private set; }
        protected long CaptureAppearanceGeneration() => Appearance;
        protected bool IsCurrentAppearanceGeneration(long appearance) => Current && appearance == Appearance;
        protected abstract void Refresh();
        public void Rebuild() => Refresh();
        protected Task RunAsync(Func<Task> action)
        {
            LastAction = action();
            return ObserveAsync(LastAction);
        }
        private static async Task ObserveAsync(Task action) { try { await action; } catch { /* Assert LastAction in the test. */ } }
        protected Task RunLinkedDataRefreshAsync(Button button) => Task.CompletedTask;
        protected override void OnDisappearing() { Current = false; Appearance++; base.OnDisappearing(); }
        protected override void OnAppearing() { Current = true; Appearance++; base.OnAppearing(); }
    }

    internal static class NativeTheme
    {
        internal static Color Muted => Colors.Gray;
        internal static Color Surface => Colors.White;
        internal static Color Text => Colors.Black;
        internal static Color Paper => Colors.White;
        internal static ActivityIndicator LoadingIndicator(string automationId, string status)
        {
            var progress = new ActivityIndicator { AutomationId = automationId, IsRunning = true };
            SemanticProperties.SetDescription(progress, status);
            return progress;
        }
        internal static Label Title(string text, double size = 26) => new() { Text = text, FontSize = size, LineBreakMode = LineBreakMode.WordWrap };
        internal static Label Body(string text, Color? color = null) => new() { Text = text, TextColor = color ?? Colors.Black, LineBreakMode = LineBreakMode.WordWrap };
        internal static Label Eyebrow(string text) => Body(text);
        internal static Button PrimaryButton(string text) => new() { Text = text };
        internal static Button SecondaryButton(string text) => new() { Text = text };
        internal static View Card(View content) => new ContentView { Content = content };
        internal static T WithColors<T>(T view, params BindableProperty[] props) => view;
        internal static void BindColor(BindableObject view, BindableProperty property, Color color) => view.SetValue(property, color);
    }
}
