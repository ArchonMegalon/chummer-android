using Chummer.Android.Native;

internal static partial class Program
{
    private const string ManageLifestyles = "sr5-career-lifestyle-maintenance-open";
    private const string Payment = "sr5-career-lifestyle-payment-";
    private const string LifestyleList = "sr5-career-lifestyles-";
    private const string UnknownPayment = "The payment result could not be checked. Reopen Lifestyles and check the original result before starting another payment.";

    private static bool PaymentHas(CareerLifestylesPage page, string id) =>
        Views(page).OfType<VisualElement>().Any(view => view.IsVisible && view.AutomationId == id);

    private static async Task<CareerLifestylesPage> OpenPaymentPageAsync(RunnerSessionCoordinator coordinator)
    {
        var page = new CareerLifestylesPage(coordinator, coordinator.Current);
        _ = new NavigationPage(page);
        Lifecycle(page, "OnAppearing");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        return page;
    }

    private static string ReviewPaymentId(RunnerSessionCoordinator coordinator) => Payment + "review-" + coordinator.LifestyleId.ToString("D");

    private static void FailNextPaymentRead(RunnerSessionCoordinator coordinator, string read)
    {
        if (read == "payment") coordinator.PaymentStateResults.Enqueue(() =>
            Task.FromException<CareerLifestylePaymentScreen?>(new IOException("private payment read failure")));
        else coordinator.PaymentListResults.Enqueue(() =>
            Task.FromException<CareerLifestylesScreen?>(new IOException("private lifestyle list failure")));
    }

    private static async Task<(CareerLifestylesPage Page, Button Review, Button Confirm)> PaymentAfterFailedConfirmAsync(
        RunnerSessionCoordinator coordinator, string read = "list")
    {
        var page = await OpenPaymentPageAsync(coordinator);
        Equal(1, coordinator.PaymentStateReads, "one initial payment state read");
        Equal(1, coordinator.PaymentListReads, "one initial lifestyle list read");
        var review = Button(page, ReviewPaymentId(coordinator));
        await ClickAsync(page, review);
        var confirm = Button(page, Payment + "confirm");
        FailNextPaymentRead(coordinator, read);
        await ClickAsync(page, confirm);
        Equal(1, coordinator.PaymentWrites.Count, "exactly one attempted payment write");
        Equal(1, coordinator.PaymentConfirms, "exactly one confirmation");
        Equal(1, coordinator.PaymentPreviews, "exactly one preview");
        PaymentUnavailable(page);
        return (page, review, confirm);
    }

    private static void PaymentUnavailable(CareerLifestylesPage page)
    {
        Check(PaymentHas(page, LifestyleList + "unavailable"), "failed read displays unavailable lifestyles");
        Check(Button(page, LifestyleList + "reload").IsEnabled, "read-only reload remains available");
        Check(!PaymentHas(page, LifestyleList + "empty"), "unavailable lifestyles are not an empty list");
        Check(!Views(page).OfType<Button>().Any(button => button.AutomationId?.StartsWith(Payment + "review-") == true),
            "failed read cannot offer a new payment");
        Check(!VisibleText(page).Contains("private"), "read diagnostics stay private");
    }

    private static void PaymentResult(CareerLifestylesPage page, CareerLifestylePaymentStatus? status)
    {
        Equal(status == CareerLifestylePaymentStatus.Saved, PaymentHas(page, Payment + "saved"), "saved feedback");
        Equal(status == CareerLifestylePaymentStatus.Pending, PaymentHas(page, Payment + "pending"), "pending feedback");
        Equal(status == CareerLifestylePaymentStatus.NotApplied,
            Views(page).OfType<Label>().Any(label => label.IsVisible && label.Text == Sr5CareerFlowStrings.Text("No payment was saved.")),
            "not-applied feedback");
        if (status == CareerLifestylePaymentStatus.Saved)
            Equal(Sr5CareerFlowStrings.Text("Lifestyle payment saved."), Find<Label>(page, Payment + "saved").Text!, "localized saved result");
        if (status is not null)
            Check(!VisibleText(page).Contains(Sr5CareerFlowStrings.Text(UnknownPayment)), "known result cannot also claim an unknown payment result");
    }

    private static (int Previews, int Confirms, int Recoveries, int Writes) PaymentMutations(RunnerSessionCoordinator coordinator) =>
        (coordinator.PaymentPreviews, coordinator.PaymentConfirms, coordinator.PaymentRecoveries, coordinator.PaymentWrites.Count);

