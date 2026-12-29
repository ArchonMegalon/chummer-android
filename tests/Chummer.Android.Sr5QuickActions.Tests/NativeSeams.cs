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
    // Narrow test contracts for the optional paired display route. The
    // portable suite has no production presentation or session assembly.
    public interface IOwnerBoundPlayEquipmentDisplayClient
    {
        Task<IPlayEquipmentDisplay?> ObservePlayOpeningAsync(object session, OwnerContextStamp owner,
            CharacterWorkspaceId id, Func<Task> load, CancellationToken token);
    }
    public interface IPlayEquipmentDisplay : IDisposable
    {
        Task<CommandResult<WorkspaceWeaponsSnapshot>> ReadAsync(OwnerContextStamp owner, CharacterWorkspaceId id,
            CancellationToken token);
    }
    public interface IOwnerBoundWorkspaceMutationClient
    {
        OwnerContextStamp CaptureOwnerContext();
    }
    public interface IOwnerBoundWorkspaceWeaponsSnapshotDisplayClient
    {
        bool SupportsCurrentWeaponsSnapshot { get; }
        Task<CommandResult<WorkspaceWeaponsSnapshot>> GetCurrentWeaponsSnapshotAsync(
            OwnerContextStamp owner, CharacterWorkspaceId id, CancellationToken token);
    }
    public interface IOwnerBoundWorkspaceWeaponsDisplayClient
    {
        bool SupportsCurrentWeaponsDisplay { get; }
        Task<CommandResult<CharacterWeaponsSection>> GetCurrentWeaponsAsync(
            OwnerContextStamp owner, CharacterWorkspaceId id, CancellationToken token);
    }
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
    public sealed record Sr5LocalPlayScreen(Sr5LocalPlayFrame? Frame, object? Pending = null,
        object? CommittedActionSnapshot = null);
    public sealed class Sr5LocalPlayPresenter
    {
        public Sr5LocalPlayScreen Screen { get; set; } = new(null);
        public Func<bool> Current { get; set; } = () => true;
        public Func<CancellationToken, Task>? Load { get; set; }
        public bool IsBusy { get; set; }
        public bool ClearedHistoricalCastingResult { get; private set; }
        public void ClearHistoricalCastingResult() => ClearedHistoricalCastingResult = true;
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
    internal sealed record WorkspaceReadStamp(OwnerContextStamp DisplayOwnerContext,
        CharacterWorkspaceId WorkspaceId, long ContentRevision, long SavedRevision, int Observation)
    {
        public bool Matches(WorkspaceReadStamp state) => this == state;
    }
    internal sealed class DisplayQueue(RunnerSessionCoordinator coordinator)
    {
        internal async Task<(bool CanPublish, bool HasValue, T Value)> RunCurrentAsync<T>(
            CharacterWorkspaceId id, Func<CancellationToken, Task<T>> read, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var stamp = coordinator.State;
            if (stamp.WorkspaceId != id) return (false, false, default!);
            var value = await read(token);
            return (!token.IsCancellationRequested && coordinator.Context is not null
                && stamp.Matches(coordinator.State), true, value);
        }
    }
    public sealed partial class RunnerSessionCoordinator
    {
        private readonly IOwnerContextAccessor? _damageJournalOwnerAccessor;
        internal RunnerSessionCoordinator(IWorkspaceCurrentWeaponsCapability? quickActionWeapons = null,
            IOwnerContextAccessor? damageJournalOwnerAccessor = null)
        {
            _workspaceOperationCoordinator = new(this);
            _quickActionWeapons = quickActionWeapons;
            _damageJournalOwnerAccessor = damageJournalOwnerAccessor;
        }
        internal Sr5QuickDiceRollSession QuickDiceSession { get; } = new();
        internal object _client = null!;
        private readonly object _workspaceAuthoritySync = new();
        private readonly object _localPlayClient = new();
        private readonly CancellationTokenSource _lifetime = new();
        private readonly DisplayQueue _workspaceOperationCoordinator;
        private bool _disposed => _lifetime.IsCancellationRequested;
        private long _workspaceAuthorityEpoch;
        internal void RefreshEquipment()
        {
            lock (_workspaceAuthoritySync) _workspaceAuthorityEpoch++;
        }
        internal WorkspaceReadStamp State => Context is { } context
            ? new(context.Owner, new CharacterWorkspaceId(context.CharacterId), context.Revision, context.Revision, RevisionRead)
            : throw new InvalidOperationException("No test workspace");
        public Sr5LocalPlayContext? Context;
        public Sr5LocalPlayFrame? FreshFrame;
        public Func<Task>? BeforeProjection;
        public CancellationToken LastProjectionToken;
        public bool RuntimeCurrent = true;
        public int RevisionRead;
        internal Sr5LocalPlayContext? CaptureLocalPlayContext(long appearance) => Context;
        internal Task<WorkspaceReadStamp?> TryRefreshWorkspaceAuthorityAsync(CharacterWorkspaceId id, string? expectedPayloadSha256,
            CancellationToken ct, bool allowReadOnlyProductCapture, OwnerContextStamp expectedOwner)
            => Task.FromResult<WorkspaceReadStamp?>(expectedOwner == Context?.Owner
                && id.Value == Context?.CharacterId && !ct.IsCancellationRequested ? State : null);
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
        Func<string, string, Task>? showQuickActionExplanation = null,
        Func<CancellationToken, Task>? waitForSavedDamageRead = null)
    {
        internal readonly List<View> body = [];
        // Publish only completed renders. The portable seam has no MAUI UI
        // synchronization context; asynchronous test reads must not observe body.Clear().
        private View[] _renderedViews = [];
        internal IReadOnlyList<View> Views => Volatile.Read(ref _renderedViews);
        private bool _visible = true;
        private bool _working;
        private long _renderGeneration;
        private long _appearance;
        private CancellationTokenSource? _appearanceLifetime;
        private Sr5LocalPlayContext? _admission;
        private CancellationTokenSource? _equipmentLifetime;
        private Task _equipmentRead = Task.CompletedTask;
        internal Task EquipmentRead => _equipmentRead;
        internal bool OverviewObserved => _presenter?.Screen.Frame is { } frame && HasEquipmentObservation(frame);
        internal CharacterWeaponsSection? OverviewWeapons => OverviewObserved ? _quickWeapons : null;
        internal bool _openingPlay;
        internal bool _recoveryReady;
        internal string? _recoveryBlock;
        internal CancellationTokenSource? _armorResistanceLifetime;
        private bool HasAuxiliaryRead => _quickReadFinished is not null;
        private bool _renderAfterRead;
        internal Func<Task>? Recover;
        private void RenderAfterAuxiliaryRead(long appearance)
        {
            if (!_renderAfterRead || !_visible || _appearance != appearance || HasAuxiliaryRead) return;
            _renderAfterRead = false;
            Render();
        }
        // Model the visible busy state and the recovery boundary around an
        // equipment observation. The linked handler owns admission and publication.
        private async Task RunPanelActionAsync(Func<Task> action, bool readOnly, bool exactRender,
            string? progressText, Action publishObservation, CancellationToken observationToken)
        {
            if (!readOnly || !exactRender || string.IsNullOrEmpty(progressText))
                throw new InvalidOperationException("Expected a visible, read-only equipment operation.");
            long opening = _appearance;
            _working = true;
            long generation = ++_renderGeneration;
            Volatile.Write(ref _renderedViews, new View[] { new Label(progressText) { AutomationId = "sr5-local-play-progress" } });
            try
            {
                await action();
                if (Recover is { } recover) await recover();
                if (generation == _renderGeneration && _visible && _recoveryReady && _recoveryBlock is null
                    && !observationToken.IsCancellationRequested) publishObservation();
            }
            finally
            {
                _working = false;
                if (_visible && opening == _appearance) Render();
            }
        }
        internal Sr5LocalPlayPresenter? _presenter;
        private Sr5LocalPlayContext? Capture() => coordinator.Context;
        internal void Render()
        {
            _renderGeneration++;
            body.Clear();
            if (_presenter is { } presenter)
            {
                if (presenter.Screen is { Frame: { } frame, Pending: null, CommittedActionSnapshot: null }
                    && presenter.IsCurrent(frame) && _recoveryBlock is null)
                    body.Add(EquipmentOverviewButton(presenter, frame));
                RenderQuickActions(presenter);
            }
            Volatile.Write(ref _renderedViews, body.ToArray());
        }
        internal async Task Open(Sr5LocalPlayFrame frame, object? pending = null)
        {
            Leave();
            await _equipmentRead;
            _appearance++;
            _appearanceLifetime = new();
            _admission = coordinator.Context = frame.Context;
            _visible = _recoveryReady = true;
            _recoveryBlock = null;
            _manageQuickFavorites = false;
            _quickNotice = null;
            _presenter = new() { Screen = new(frame, pending), Current = () => coordinator.Context == frame.Context };
            Render();
        }
        internal async Task ShowEquipment()
        {
            Button("sr5-local-play-equipment-load").Tap();
            await _equipmentRead;
        }
        internal void Leave()
        {
            _visible = false;
            _renderGeneration++;
            _appearanceLifetime?.Cancel();
            _appearanceLifetime?.Dispose();
            _appearanceLifetime = null;
            CancelQuickReads();
            ClearOpeningEquipment();
            ClearQuickObservation();
        }
        internal void Working(bool value) => _working = value;
        internal Button Button(string id) => Views.OfType<Button>().Single(v => v.AutomationId == id);
        internal Picker Primary => Picker("sr5-quick-primary-picker");
        internal Picker Picker(string id) => Views.OfType<Picker>().Single(v => v.AutomationId == id);
        internal CheckBox CheckBox(string id) => Views.OfType<CheckBox>().Single(v => v.AutomationId == id);
        internal Label Label(string id) => Views.OfType<Label>().Single(v => v.AutomationId == id);
    }
}
