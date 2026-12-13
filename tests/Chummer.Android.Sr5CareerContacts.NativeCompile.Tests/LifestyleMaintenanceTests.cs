using Chummer.Android.Native;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native
{
    internal sealed record CareerLifestyleMaintenancePending;

    public sealed partial class RunnerSessionCoordinator
    {
        internal readonly Guid LifestyleId = Guid.NewGuid();
        internal int MaintenanceReads, MaintenanceWrites, MaintenancePreviews;
        internal bool Uncertain, NotApplied;
        internal Func<Task<CareerLifestyleMaintenanceScreen?>>? NextRead;
        internal CareerSocialEntry CaptureCareerSocialEntry() => Current;
        internal bool IsCareerLifestyleMaintenanceIdentityCurrent(CareerSocialEntry entry) =>
            entry.OwnerKey == Current.OwnerKey && entry.Workspace == Current.Workspace;
        internal string? CareerLifestyleMaintenanceUnavailableReason => null;

        internal CareerLifestyleMaintenanceScreen Lifestyles()
        {
            if (Uncertain && MaintenanceWrites > 0) return new(Current, new(), null, null);
            var configuration = new CharacterCreationLifestyleConfiguration(LifestyleId, "low", "Bolt Hole", "standard",
                "month", 1, 100m, 0, false, false, 0, 0, 0, 0, "", "", "", []);
            var row = new CharacterCareerLifestyleMaintenanceEntry(LifestyleId, "Bolt Hole", configuration, 2000m, null);
            return new(Current, null, new([], MaintenanceWrites == 0 || NotApplied ? [row] : [], 0), null);
        }

        internal Task<CareerLifestyleMaintenanceScreen?> LoadCareerLifestyleMaintenanceAsync(
            CareerSocialEntry entry, Func<bool> current, CancellationToken token)
        {
            ++MaintenanceReads;
            var read = NextRead;
            NextRead = null;
            return read is null ? Task.FromResult<CareerLifestyleMaintenanceScreen?>(Lifestyles()) : read();
        }

        internal Task<CareerLifestyleMaintenanceReview?> PreviewCareerLifestyleMaintenanceAsync(
            CareerLifestyleMaintenanceScreen screen, CareerLifestyleMaintenanceDraft draft, Func<bool> current, CancellationToken token)
        {
            ++MaintenancePreviews;
            var request = new CharacterCareerLifestyleMaintenanceRequest(default, Guid.NewGuid(), draft.LifestyleId,
                draft.Kind, draft.OptionId, draft.Name);
            var command = new CharacterCareerLifestyleMaintenanceCommand(request,
                new(Current.OwnerKey, default, Current.Revision, "source", "aux", "rules", "runtime", "instance"));
            var quote = new CharacterCareerLifestyleMaintenanceQuote(Guid.NewGuid(), "Low", "Core", "1",
                draft.Name, 2000m, 2000m, 1, 2000m, false);
            return Task.FromResult<CareerLifestyleMaintenanceReview?>(new(screen, new(command, quote, "preview")));
        }

        internal Task<CareerLifestyleMaintenanceResolution?> ConfirmCareerLifestyleMaintenanceAsync(
            CareerLifestyleMaintenanceReview review, Func<bool> current, CancellationToken token)
        {
            ++MaintenanceWrites;
            if (NotApplied)
                return Task.FromResult<CareerLifestyleMaintenanceResolution?>(new(CareerLifestyleMaintenanceStatus.NotApplied, Current, null));
            if (Uncertain)
                return Task.FromResult<CareerLifestyleMaintenanceResolution?>(new(CareerLifestyleMaintenanceStatus.Pending, Current, new()));
            var preview = review.Preview!;
            Current = Current with { Revision = Current.Revision + 1 };
            var receipt = new CharacterCareerLifestyleMaintenanceReceipt(preview.Command with { ExplicitlyConfirmed = true },
                preview.Quote, "command", Current.Revision, "payload", "previous", "receipt");
            return Task.FromResult<CareerLifestyleMaintenanceResolution?>(new(CareerLifestyleMaintenanceStatus.Saved, Current, null, receipt));
        }

        internal Task<CareerLifestyleMaintenanceResolution?> RecoverCareerLifestyleMaintenanceAsync(
            CareerLifestyleMaintenanceScreen screen, Func<bool> current, CancellationToken token) =>
            throw new InvalidOperationException("Reload must not trigger recovery.");
        internal void CancelCareerLifestyleMaintenance(CareerLifestyleMaintenanceReview review) { }
    }
}

internal static partial class Program
{
    private const string Maintenance = "sr5-career-lifestyle-maintenance-";
    private static bool Has(CareerLifestyleMaintenancePage page, string id) =>
        Views(page).OfType<VisualElement>().Any(view => view.IsVisible && view.AutomationId == Maintenance + id);

    private static async Task<CareerLifestyleMaintenancePage> OpenLifestylesAsync(RunnerSessionCoordinator coordinator)
    {
        var page = new CareerLifestyleMaintenancePage(coordinator, coordinator.Current);
        _ = new NavigationPage(page);
        Lifecycle(page, "OnAppearing");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        await page.CompleteInitialNavigationAsync();
        Equal(1, coordinator.MaintenanceReads, "one initial read");
        return page;
    }

