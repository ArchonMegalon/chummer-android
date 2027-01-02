using System.Globalization;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed class CareerLifestylesPage : NativePageBase
{
    private CareerSocialEntry _entry;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40), Spacing = 14
    };
    private CareerLifestylesScreen? _screen;
    private CareerLifestylePaymentScreen? _payment;
    private CareerLifestylePaymentReview? _review;
    // A verified payment and the following list read can succeed independently.
    private CareerLifestylePaymentStatus? _paymentOutcome;
    private CancellationTokenSource? _lifetime;
    private long _renderGeneration;
    private string? _notice;
    private static string UnknownPayment => Sr5CareerFlowStrings.Text(
        "The payment result could not be checked. Reopen Lifestyles and check the original result before starting another payment.");
    private readonly VerticalStackLayout _feedback = new() { Padding = new Thickness(20, 18, 20, 0), Spacing = 8 };
    private readonly ActivityIndicator _progress = NativeTheme.WithColors(new ActivityIndicator()
    {
        AutomationId = "sr5-career-lifestyles-progress", Color = NativeTheme.Signal, HeightRequest = 24
    }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
    private readonly Label _loadingStatus = NativeTheme.Body(
        Sr5CareerFlowStrings.Text("Loading lifestyles and checking saved payments…"), NativeTheme.Muted);
    private readonly Label _busyStatus = NativeTheme.Body("", NativeTheme.Muted);

    internal CareerLifestylesPage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry)
        : base(coordinator)
    {
        _entry = entry;
        Title = Sr5CareerFlowStrings.Text("Career · Lifestyles");
        AutomationId = "sr5-career-lifestyles-page";
        _loadingStatus.AutomationId = "sr5-career-lifestyles-loading";
        _busyStatus.AutomationId = "sr5-career-lifestyles-busy";
        _feedback.Add(_progress); _feedback.Add(_loadingStatus); _feedback.Add(_busyStatus);
        var close = NativeTheme.SecondaryButton(PhoneStrings.Get("CommonClose", "Close"));
        close.AutomationId = "sr5-career-lifestyles-close";
        close.Margin = new Thickness(20, 0, 20, 20);
        bool closing = false;
        close.Clicked += async (_, _) =>
        {
            long appearance = CaptureAppearanceGeneration();
            // Closing the top page is still safe after a runner or account change.
            if (closing || !IsCurrentAppearanceGeneration(appearance)
                || Navigation.ModalStack.Count != 0 || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)) return;
            closing = true;
            try { await Navigation.PopAsync(); }
            finally { closing = false; }
        };
        var layout = new Grid
        {
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) }
        };
        layout.Add(_feedback, 0, 0);
        layout.Add(new ScrollView { Content = _body }, 0, 1);
        layout.Add(close, 0, 2);
        _body.Add(NativeTheme.Title(Title));
        Content = layout;
        SetFeedback(loading: true);
    }

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        SetFeedback(loading: true);
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // Returning from a saved maintenance change may advance revision, never owner or activation.
        if (Coordinator.IsCareerLifestylePaymentIdentityCurrent(_entry)
            && Coordinator.CaptureCareerSocialEntry() is { } fresh) AdoptEntry(fresh);
        long appearance = CaptureAppearanceGeneration();
        await LoadAsync(() => IsCurrentAppearanceGeneration(appearance)
            && Coordinator.IsCareerLifestylePaymentIdentityCurrent(_entry), cancellationToken);
    }

    private void AdoptEntry(CareerSocialEntry fresh)
    {
        if (!Coordinator.IsCareerSocialEntryCurrent(_entry))
        {
            _paymentOutcome = null;
            _notice = null;
        }
        _entry = fresh;
    }

    private async Task LoadAsync(Func<bool> currentPage, CancellationToken token)
    {
        var entry = _entry;
        bool StillCurrent() => !token.IsCancellationRequested && currentPage()
            && Coordinator.IsCareerSocialEntryCurrent(entry);
        _screen = null;
        _payment = null;
        _review = null;
        if (!StillCurrent()) return;
        try
        {
            var payment = await Coordinator.LoadCareerLifestylePaymentAsync(entry, currentPage, token);
            if (!StillCurrent()) return;
            _payment = payment;
            // A successful journal read replaces stale guidance, even when
            // there is no pending command. It does not prove a payment outcome.
            if (payment is not null) _notice = null;
            // Pending recovery does not depend on a source/section read being available.
            if (payment?.Pending is not null)
            {
                _paymentOutcome = null;
                return;
            }
            var screen = await Coordinator.LoadCareerLifestylesAsync(entry, token);
            if (StillCurrent()) _screen = screen;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // The unavailable list already offers a read-only reload. Only an
            // unresolved journal read can make a payment outcome unknown.
            if (StillCurrent() && _payment is null && _paymentOutcome is null)
                _notice = UnknownPayment;
        }
    }

    protected override void OnDisappearing()
    {
        SetFeedback();
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
        if (_review is { } review) Coordinator.CancelCareerLifestylePayment(review);
        _review = null;
        _payment = null;
        _paymentOutcome = null;
        _notice = null;
        _screen = null;
        _body.Clear();
        base.OnDisappearing();
    }

    protected override void Refresh()
    {
        SetFeedback();
        long render = ++_renderGeneration;
        long appearance = CaptureAppearanceGeneration();
        var entry = _entry;
        bool Current() => IsCurrentAppearanceGeneration(appearance) && render == _renderGeneration
            && Coordinator.IsCareerLifestylePaymentIdentityCurrent(entry)
            && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
        _body.Clear();
        _body.Add(NativeTheme.Title(Title));
        if (!Coordinator.IsCareerSocialEntryCurrent(_entry))
        {
            if (_review is { } stale) Coordinator.CancelCareerLifestylePayment(stale);
            _screen = null;
            _payment = null;
            _review = null;
            _paymentOutcome = null;
            _notice = null;
            if (!Coordinator.IsCareerLifestylePaymentIdentityCurrent(_entry))
            {
                AddNotice(PhoneStrings.Get("CareerLifestyleMaintenanceChanged",
                    "The runner or account changed. Go back and reopen Lifestyles to check your saved changes."),
                    "sr5-career-lifestyles-runner-changed");
                return;
            }
        }
        if (_notice is not null) _body.Add(NativeTheme.Body(_notice, NativeTheme.Muted));
        AddPaymentOutcome();
        if (_payment?.Pending is not null)
        {
            AddNotice("A payment is pending. Check its result before starting another payment.",
                "sr5-career-lifestyle-payment-pending");
            var pendingScreen = _payment;
            AddAction("Check payment result", "sr5-career-lifestyle-payment-recover", Current,
                async token => await CompleteAsync(await Coordinator.RecoverCareerLifestylePaymentAsync(pendingScreen, Current, token), Current, token),
                "Checking the saved payment result…");
        }
        else if (_review is { } review)
        {
            var quote = review.Preview.Quote;
            string unit = Sr5CareerFlowStrings.Text(quote.Inputs.Unit switch
            {
                CharacterLifestyleIncrementUnit.Day => "day",
                CharacterLifestyleIncrementUnit.Week => "week",
                _ => "month"
            });
            if (_screen is { } saved && DuplicateLabels(saved).TryGetValue(
                    review.Preview.Command.Request.LifestyleId, out var selected))
                _body.Add(NativeTheme.FieldLabel(selected));
            _body.Add(NativeTheme.FieldLabel(quote.Inputs.DisplayName));
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Pay for one {0} interval: {1} Nuyen",
                unit, quote.Inputs.TotalIncrementCost.ToString(CultureInfo.CurrentCulture))));
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Expense date: {0}",
                review.Preview.Command.Request.ExpenseDateLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text(
                "This adds a paid interval to the saved lifestyle. Calendar weeks and training dates stay as saved.")));
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Nuyen after payment: {0}",
                quote.NuyenAfter.ToString(CultureInfo.CurrentCulture))));
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Saved intervals after payment: {0}",
                quote.Increment.UpdatedIncrements.ToString(CultureInfo.CurrentCulture))));
            AddAction("Confirm payment", "sr5-career-lifestyle-payment-confirm", Current,
                async token => await CompleteAsync(await Coordinator.ConfirmCareerLifestylePaymentAsync(review, Current, token), Current, token),
                "Saving lifestyle payment…");
            AddAction("Cancel", "sr5-career-lifestyle-payment-cancel", Current, _ =>
            {
                Coordinator.CancelCareerLifestylePayment(review);
                _review = null;
                return Task.CompletedTask;
            });
        }
        else if (_screen is not { } screen)
        {
            AddNotice(PhoneStrings.Get("CareerLifestylesLoadFailed", "The saved lifestyles could not be loaded."),
                "sr5-career-lifestyles-unavailable");
            AddReloadAction(Current);
        }
        else
        {
            if (_payment is null)
            {
                AddNotice(Coordinator.CareerLifestylePaymentUnavailableReason
                    ?? "Lifestyle payments are unavailable. Viewing this list does not spend Nuyen.",
                    "sr5-career-lifestyles-payment-unavailable");
                if (Coordinator.CareerLifestylePaymentUnavailableReason is null) AddReloadAction(Current);
            }
            AddAction("Manage lifestyles", "sr5-career-lifestyle-maintenance-open", Current,
                async token =>
                {
                    if (!Current() || !Coordinator.IsCareerSocialEntryCurrent(_entry)) return;
                    var page = new CareerLifestyleMaintenancePage(Coordinator, _entry);
                    await Navigation.PushAsync(page);
                    await page.CompleteInitialNavigationAsync();
                });
            if (screen.Section.Lifestyles.Count == 0)
                AddNotice("This runner has no saved lifestyles.",
                    "sr5-career-lifestyles-empty");
            var duplicates = DuplicateLabels(screen);
            foreach (var lifestyle in screen.Section.Lifestyles)
                AddLifestyle(lifestyle, duplicates.GetValueOrDefault(SavedId(lifestyle)), Current);
        }
    }

    private void AddReloadAction(Func<bool> currentPage)
    {
        AddAction(PhoneStrings.Get("CareerLifestylesReload", "Reload lifestyles"), "sr5-career-lifestyles-reload", currentPage,
            async token =>
            {
                // Reload only missing reads, never replace a review or a pending result.
                if (_review is not null || _payment?.Pending is not null
                    || _screen is not null && (_payment is not null || Coordinator.CareerLifestylePaymentUnavailableReason is not null)
                    || !currentPage() || Coordinator.CaptureCareerSocialEntry() is not { } fresh || !currentPage()) return;
                AdoptEntry(fresh);
                _notice = null;
                await LoadAsync(currentPage, token);
            }, PhoneStrings.Get("CareerLifestylesReloading", "Loading saved lifestyles…"));
    }

    private static string SavedName(CharacterLifestyleSummary lifestyle)
        => string.IsNullOrWhiteSpace(lifestyle.Name) ? lifestyle.BaseLifestyle : lifestyle.Name;

    private static Guid SavedId(CharacterLifestyleSummary lifestyle)
        => lifestyle.IncrementState?.LifestyleId
            ?? (Guid.TryParse(lifestyle.Guid, out var id) ? id : Guid.Empty);

    private static Dictionary<Guid, string> DuplicateLabels(CareerLifestylesScreen screen)
        => CareerLifestyleLabels.Duplicates(screen.Section.Lifestyles.Select(item => (SavedId(item), SavedName(item))));

    private void AddLifestyle(CharacterLifestyleSummary lifestyle, string? duplicateLabel, Func<bool> currentPage)
    {
        var card = new VerticalStackLayout { Spacing = 8 };
        card.Add(NativeTheme.FieldLabel(duplicateLabel ?? SavedName(lifestyle)));
        if (duplicateLabel is not null && !string.IsNullOrWhiteSpace(lifestyle.BaseLifestyle)
            && lifestyle.BaseLifestyle != lifestyle.Name)
            card.Add(NativeTheme.Body(lifestyle.BaseLifestyle, NativeTheme.Muted));
        if (!string.IsNullOrWhiteSpace(lifestyle.CustomName))
            card.Add(NativeTheme.Body(lifestyle.CustomName, NativeTheme.Muted));
        if (lifestyle.IncrementState is { CareerMode: true } state)
        {
            string unit = state.Unit switch
            {
                CharacterLifestyleIncrementUnit.Day => Sr5CareerFlowStrings.Text("days"),
                CharacterLifestyleIncrementUnit.Week => Sr5CareerFlowStrings.Text("weeks"),
                _ => Sr5CareerFlowStrings.Text("months")
            };
            card.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Saved intervals: {0} {1}",
                state.Increments.ToString(CultureInfo.CurrentCulture), unit), NativeTheme.Muted));
            if (state.TotalIncrementCostExact)
                card.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Cost per interval: {0} Nuyen",
                    state.TotalIncrementCost.ToString(CultureInfo.CurrentCulture)), NativeTheme.Muted));
            if (state.NuyenExact)
                card.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Available: {0} Nuyen",
                    state.Nuyen.ToString(CultureInfo.CurrentCulture)), NativeTheme.Muted));
            if (_payment is { } payment)
            {
                string action = Sr5CareerFlowStrings.Text("Review one interval payment");
                var review = NativeTheme.SecondaryButton(duplicateLabel is null ? action : $"{action} · {duplicateLabel}");
                review.AutomationId = "sr5-career-lifestyle-payment-review-" + state.LifestyleId.ToString("D");
                review.Clicked += async (_, _) =>
                {
                    if (!currentPage() || _lifetime is null) return;
                    await RunWithFeedbackAsync(currentPage, "Reviewing lifestyle payment…", async () =>
                    {
                        var result = await Coordinator.PreviewCareerLifestylePaymentAsync(payment,
                            state.LifestyleId, currentPage, _lifetime.Token);
                        if (!currentPage()) return;
                        _paymentOutcome = null;
                        _review = result;
                        _notice = result is null ? Sr5CareerFlowStrings.Text("The cost for one interval is unavailable. Reopen the saved list before trying again.") : null;
                    });
                };
                card.Add(review);
            }
        }
        else
        {
            card.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("The cost for one interval is unavailable."), NativeTheme.Muted));
        }
        _body.Add(NativeTheme.Card(card));
    }

    private void AddAction(string text, string id, Func<bool> currentPage, Func<CancellationToken, Task> action,
        string? busyText = null)
    {
        var button = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text(text));
        button.AutomationId = id;
        button.Clicked += async (_, _) =>
        {
            if (!currentPage() || _lifetime is null) return;
            var token = _lifetime.Token;
            await RunWithFeedbackAsync(currentPage, busyText, async () =>
            {
                if (!currentPage()) return;
                try { await action(token); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    if (!currentPage()) return;
                    SetFeedback(busyText: "Checking the saved payment result…");
                    if (_paymentOutcome is null) _notice = UnknownPayment;
                    await LoadAsync(currentPage, token);
                }
            });
        };
        _body.Add(button);
    }

    private Task RunWithFeedbackAsync(Func<bool> currentPage, string? busyText, Func<Task> action)
        => RunAsync(async () =>
        {
            if (!currentPage()) return;
            if (busyText is not null) SetFeedback(busyText: busyText);
            try { await action(); }
            finally { if (currentPage()) SetFeedback(); }
        });

    // Display-only updates must not call Refresh: that would retire the action's Current callback.
    private void SetFeedback(bool loading = false, string? busyText = null)
    {
        _loadingStatus.IsVisible = loading;
        _busyStatus.Text = busyText is null ? "" : Sr5CareerFlowStrings.Text(busyText);
        _busyStatus.IsVisible = busyText is not null;
        _feedback.IsVisible = _progress.IsRunning = loading || busyText is not null;
    }

    private async Task CompleteAsync(CareerLifestylePaymentResolution? resolution, Func<bool> currentPage, CancellationToken token)
    {
        if (!currentPage() || token.IsCancellationRequested) return;
        if (resolution is not null) _entry = resolution.Entry;
        _paymentOutcome = resolution switch
        {
            { Status: CareerLifestylePaymentStatus.Saved, Receipt: not null } => CareerLifestylePaymentStatus.Saved,
            { Status: CareerLifestylePaymentStatus.NotApplied } => CareerLifestylePaymentStatus.NotApplied,
            _ => null
        };
        _notice = _paymentOutcome is null ? UnknownPayment : null;
        // A journal or section read may take time. Retire the old quote immediately,
        // without calling Refresh and invalidating the in-flight action.
        _body.Clear();
        _body.Add(NativeTheme.Title(Title));
        if (Coordinator.IsCareerSocialEntryCurrent(_entry)) AddPaymentOutcome();
        SetFeedback(busyText: "Loading saved lifestyles…");
        await LoadAsync(currentPage, token);
    }

    private void AddPaymentOutcome()
    {
        if (_paymentOutcome == CareerLifestylePaymentStatus.Saved)
        {
            AddNotice("Lifestyle payment saved.", "sr5-career-lifestyle-payment-saved");
        }
        else if (_paymentOutcome == CareerLifestylePaymentStatus.NotApplied)
        {
            AddNotice("No payment was saved.", "sr5-career-lifestyle-payment-not-applied");
        }
    }

    private void AddNotice(string text, string automationId)
    {
        var notice = NativeTheme.Body(Sr5CareerFlowStrings.Text(text), NativeTheme.Muted);
        notice.AutomationId = automationId;
        _body.Add(notice);
    }
}
