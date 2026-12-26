// Managed boundary seams only. The damage pages, journal, shared owner store,
// Android Commit branch and MAUI controls are production code. Core dispatch,
// native lifecycle, owner transitions and dialogs are modeled, not device proof.
global using Microsoft.Maui;
global using Microsoft.Maui.Controls;
global using Microsoft.Maui.Graphics;
using Chummer.Application.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;

namespace Chummer.Presentation.Overview
{
    public sealed record CharacterOverviewState
    {
        public CharacterWorkspaceId? WorkspaceId { get; init; }
        public OwnerContextStamp? DisplayOwnerContext { get; init; }
        public DamageSession Session { get; init; } = new();
        public DamageProfile? Profile { get; init; } = new();
        public DamageRules? Rules { get; init; } = new();
        public long ContentRevision { get; init; } = 40;
        public long SavedRevision { get; init; } = 40;
        public bool IsDirty { get; init; }
        public string? Error { get; init; }
        public ConditionMonitorEditorState? ActiveConditionMonitor { get; init; }
    }
    public sealed record DamageSession(OwnerContextStamp? OwnerContext = null);
    public sealed record DamageProfile(bool Created = true);
    public sealed record DamageRules(string GameEdition = "SR5");
}
namespace Chummer.Android.Native
{
    public sealed class RunnerSessionCoordinator
    {
        private CharacterOverviewState _state = new();
        private long _notifications;
        public (long Notifications, long Selection, long Authority) SaveFeedbackContext => (_notifications, 0, 0);
        public required Func<long> ReadSavedRevision { get; init; }
        public sealed record SavedDamageAuthority(string WorkspaceId, long ContentRevision, long SavedRevision);
        internal Task<SavedDamageAuthority?> CaptureSr5CareerWizardWorkspaceAuthorityAsync(
            CancellationToken token, OwnerContextStamp? expectedOwner)
        {
            token.ThrowIfCancellationRequested();
            if (Leases != 0) throw new InvalidOperationException("Owner lease crossed the recovery read.");
            if (State.WorkspaceId is not { } id || expectedOwner is not { IsValid: true }
                || State.DisplayOwnerContext != expectedOwner || State.Session.OwnerContext != expectedOwner)
                return Task.FromResult<SavedDamageAuthority?>(null);
            long revision = ReadSavedRevision();
            return Task.FromResult<SavedDamageAuthority?>(new(id.Value, revision, revision));
        }
        public event EventHandler? Changed;
        public CharacterOverviewState State
        {
            get => _state;
            set { _state = value; _notifications++; Changed?.Invoke(this, EventArgs.Empty); }
        }
        public Func<ConditionMonitorEditRequest, Task<WorkspaceSaveReceipt?>>? Dispatch { get; set; }
        public int Calls { get; private set; }
        public int Leases { get; private set; }
        internal bool TryAcquireDamageJournalOwner(OwnerContextStamp? expected,
            CharacterWorkspaceId workspace, out IOwnerContextLease? lease)
        {
            lease = null;
            if (expected is not { IsValid: true } owner || State.DisplayOwnerContext != expected
                || State.Session.OwnerContext != expected || State.WorkspaceId != workspace) return false;
            Leases++;
            lease = new Lease(this, owner);
            return true;
        }
        private sealed class Lease(RunnerSessionCoordinator session, OwnerContextStamp stamp) : IOwnerContextLease
        {
            public OwnerContextStamp Stamp => stamp;
            public void Dispose() => session.Leases--;
        }
        internal Task<WorkspaceSaveReceipt?> TryApplyAndSaveBoundConditionMonitorEditAsync(
            ConditionMonitorEditRequest request, CharacterOverviewState expected,
            Func<bool> isCurrent, CancellationToken token)
        {
            if (State != expected || !isCurrent()) return Task.FromResult<WorkspaceSaveReceipt?>(null);
            if (Leases != 0) throw new InvalidOperationException("Owner lease crossed Core dispatch.");
            Calls++;
            return Dispatch!(request);
        }
    }
    public abstract class NativePageBase(RunnerSessionCoordinator coordinator) : ContentPage
    {
        protected RunnerSessionCoordinator Coordinator { get; } = coordinator;
        private long _appearance = 1;
        private bool _busy;
        protected bool IsPageActionRunning => _busy;
        protected virtual void OnPageActionAvailabilityChanged() { }
        public Task LastAction { get; private set; } = Task.CompletedTask;
        public List<string> Alerts { get; } = [];
        public List<string> Messages { get; } = [];
        protected virtual void Refresh() { }
        protected virtual Task PrepareForAppearanceRefreshAsync(CancellationToken token) => Task.CompletedTask;
        public async Task ModelAppearance() { await PrepareForAppearanceRefreshAsync(default); Refresh(); }
        public void ModelDeparture() => _appearance++;
        protected long CaptureAppearanceGeneration() => _appearance;
        protected bool IsCurrentAppearanceGeneration(long appearance) => _appearance == appearance;
        protected Task RunAsync(Func<Task> action)
        {
            if (_busy) return Task.CompletedTask;
            _busy = true;
            OnPageActionAvailabilityChanged();
            return LastAction = Run();
            async Task Run()
            {
                try { await action(); }
                catch (Exception e) { Alerts.Add(e.Message); }
                finally { _busy = false; OnPageActionAvailabilityChanged(); Refresh(); }
            }
        }
        protected new Task DisplayAlertAsync(string title, string message, string cancel)
        { Alerts.Add(title); Messages.Add(message); return Task.CompletedTask; }
    }
    public static class Sr5TableWizardPage
    {
        public static string ShortDigest(string value) => value[..Math.Min(12, value.Length)];
    }
    public static class NativeTheme
    {
        public static bool TechnicalDetailsEnabled { get; set; }
        public static Color Muted => Colors.Gray;
        public static Color Danger => Colors.Red;
        public static Label Eyebrow(string text) => new() { Text = text };
        public static Label Title(string text) => new() { Text = text };
        public static Label FieldLabel(string text) => new() { Text = text };
        public static Label Body(string text, Color? color = null) => new() { Text = text };
        public static ContentView Card(View content) => new() { Content = content };
        public static Button PrimaryButton(string text) => new() { Text = text };
        public static Button SecondaryButton(string text) => new() { Text = text };
        public static Border NavigationRow(string title, string subtitle, Func<Task> action, string automationId)
        {
            var row = new Border { Content = new Label { Text = title }, AutomationId = automationId };
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) => await action();
            row.GestureRecognizers.Add(tap);
            return row;
        }
    }
}