    private static (int StateReads, int ListReads, int Previews, int Confirms, int Recoveries, int Writes) PaymentActivity(RunnerSessionCoordinator coordinator) =>
        (coordinator.PaymentStateReads, coordinator.PaymentListReads, coordinator.PaymentPreviews,
            coordinator.PaymentConfirms, coordinator.PaymentRecoveries, coordinator.PaymentWrites.Count);

    private static async Task PaymentReloadAsync(CareerLifestylesPage page, RunnerSessionCoordinator coordinator,
        CareerLifestylePaymentStatus? status)
    {
        var reload = Button(page, LifestyleList + "reload");
        int stateReads = coordinator.PaymentStateReads, listReads = coordinator.PaymentListReads;
        var mutations = PaymentMutations(coordinator);
        int revision = coordinator.Current.Revision;
        await ClickAsync(page, reload);
        Equal(stateReads + 1, coordinator.PaymentStateReads, "reload reads payment state once");
        Equal(listReads + 1, coordinator.PaymentListReads, "reload reads lifestyles once");
        Equal(mutations, PaymentMutations(coordinator), "reload cannot preview, confirm, recover or write");
        Equal(revision, coordinator.Current.Revision, "reload preserves the saved revision");
        PaymentResult(page, status);
        Check(!PaymentHas(page, LifestyleList + "unavailable") && !PaymentHas(page, LifestyleList + "reload"), "successful reload clears load errors");
        Check(!VisibleText(page).Contains(Sr5CareerFlowStrings.Text(UnknownPayment)), "successful reload clears unknown-result guidance");
        Check(Button(page, ReviewPaymentId(coordinator)).IsEnabled, "reloaded lifestyle supports a fresh review");
        var activity = PaymentActivity(coordinator);
        await ClickAsync(page, reload);
        Equal(activity, PaymentActivity(coordinator), "detached reload cannot read or write after rerender");
    }

    private static async Task PaymentSavedConfirmAsync()
    {
        var coordinator = new RunnerSessionCoordinator();
        var (page, review, confirm) = await PaymentAfterFailedConfirmAsync(coordinator);
        PaymentResult(page, CareerLifestylePaymentStatus.Saved);
        Check(coordinator.PaymentWrites.Single().ExplicitlyConfirmed, "write carries explicit confirmation");
        var activity = PaymentActivity(coordinator);
        await ClickAsync(page, confirm);
        await ClickAsync(page, review);
        Equal(activity, PaymentActivity(coordinator), "old confirm/review controls cannot repeat a payment after rerender");
        await PaymentReloadAsync(page, coordinator, CareerLifestylePaymentStatus.Saved);
        Check(VisibleText(page).Contains(Sr5CareerFlowStrings.Format("Saved intervals: {0} {1}", "1", Sr5CareerFlowStrings.Text("months"))),
            "read-only reload shows the paid interval");
        Equal((1, 1, 0, 1), PaymentMutations(coordinator), "saved confirmation remains the only write");
    }

    private static async Task PaymentSavedRecoveryAsync()
    {
        var coordinator = new RunnerSessionCoordinator();
        coordinator.SeedPaymentPending();
        var page = await OpenPaymentPageAsync(coordinator);
        PaymentResult(page, CareerLifestylePaymentStatus.Pending);
        Equal(0, coordinator.PaymentListReads, "pending recovery does not require the lifestyle list");
        var recover = Button(page, Payment + "recover");
        FailNextPaymentRead(coordinator, "payment");
        await ClickAsync(page, recover);
        PaymentUnavailable(page);
        PaymentResult(page, CareerLifestylePaymentStatus.Saved);
        Equal((0, 0, 1, 0), PaymentMutations(coordinator), "recovery looks up a retained write without dispatching it");
        var activity = PaymentActivity(coordinator);
        await ClickAsync(page, recover);
        Equal(activity, PaymentActivity(coordinator), "detached recovery cannot repeat lookup or dispatch");
        await PaymentReloadAsync(page, coordinator, CareerLifestylePaymentStatus.Saved);
        Equal((0, 0, 1, 0), PaymentMutations(coordinator), "reload after recovery remains read-only");
    }