    private static Task<CareerLifestyleMaintenanceScreen?> FailedRead() => throw new IOException("private read failure");

    private static async Task<CareerLifestyleMaintenancePage> AfterFailedRefreshAsync(RunnerSessionCoordinator coordinator)
    {
        var page = await OpenLifestylesAsync(coordinator);
        await ClickAsync(page, Button(page, Maintenance + "delete-" + coordinator.LifestyleId.ToString("D")));
        coordinator.NextRead = FailedRead;
        await ClickAsync(page, Button(page, Maintenance + "confirm"));
        Equal(1, coordinator.MaintenanceWrites, "one write");
        Check(Has(page, "reload") && !Has(page, "add"), "only read-only reload available");
        Check(!VisibleText(page).Contains("private"), "private read error suppressed");
        return page;
    }

    private static async Task LifestyleSaveAsync()
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await AfterFailedRefreshAsync(coordinator);
        Check(Has(page, "saved"), "confirmed result must survive failed reload");
        Equal(PhoneStrings.Get("CareerLifestyleMaintenanceSaved", "missing translation"),
            Find<Label>(page, Maintenance + "saved").Text!, "localized saved result");
        Check(Has(page, "read-error"), "refresh error shown separately");
        await ClickAsync(page, Button(page, Maintenance + "reload"));
        Check(!Has(page, "read-error"), "no stale refresh failure");
        Check(Has(page, "saved") && Has(page, "add") && !Has(page, "reload"), "confirmed result and refreshed list");
        Check(!VisibleText(page).Contains("Bolt Hole"), "deleted lifestyle no longer present");
        Equal(3, coordinator.MaintenanceReads, "reload reads once");
        Equal(1, coordinator.MaintenanceWrites, "reload does not repeat the write");
        Equal(1, coordinator.MaintenancePreviews, "reload does not prepare another change");
        await ClickAsync(page, Button(page, Maintenance + "add"));
        Check(!Has(page, "saved"), "new draft retires the previous receipt");
    }

    private static async Task LifestyleReadAsync()
    {
        var coordinator = new RunnerSessionCoordinator { NextRead = FailedRead };
        var page = await OpenLifestylesAsync(coordinator);
        Check(Has(page, "reload") && !Has(page, "saved"), "initial failure offers a read");
        await ClickAsync(page, Button(page, Maintenance + "reload"));
        Check(Has(page, "add") && !Has(page, "reload"), "recovered controls");
        Check(!Has(page, "read-error") && !VisibleText(page).Contains("could not be checked"), "successful refresh clears old failure");
        Equal(0, coordinator.MaintenanceWrites, "initial read retry is read-only");
    }

    private static async Task LifestylePendingAsync()
    {
        var coordinator = new RunnerSessionCoordinator { Uncertain = true };
        var page = await AfterFailedRefreshAsync(coordinator);
        Check(Has(page, "pending") && !Has(page, "saved"), "pending outcome stays distinct from a save");
        await ClickAsync(page, Button(page, Maintenance + "reload"));
        Check(Has(page, "recover") && !Has(page, "saved") && !Has(page, "add"), "pending outcome can only be checked");
        Equal(1, coordinator.MaintenanceWrites, "pending command not replayed");
    }

    private static async Task LifestyleNotAppliedAsync()
    {
        var coordinator = new RunnerSessionCoordinator { NotApplied = true };
        var page = await AfterFailedRefreshAsync(coordinator);
        Check(Has(page, "not-applied") && !Has(page, "saved"), "refused change stays distinct from a save");
        await ClickAsync(page, Button(page, Maintenance + "reload"));
        Check(Has(page, "not-applied") && VisibleText(page).Contains("Bolt Hole"), "unchanged lifestyle still visible");
        Equal(1, coordinator.MaintenanceWrites, "no repeat after refusal");
    }

    private static async Task LifestyleStaleAsync(string change)
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await AfterFailedRefreshAsync(coordinator);
        var delayed = new TaskCompletionSource<CareerLifestyleMaintenanceScreen?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var previous = coordinator.Lifestyles();
        coordinator.NextRead = () => delayed.Task;
        ((IButtonController)Button(page, Maintenance + "reload")).SendClicked();
        var inFlight = page.LastAction;
        Check(!inFlight.IsCompleted, "read in progress");
        if (change == "departure") Lifecycle(page, "OnDisappearing");
        else
        {
            coordinator.Current = change switch
            {
                "owner" => coordinator.Current with { OwnerKey = "owner-b" },
                "workspace" => coordinator.Current with { Workspace = "workspace-b" },
                _ => coordinator.Current with { Revision = coordinator.Current.Revision + 1 }
            };
            page.NotifyCoordinatorChanged();
            Check(Has(page, "changed") && !Has(page, "reload"), "retired page offers guidance without old actions");
        }
        Check(!Has(page, "saved") && !Has(page, "read-error") && !VisibleText(page).Contains("could not be checked"), "retired page clears status");
        delayed.SetResult(previous);
        await inFlight.WaitAsync(TimeSpan.FromSeconds(5));
        Check(!Has(page, "saved") && !Has(page, "add"), "late result cannot restore old data");
        Equal(1, coordinator.MaintenanceWrites, "late completion did not write");
    }
}
