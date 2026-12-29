using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

/// <summary>Reads retained attribute-training purchases without entering Calendar recovery.</summary>
public sealed class Sr5TrainingPurchasesPage : NativePageBase
{
    private readonly CharacterOverviewState _entry;
    private Sr5DowntimeTrainingStore? _plans;
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20), Spacing = 12 };
    private IReadOnlyList<Sr5DowntimeTrainingPlan> _purchases = [];
    private bool _loading, _unavailable, _expired, _opening;
    private readonly long _entryActivation;
    private long _render;
    private CancellationTokenSource? _openLifetime;

    internal Sr5TrainingPurchasesPage(RunnerSessionCoordinator coordinator,
        Sr5DowntimeTrainingStore? plans = null) : base(coordinator)
    {
        _entry = coordinator.State;
        _entryActivation = coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration;
        _plans = plans;
        Title = Text("Training purchases");
        AutomationId = "sr5-training-purchases-page";
        Content = new ScrollView { Content = _body };
        _loading = true;
        Refresh();
    }

    // This route requires an already opened runner. Navigation must not initialize
    // or recover any pending operation, even if the original result is uncertain.
    protected override Task InitializeForAppearanceAsync(CancellationToken token) => Task.CompletedTask;
    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken token) => LoadAsync(token);

    protected override void OnDisappearing()
    {
        _openLifetime?.Cancel();
        _opening = false;
        _purchases = [];
        _loading = true;
        base.OnDisappearing();
    }

    private bool Current()
    {
        var state = Coordinator.State;
        if (_entry.DisplayOwnerContext is not { IsValid: true } || _entry.WorkspaceId is null
            || state.DisplayOwnerContext != _entry.DisplayOwnerContext || state.WorkspaceId != _entry.WorkspaceId
            || Coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration != _entryActivation
            || state.ContentRevision != _entry.ContentRevision || state.SavedRevision != _entry.SavedRevision)
            _expired = true;
        return !_expired;
    }

    private bool Readable() => Current() && !Coordinator.State.IsDirty
        && string.IsNullOrWhiteSpace(Coordinator.State.Error)
        && _entry.ContentRevision > 0 && _entry.ContentRevision == _entry.SavedRevision
        && Sr5CareerWizardCatalog.IsSr5CareerRunner(Coordinator.State.Profile?.Created == true,
            Coordinator.State.Rules?.GameEdition);

    private async Task LoadAsync(CancellationToken token = default)
    {
        if (_opening) return;
        long appearance = CaptureAppearanceGeneration();
        _loading = true;
        _unavailable = false;
        _purchases = [];
        Refresh();
        try
        {
            if (!Readable()) throw new InvalidOperationException();
            var owner = _entry.DisplayOwnerContext!.Value.Owner.NormalizedValue;
            var workspace = _entry.WorkspaceId!.Value.Value;
            _plans ??= Sr5DowntimeTrainingStore.CreateDefault(FileSystem.Current.AppDataDirectory);
            var plans = await Task.Run(() => _plans.Read(owner, workspace), token);
            token.ThrowIfCancellationRequested();
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            if (!Readable()) throw new InvalidOperationException();
            _purchases = plans.Where(p => p.Subject == Sr5TrainingSubject.Attribute
                && p.Phase == Sr5TrainingPlanPhase.Planned && p.AttributeAdvancement is not null)
                .OrderByDescending(p => p.AttributeAdvancement!.CompletedOn).ThenBy(p => p.OperationId).ToArray();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (IsCurrentAppearanceGeneration(appearance)) _unavailable = true;
        }
        finally
        {
            if (IsCurrentAppearanceGeneration(appearance)) { _loading = false; Refresh(); }
        }
    }

    private bool CanSelect(long appearance, long render) =>
        !_loading && !_opening && _render == render && IsCurrentAppearanceGeneration(appearance)
        && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private async Task OpenAsync(Sr5DowntimeTrainingPlan plan, long appearance, long render)
    {
        if (!CanSelect(appearance, render) || !Readable()) return;
        using var lifetime = new CancellationTokenSource();
        _openLifetime = lifetime;
        _opening = true;
        Refresh();
        try
        {
            // The journal lock can be held by a pending save. Never wait for it on the UI thread.
            var store = _plans!;
            var current = await Task.Run(() => store.Read(plan.OwnerId, plan.Binding.WorkspaceId)
                .Single(p => p.OperationId == plan.OperationId), lifetime.Token);
            if (lifetime.IsCancellationRequested || !IsCurrentAppearanceGeneration(appearance)
                || Navigation.ModalStack.Count != 0 || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)) return;
            if (current.Digest != plan.Digest || !Readable()) throw new InvalidOperationException();
            await Navigation.PushAsync(new Sr5DowntimeTrainingCompletionPage(Coordinator, store, current,
                receiptOnly: true));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (lifetime.IsCancellationRequested || !IsCurrentAppearanceGeneration(appearance)) return;
            _purchases = [];
            _unavailable = true;
        }
        finally
        {
            if (ReferenceEquals(_openLifetime, lifetime)) _openLifetime = null;
            if (IsCurrentAppearanceGeneration(appearance))
            {
                _opening = false;
                Refresh();
            }
        }
    }

    protected override void Refresh()
    {
        long render = ++_render;
        long appearance = CaptureAppearanceGeneration();
        _body.Clear();
        _body.Add(NativeTheme.Title(Title));
        if (!Current())
        {
            AddStatus("The runner or account changed. Reopen Training purchases from Career.", "expired");
            return;
        }
        _body.Add(NativeTheme.Body(Text("View past attribute training purchases without changing your runner."), NativeTheme.Muted));
        if (_loading || _opening)
        {
            _body.Add(new ActivityIndicator { IsRunning = true, AutomationId = "sr5-training-purchases-progress" });
            AddStatus(_opening ? "Checking the saved advancement…" : "Loading training purchases…", "loading");
            return;
        }
        if (_unavailable || !Readable())
            AddStatus("Training purchases are temporarily unavailable. Keep the original plan and try loading again.", "unavailable");
        else if (_purchases.Count == 0)
            AddStatus("No linked attribute training purchases for this runner.", "empty");
        else
        {
            foreach (var plan in _purchases)
            {
                var quote = plan.AttributeAdvancement!.Checkpoint.Draft.Quote;
                _body.Add(NativeTheme.NavigationRow(plan.Goal,
                    Format("{0}: {1} → {2} · {3} Karma", quote.DisplayName,
                        quote.EffectiveValue, quote.TargetValue, quote.KarmaCost),
                    () => OpenAsync(plan, appearance, render), automationId: "sr5-training-purchase-" + plan.OperationId.ToString("D")));
            }
        }
        var reload = NativeTheme.SecondaryButton(Text("Reload training purchases"));
        reload.AutomationId = "sr5-training-purchases-reload";
        reload.Clicked += async (_, _) => { if (CanSelect(appearance, render)) await LoadAsync(); };
        _body.Add(reload);
    }

    private void AddStatus(string message, string state)
    {
        var label = NativeTheme.Body(Text(message), NativeTheme.Muted);
        label.AutomationId = "sr5-training-purchases-" + state;
        _body.Add(label);
    }
}