    private static async Task PaymentNotAppliedAsync(string read)
    {
        var coordinator = new RunnerSessionCoordinator { PaymentOutcome = CareerLifestylePaymentStatus.NotApplied };
        var (page, _, confirm) = await PaymentAfterFailedConfirmAsync(coordinator, read);
        PaymentResult(page, CareerLifestylePaymentStatus.NotApplied);
        await PaymentReloadAsync(page, coordinator, CareerLifestylePaymentStatus.NotApplied);
        await ClickAsync(page, confirm);
        Equal((1, 1, 0, 1), PaymentMutations(coordinator), "refused payment is never automatically resubmitted");
    }

    private static async Task PaymentPendingAsync()
    {
        var coordinator = new RunnerSessionCoordinator
        {
            PaymentOutcome = CareerLifestylePaymentStatus.Pending,
            PaymentRecoveryOutcome = CareerLifestylePaymentStatus.Pending
        };
        var page = await OpenPaymentPageAsync(coordinator);
        await ClickAsync(page, Button(page, ReviewPaymentId(coordinator)));
        var confirm = Button(page, Payment + "confirm");
        await ClickAsync(page, confirm);
        PaymentResult(page, CareerLifestylePaymentStatus.Pending);
        Check(!PaymentHas(page, Payment + "confirm") && !PaymentHas(page, LifestyleList + "reload"), "pending payment offers recovery without another confirmation");
        var retained = coordinator.PaymentScreen().Pending;
        Check(retained is not null, "uncertain confirmation retains its original command");
        var recover = Button(page, Payment + "recover");
        await ClickAsync(page, confirm);
        await ClickAsync(page, recover);
        PaymentResult(page, CareerLifestylePaymentStatus.Pending);
        Equal(retained, coordinator.PaymentScreen().Pending, "unresolved recovery preserves command identity");
        var activity = PaymentActivity(coordinator);
        await ClickAsync(page, confirm);
        await ClickAsync(page, recover);
        Equal(activity, PaymentActivity(coordinator), "detached pending controls cannot repeat a write or lookup");
        Equal((1, 1, 1, 1), PaymentMutations(coordinator), "uncertain confirmation writes once, recovery only looks up");
        Equal(1, coordinator.PaymentListReads, "pending state never refreshes the lifestyle list");
    }

    private static async Task PaymentPreparationFailureAsync()
    {
        var coordinator = new RunnerSessionCoordinator { FailNextPaymentPreparation = true };
        int revision = coordinator.Current.Revision;
        var page = await OpenPaymentPageAsync(coordinator);
        await ClickAsync(page, Button(page, ReviewPaymentId(coordinator)));
        var confirm = Button(page, Payment + "confirm");
        await ClickAsync(page, confirm);

        Equal((2, 2, 1, 1, 0, 0), PaymentActivity(coordinator), "check the payment state and list without a write");
        Equal(revision, coordinator.Current.Revision, "failed preparation must keep the original revision");
        PaymentResult(page, null);
        Check(Button(page, ReviewPaymentId(coordinator)).IsEnabled, "fresh review is available");
        Check(VisibleText(page).Contains(Sr5CareerFlowStrings.Format("Saved intervals: {0} {1}", "0", Sr5CareerFlowStrings.Text("months"))),
            "unchanged saved intervals after failed preparation");
        Check(!VisibleText(page).Contains(Sr5CareerFlowStrings.Text(UnknownPayment)),
            "successful journal read must clear obsolete instructions to reopen the page");
        await ClickAsync(page, confirm);
        Equal((2, 2, 1, 1, 0, 0), PaymentActivity(coordinator), "old confirmation cannot dispatch");
    }

    private static async Task PaymentInitialReadFailureAsync()
    {
        var coordinator = new RunnerSessionCoordinator();
        FailNextPaymentRead(coordinator, "payment");
        var page = await OpenPaymentPageAsync(coordinator);
        PaymentUnavailable(page);
        PaymentResult(page, null);
        Check(VisibleText(page).Contains(Sr5CareerFlowStrings.Text(UnknownPayment)), "a genuinely unread payment state is described as unknown");
        await PaymentReloadAsync(page, coordinator, null);
        Equal((0, 0, 0, 0), PaymentMutations(coordinator), "initial retry cannot mutate a runner");

        // This registered entry also exercises a readable list with missing payment data.
        await PaymentReadableListReloadAsync();
        await PaymentAuthoritativeUnavailableAsync();
        await PaymentReloadFindsPendingAsync();
        await PaymentReadableListManageAsync();
        foreach (string selection in new[] { "owner", "workspace", "revision", "departure", "return", "rerender" })
            await PaymentObsoleteReadableListReloadAsync(selection);
        foreach (string selection in new[] { "owner", "workspace", "revision", "departure" })
            foreach (string read in new[] { "payment", "list" })
                foreach (bool failure in new[] { false, true })
                    await PaymentStaleReloadAsync(selection, read, failure, readableList: true);
    }

