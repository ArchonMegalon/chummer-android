using System.Text.Json.Nodes;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;

namespace Chummer.Application.Workspaces
{
    // Opaque dependency of Core's store-facing capability signature. This suite
    // exercises the Android caller with an explicit capability double, not a Core store.
    public interface IRulesetWorkspaceCodecResolver { }
}
namespace Chummer.Presentation
{
    public interface IOwnerBoundWorkspaceProjectionClient
    {
        Task<JsonNode> GetSectionAsync(OwnerContextStamp owner, CharacterWorkspaceId id, string section, CancellationToken token);
    }
    public interface IOwnerBoundWorkspaceDisplayObservationClient
    {
        Task<T> ObserveWorkspaceDisplayAsync<T>(OwnerContextStamp owner, CharacterWorkspaceId id, Func<CancellationToken, Task<T>> project, CancellationToken token);
    }
}
namespace Chummer.Presentation.Overview
{
    public sealed record Sr5LocalPlayContext(OwnerContextStamp Owner, string CharacterId, long Revision,
        string RuntimeFingerprint, long SelectionGeneration, long Appearance, bool CleanSaved);
    public sealed record Sr5LocalPlayFrame(Sr5LocalPlayContext Context, SessionOverlaySnapshot Snapshot);
    public sealed record Sr5LocalPlayScreen(Sr5LocalPlayFrame? Frame, object? Pending = null);
    public sealed class Sr5LocalPlayPresenter
    {
        public Sr5LocalPlayScreen Screen { get; set; } = new(null);
        public Func<bool> Current { get; set; } = () => true;
        public Func<CancellationToken, Task>? Load { get; set; }
        public bool IsBusy { get; set; }
        public bool IsCurrent(Sr5LocalPlayFrame frame) => ReferenceEquals(Screen.Frame, frame) && Current();
        public Task LoadAsync(CancellationToken token) => Load?.Invoke(token) ?? Task.CompletedTask;
    }
}
namespace Chummer.Android.Native
{
    public class View
    {
        public string? AutomationId { get; set; }
        public bool IsEnabled { get; set; } = true;
        public double MinimumHeightRequest { get; set; }
        public string? Description { get; set; }
    }
    public class Label(string text) : View { public string Text { get; set; } = text; }
    public class Button(string text) : Label(text)
    {
        public event EventHandler? Clicked;
        // A retained native callback may arrive even after the button was detached.
        public void Tap() => Clicked?.Invoke(this, EventArgs.Empty);
    }
    public class Picker : View
    {
        public string Title { get; set; } = "";
        public List<string> Items { get; } = [];
        private int _selected = -1;
        public int SelectedIndex { get => _selected; set { _selected = value; SelectedIndexChanged?.Invoke(this, EventArgs.Empty); } }
        public event EventHandler? SelectedIndexChanged;
    }
    public sealed class CheckedChangedEventArgs(bool value) : EventArgs { public bool Value => value; }
    public class CheckBox : View
    {
        private bool _checked;
        public bool IsChecked { get => _checked; set { _checked = value; CheckedChanged?.Invoke(this, new(value)); } }
        public event EventHandler<CheckedChangedEventArgs>? CheckedChanged;
    }
    public static class SemanticProperties { public static void SetDescription(View view, string value) => view.Description = value; }
    public static class NativeTheme
    {
        public static object Muted { get; } = new();
        public static Label Body(string text, object? color = null) => new(text);
        public static Label Eyebrow(string text) => new(text);
        public static Button SecondaryButton(string text) => new(text);
    }
    public static class Preferences
    {
        public static MemoryPreferences Default { get; } = new();
        public sealed class MemoryPreferences
        {
            public Dictionary<string, string> Data { get; } = [];
            public T Get<T>(string key, T fallback) => Data.TryGetValue(key, out var value) ? (T)(object)value : fallback;
            public void Set(string key, string value) => Data[key] = value;
        }
    }
    public static class Sr5QuickDiceRollView
    {
        public static int Calls;
        public static int Pool;
        public static Func<bool>? Current;
        public static Func<Task>? Wait;
        internal static Sr5QuickDiceRollResult? Result;
        public static async Task ShowAsync(RunnerSessionCoordinator coordinator, int pool, string label, Func<bool> isCurrent)
        {
            if (!isCurrent()) throw new Exception("A stale view reached dice.");
            // Only navigation is a seam: use the actual shared roller and Core
            // scorer, with deterministic faces, and retain its modal lifetime gate.
            if (!coordinator.QuickDiceSession.TryBegin(pool, isCurrent, result => Result = result, out var roll, () => 5)) return;
            using (roll)
            {
                Calls++; Pool = roll!.Result.Summary.DicePool; Current = isCurrent;
                if (Wait is { } wait) await wait();
            }
        }
    }
    internal sealed record WorkspaceReadStamp(int Revision)
    {
        public bool Matches(object state) => true;
    }
    public sealed partial class RunnerSessionCoordinator
    {
        private readonly IOwnerContextAccessor? _damageJournalOwnerAccessor;
        internal RunnerSessionCoordinator(IWorkspaceCurrentWeaponsCapability? quickActionWeapons = null,
            IOwnerContextAccessor? damageJournalOwnerAccessor = null)
        {
            _quickActionWeapons = quickActionWeapons;
            _damageJournalOwnerAccessor = damageJournalOwnerAccessor;
        }
        internal Sr5QuickDiceRollSession QuickDiceSession { get; } = new();
        internal object _client = null!;
        public object State { get; } = new();
        public Sr5LocalPlayContext? Context;
        public Sr5LocalPlayFrame? FreshFrame;
        public Func<Task>? BeforeProjection;
        public CancellationToken LastProjectionToken;
        public bool RuntimeCurrent = true;
        public int RevisionRead;
        internal Sr5LocalPlayContext? CaptureLocalPlayContext(long appearance) => Context;
        internal Task<WorkspaceReadStamp?> TryRefreshWorkspaceAuthorityAsync(CharacterWorkspaceId id, string? expectedPayloadSha256,
            CancellationToken ct, bool allowReadOnlyProductCapture, OwnerContextStamp expectedOwner)
            => Task.FromResult<WorkspaceReadStamp?>(expectedOwner == Context?.Owner ? new(RevisionRead) : null);
        internal Sr5LocalPlayPresenter CreateLocalPlayPresenter(Func<Sr5LocalPlayContext?> capture)
        {
            var reader = new Sr5LocalPlayPresenter();
            reader.Current = () => capture() == FreshFrame?.Context;
            reader.Load = async token =>
            {
                LastProjectionToken = token;
                if (BeforeProjection is not null) await BeforeProjection();
                reader.Screen = new(FreshFrame);
            };
            return reader;
        }
        private bool ReadLocalPlayRuntime(Sr5LocalPlayContext original) => RuntimeCurrent && Context == original;
    }
    internal sealed partial class Sr5LocalPlayPanel(RunnerSessionCoordinator coordinator,
        Func<string, string, Task>? showQuickActionExplanation = null)
    {
        internal readonly List<View> body = [];
        // Publish only completed renders. The portable seam has no MAUI UI
        // synchronization context; asynchronous test reads must not observe body.Clear().
        private View[] _renderedViews = [];
        internal IReadOnlyList<View> Views => Volatile.Read(ref _renderedViews);
        private bool _visible = true;
        private bool _working;
        private long _renderGeneration;
        internal Sr5LocalPlayPresenter? _presenter;
        private Sr5LocalPlayContext? Capture() => coordinator.Context;
        internal void Render()
        {
            _renderGeneration++;
            body.Clear();
            if (_presenter is not null) RenderQuickActions(_presenter);
            Volatile.Write(ref _renderedViews, body.ToArray());
        }
        internal async Task Open(Sr5LocalPlayFrame frame, object? pending = null)
        {
            _visible = true;
            coordinator.Context = frame.Context;
            _presenter = new() { Screen = new(frame, pending), Current = () => coordinator.Context == frame.Context };
            await LoadQuickActionWeaponsAsync(_presenter, CancellationToken.None);
            Render();
        }
        internal void Leave() { _visible = false; _renderGeneration++; CancelQuickReads(); }
        internal void Working(bool value) => _working = value;
        internal Button Button(string id) => Views.OfType<Button>().Single(v => v.AutomationId == id);
        internal Picker Primary => Picker("sr5-quick-primary-picker");
        internal Picker Picker(string id) => Views.OfType<Picker>().Single(v => v.AutomationId == id);
        internal CheckBox CheckBox(string id) => Views.OfType<CheckBox>().Single(v => v.AutomationId == id);
        internal Label Label(string id) => Views.OfType<Label>().Single(v => v.AutomationId == id);
    }
}
