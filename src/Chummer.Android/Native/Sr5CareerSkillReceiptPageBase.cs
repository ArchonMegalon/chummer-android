using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

/// <summary>Show a saved skill advancement only while its issuing runner still owns it.</summary>
public abstract class Sr5CareerSkillReceiptPageBase : NativePageBase
{
    private sealed record ReceiptControls(
        View Summary, View? Details, bool ShowDetails, Label Status, Button Continue);

    private ReceiptControls? _controls;
    private bool _departed;

    private protected Sr5CareerSkillReceiptPageBase(RunnerSessionCoordinator coordinator) : base(coordinator) { }

    private protected abstract bool OwnsReceipt();
    private protected abstract void RefreshSavedStatus();

    private protected void BindReceipt(View summary, View? details, Label status, Button next,
        Func<(bool Success, string Blocker)> acknowledge)
    {
        _controls = new(summary, details, details?.IsVisible == true, status, next);
        next.Clicked += async (_, _) =>
        {
            long appearance = CaptureAppearanceGeneration();
            if (!CanContinue(appearance)) return;
            await RunAsync(async () =>
            {
                if (!CanContinue(appearance)) return;
                // The typed store checks ownership again at the checkpoint mutation.
                var result = await Task.Run(acknowledge);
                if (!CanContinue(appearance)) return;
                if (!result.Success)
                {
                    await DisplayAlertAsync(Text("Receipt remains pending"), result.Blocker, Text("OK"));
                    return;
                }
                await Navigation.PopToRootAsync();
            });
        };
    }

    private bool CanContinue(long appearance) =>
        !_departed && IsCurrentAppearanceGeneration(appearance)
        && Navigation.ModalStack.Count == 0
        && (Navigation.NavigationStack.Count == 0 || ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
        && OwnsReceipt();

    protected sealed override void OnAppearing()
    {
        HideReceipt();
        base.OnAppearing();
    }

    protected sealed override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _departed = false;
        // Normal coordinator refreshes wait for the pending action to finish.
        // Privacy changes must hide the previous runner even while storage is busy.
        Coordinator.Changed -= OnPrivacyContextChanged;
        Coordinator.Changed += OnPrivacyContextChanged;
        return Task.CompletedTask;
    }

    protected sealed override void OnDisappearing()
    {
        Coordinator.Changed -= OnPrivacyContextChanged;
        HideReceipt();
        base.OnDisappearing();
    }

    private void HideReceipt()
    {
        _departed = true;
        SetPrivateFields(false);
    }

    private void OnPrivacyContextChanged(object? sender, EventArgs args)
    {
        long appearance = CaptureAppearanceGeneration();
        void RefreshCurrent()
        {
            if (IsCurrentAppearanceGeneration(appearance)) Refresh();
        }
        if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(RefreshCurrent);
        else RefreshCurrent();
    }

    protected sealed override void OnPageActionAvailabilityChanged() => Refresh();

    private void SetPrivateFields(bool owned)
    {
        if (_controls is not { } controls) return;
        controls.Summary.IsVisible = owned;
        if (controls.Details is { } details) details.IsVisible = owned && controls.ShowDetails;
        controls.Continue.IsEnabled = owned && !IsPageActionRunning;
    }

    protected sealed override void Refresh()
    {
        if (_controls is not { } controls) return;
        bool owned = !_departed && OwnsReceipt();
        SetPrivateFields(owned);
        if (!owned)
        {
            controls.Status.Text = Text("Reopen the original runner with the same account to check the saved advancement.");
            NativeTheme.BindColor(controls.Status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
            return;
        }
        RefreshSavedStatus();
    }
}