    private static async Task<CareerLifestylesPage> OpenMissingPaymentStateAsync(RunnerSessionCoordinator coordinator)
    {
        coordinator.PaymentStateResults.Enqueue(() => Task.FromResult<CareerLifestylePaymentScreen?>(null));
        var page = await OpenPaymentPageAsync(coordinator);
        Check(PaymentHas(page, LifestyleList + "payment-unavailable"), "missing payment state has contextual feedback");
        Equal(Sr5CareerFlowStrings.Text(coordinator.CareerLifestylePaymentUnavailableReason
            ?? "Lifestyle payments are unavailable. Viewing this list does not spend Nuyen."),
            Find<Label>(page, LifestyleList + "payment-unavailable").Text!, "failed read keeps recovery on this page");
        Check(!PaymentHas(page, LifestyleList + "unavailable") && !PaymentHas(page, LifestyleList + "empty"),
            "readable lifestyles are neither unavailable nor empty");
        Check(VisibleText(page).Contains("Payment home " + coordinator.Current.OwnerKey + "/" + coordinator.Current.Workspace),
            "saved lifestyle remains readable without payment data");
        Check(Button(page, ManageLifestyles).IsEnabled, "missing payment data does not block Manage");
        Check(!PaymentHas(page, ReviewPaymentId(coordinator)) && !PaymentHas(page, Payment + "confirm")
            && !PaymentHas(page, Payment + "recover") && !PaymentHas(page, Payment + "cancel"),
            "missing payment data grants no payment or discard action");
        return page;
    }

    private static async Task PaymentReadableListReloadAsync()
    {
        var coordinator = new RunnerSessionCoordinator();
        int revision = coordinator.Current.Revision;
        var page = await OpenMissingPaymentStateAsync(coordinator);
        var reload = Button(page, LifestyleList + "reload");
        Equal(PhoneStrings.Get("CareerLifestylesReload", "Reload lifestyles"), reload.Text!, "contextual reload uses existing localized label");
        Check(reload.IsEnabled, "readable list offers payment-state reload");
        coordinator.PaymentStateResults.Enqueue(() => Task.FromResult<CareerLifestylePaymentScreen?>(null));
        await ClickAsync(page, reload);
        Equal((2, 2, 0, 0, 0, 0), PaymentActivity(coordinator), "unresolved reload only rereads state and saved list");
        Check(PaymentHas(page, LifestyleList + "payment-unavailable") && Button(page, LifestyleList + "reload").IsEnabled,
            "reload remains available while payment data is still missing");
        Check(Button(page, ManageLifestyles).IsEnabled, "Manage remains available after another failed payment read");
        Check(VisibleText(page).Contains("Payment home " + coordinator.Current.OwnerKey + "/" + coordinator.Current.Workspace),
            "another failed payment read preserves the readable saved list");
        var activity = PaymentActivity(coordinator);
        await ClickAsync(page, reload);
        Equal(activity, PaymentActivity(coordinator), "detached partial-read reload cannot reread");
        reload = Button(page, LifestyleList + "reload");
        await PaymentReloadAsync(page, coordinator, null);
        Check(!PaymentHas(page, LifestyleList + "payment-unavailable"), "successful payment read clears contextual unavailability");
        Equal(revision, coordinator.Current.Revision, "read recovery preserves revision");

        await ClickAsync(page, Button(page, ReviewPaymentId(coordinator)));
        var confirm = Button(page, Payment + "confirm");
        Check(!PaymentHas(page, LifestyleList + "reload"), "review has no reload that could discard it");
        activity = PaymentActivity(coordinator);
        await ClickAsync(page, reload);
        Equal(activity, PaymentActivity(coordinator), "old reload cannot replace a payment review");
        Check(ReferenceEquals(confirm, Button(page, Payment + "confirm")), "old reload retains the current review");
        Equal(0, coordinator.PaymentCancels, "read recovery cannot cancel a review");
        Equal((1, 0, 0, 0), PaymentMutations(coordinator), "only the explicit new review previews a payment");
    }

    private static async Task PaymentAuthoritativeUnavailableAsync()
    {
        foreach (string reason in new[]
        {
            "Lifestyle payments are unavailable. Viewing this list does not spend Nuyen.",
            "Payments are unavailable because this device cannot safely track saved payments."
        })
        {
            var coordinator = new RunnerSessionCoordinator { CareerLifestylePaymentUnavailableReason = reason };
            var page = await OpenMissingPaymentStateAsync(coordinator);
            Check(!PaymentHas(page, LifestyleList + "reload"), "authoritative payment unavailability offers no read retry");
            Equal(Sr5CareerFlowStrings.Text(reason), Find<Label>(page, LifestyleList + "payment-unavailable").Text!,
                "authoritative unavailable reason is preserved");
            Equal((1, 1, 0, 0, 0, 0), PaymentActivity(coordinator), "authoritative unavailability only reads");
        }

        var changed = new RunnerSessionCoordinator();
        var changedPage = await OpenMissingPaymentStateAsync(changed);
        var reload = Button(changedPage, LifestyleList + "reload");
        changed.CareerLifestylePaymentUnavailableReason = "Lifestyle payments are unavailable. Viewing this list does not spend Nuyen.";
        var activity = PaymentActivity(changed);
        await ClickAsync(changedPage, reload);
        Equal(activity, PaymentActivity(changed), "reload rechecks authoritative unavailability before reading");
        Check(!PaymentHas(changedPage, LifestyleList + "reload"), "changed authoritative unavailability retires reload");
    }

    private static async Task PaymentReloadFindsPendingAsync()
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await OpenMissingPaymentStateAsync(coordinator);
        var reload = Button(page, LifestyleList + "reload");
        coordinator.SeedPaymentPending();
        var pending = coordinator.PaymentScreen().Pending;
        await ClickAsync(page, reload);
        Equal((2, 1, 0, 0, 0, 0), PaymentActivity(coordinator), "discovering pending payment only reads its state, without list reload or dispatch");
        PaymentResult(page, CareerLifestylePaymentStatus.Pending);
        Check(Button(page, Payment + "recover").IsEnabled, "newly discovered pending payment offers explicit result lookup");
        Check(!PaymentHas(page, LifestyleList + "reload") && !PaymentHas(page, ReviewPaymentId(coordinator))
            && !PaymentHas(page, Payment + "confirm") && !PaymentHas(page, Payment + "cancel"),
            "pending payment offers no reload, new payment or discard");
        var activity = PaymentActivity(coordinator);
        await ClickAsync(page, reload);
        Equal(activity, PaymentActivity(coordinator), "retired reload cannot replace or recover a pending payment");
        Equal(pending, coordinator.PaymentScreen().Pending, "read recovery preserves the exact pending command");
        Equal(0, coordinator.PaymentCancels, "read recovery cannot discard pending state");
    }

    private static async Task PaymentReadableListManageAsync()
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await OpenMissingPaymentStateAsync(coordinator);
        var reload = Button(page, LifestyleList + "reload");
        await ClickAsync(page, Button(page, ManageLifestyles));
        Check(page.Navigation.NavigationStack.LastOrDefault() is CareerLifestyleMaintenancePage,
            "Manage opens maintenance while payment data is unavailable");
        var activity = PaymentActivity(coordinator);
        await ClickAsync(page, reload);
        Equal(activity, PaymentActivity(coordinator), "covered page cannot reload");
        Equal((0, 0, 0, 0), PaymentMutations(coordinator), "Manage navigation never dispatches a payment");
    }

    private static async Task PaymentObsoleteReadableListReloadAsync(string selection)
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await OpenMissingPaymentStateAsync(coordinator);
        var reload = Button(page, LifestyleList + "reload");
        if (selection is "departure" or "return")
        {
            Lifecycle(page, "OnDisappearing");
            if (selection == "return")
            {
                Lifecycle(page, "OnAppearing");
                await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
        else
        {
            coordinator.Current = selection switch
            {
                "owner" => coordinator.Current with { OwnerKey = "owner-b" },
                "workspace" => coordinator.Current with { Workspace = "workspace-b" },
                "revision" => coordinator.Current with { Revision = coordinator.Current.Revision + 1 },
                _ => coordinator.Current
            };
            // Owner/workspace changes must also be rejected before the UI receives a notification.
            if (selection is "revision" or "rerender") page.NotifyCoordinatorChanged();
        }
        var activity = PaymentActivity(coordinator);
        var lastAction = page.LastAction;
        await ClickAsync(page, reload);
        Equal(activity, PaymentActivity(coordinator), "obsolete partial-read control cannot reload after " + selection);
        Check(ReferenceEquals(lastAction, page.LastAction), "obsolete reload is rejected before the action runner after " + selection);
    }

    private static async Task PaymentStaleReloadAsync(string selection, string read, bool failure, bool readableList = false)
    {
        var coordinator = new RunnerSessionCoordinator();
        CareerLifestylesPage page;
        Button? review = null, confirm = null;
        if (readableList) page = await OpenMissingPaymentStateAsync(coordinator);
        else (page, review, confirm) = await PaymentAfterFailedConfirmAsync(coordinator);
        PaymentResult(page, readableList ? null : CareerLifestylePaymentStatus.Saved);
        var priorPayment = coordinator.PaymentScreen();
        var priorList = coordinator.PaymentLifestyles();
        var paymentRead = new TaskCompletionSource<CareerLifestylePaymentScreen?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var listRead = new TaskCompletionSource<CareerLifestylesScreen?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (read == "payment") coordinator.PaymentStateResults.Enqueue(() => paymentRead.Task);
        else coordinator.PaymentListResults.Enqueue(() => listRead.Task);
        var reload = Button(page, LifestyleList + "reload");
        ((IButtonController)reload).SendClicked();
        var pending = page.LastAction;
        Check(!pending.IsCompleted, "reload remains in flight");
        var activity = PaymentActivity(coordinator);
        ((IButtonController)reload).SendClicked();
        Equal(activity, PaymentActivity(coordinator), "double-click cannot start another read");
        if (selection == "departure") Lifecycle(page, "OnDisappearing");
        else
        {
            coordinator.Current = selection switch
            {
                "owner" => coordinator.Current with { OwnerKey = "owner-b" },
                "workspace" => coordinator.Current with { Workspace = "workspace-b" },
                _ => coordinator.Current with { Revision = coordinator.Current.Revision + 1 }
            };
            page.NotifyCoordinatorChanged();
            PaymentResult(page, null);
        }
        if (failure)
        {
            if (read == "payment") paymentRead.SetException(new IOException("private late payment read"));
            else listRead.SetException(new IOException("private late lifestyle read"));
        }
        else if (read == "payment") paymentRead.SetResult(priorPayment);
        else listRead.SetResult(priorList);
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Equal(activity, PaymentActivity(coordinator), "stale completion cannot continue reads or writes");
        if (selection == "departure")
        {
            Lifecycle(page, "OnAppearing");
            await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        }
        PaymentResult(page, null);
        Check(!VisibleText(page).Contains("private") && !VisibleText(page).Contains(Sr5CareerFlowStrings.Text(UnknownPayment)),
            "stale completion cannot restore old diagnostics or payment uncertainty");
        activity = PaymentActivity(coordinator);
        await ClickAsync(page, reload);
        if (confirm is not null) await ClickAsync(page, confirm);
        if (review is not null) await ClickAsync(page, review);
        Equal(activity, PaymentActivity(coordinator), "old runner controls remain retired after rerender or reappearance");
        if (selection != "departure")
        {
            var fresh = await OpenPaymentPageAsync(coordinator);
            PaymentResult(fresh, null);
            Check(Button(fresh, ReviewPaymentId(coordinator)).IsEnabled, "current runner can load without inheriting a receipt");
        }
        Equal(readableList ? (0, 0, 0, 0) : (1, 1, 0, 1), PaymentMutations(coordinator),
            "identity changes cannot transfer or resubmit a payment");
    }

    private static async Task PaymentRevisionReloadAsync()
    {
        var coordinator = new RunnerSessionCoordinator();
        var (page, _, _) = await PaymentAfterFailedConfirmAsync(coordinator);
        PaymentResult(page, CareerLifestylePaymentStatus.Saved);
        coordinator.Current = coordinator.Current with { Revision = coordinator.Current.Revision + 1 };
        await PaymentReloadAsync(page, coordinator, null);
        Equal((1, 1, 0, 1), PaymentMutations(coordinator), "adopting a newer revision retires the receipt without another write");
    }
}
