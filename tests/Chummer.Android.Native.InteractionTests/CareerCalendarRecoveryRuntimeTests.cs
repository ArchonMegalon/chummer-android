using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCalendarStaleReviewAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousApp = Application.Current;
            var app = new ReviewRouteApplication();
            Application.Current = app;
            var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
            try
            {
                await RunCalendarStaleReviewJourneyAsync(contentRoot, ui, window);
                ui.AssertHealthy();
            }
            finally
            {
                app.CloseWindow(window);
                Application.Current = previousApp!;
            }
        });
    }

    private static async Task RunCalendarStaleReviewJourneyAsync(
        string contentRoot, IssuedPageUiContext ui, Window window)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot);
        await runtime.LoadRunnerAsync();
        try
        {
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var original = store.Get(runtime.Id).Value!;
            Require(runtime.Services.GetRequiredService<IWorkspaceService>() is WorkspaceService
                    && runtime.Services.GetRequiredService<IWorkspaceService>() is IWorkspaceWizardMutationCapability,
                "Calendar recovery must use the registered Core workspace mutation authority.");
            var owners = runtime.Services.GetRequiredService<IOwnerContextAccessor>() as IOwnerContextLeaseAccessor;
            Require(owners is not null && owners.Capture() == runtime.Coordinator.State.DisplayOwnerContext,
                "Calendar fixture and Core must share the displayed runner owner.");
            var authority = await new RunnerSessionSr5DowntimeCalendarAuthority(runtime.Coordinator).LoadAsync();
            Require(authority.IsReady && authority.Binding!.WorkspaceId == runtime.Id.Value
                    && authority.Binding.WorkspaceRevision == original.SavedRevision && authority.Editor!.Weeks.Count == 0,
                "The isolated initial runner has no exact registered Calendar authority: " + authority.Blocker);
            RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);

            // Calling the load hook alone does not make a page current. Production
            // must continue refusing an unattached/departed appearance.
            var unattached = new Sr5DowntimeCalendarWizardPage(runtime.Coordinator);
            await InvokeTokenPageActionAsync(unattached, "PrepareForAppearanceRefreshAsync", default);
            RefreshCalendar(unattached);
            Require(!PageButton(unattached, "sr5-downtime-calendar-review").IsEnabled
                    && CalendarField<Sr5DowntimeCalendarPhoneLoadResult?>(unattached, "_load") is null,
                "An unattached Calendar page published review authority.");
            RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);

            async Task<Sr5DowntimeCalendarWizardPage> OpenAsync()
            {
                if (window.Page is Sr5DowntimeCalendarWizardPage previous)
                    IssuedPageLifecycle(previous, "OnDisappearing");
                var next = new Sr5DowntimeCalendarWizardPage(runtime.Coordinator);
                window.Page = next;
                await ui.DrainDispatchedAsyncVoidAsync();
                IssuedPageLifecycle(next, "OnDisappearing");
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(next, "OnAppearing"));
                await ui.DrainDispatchedAsyncVoidAsync();
                RefreshCalendar(next);
                Require(owners!.Capture() == runtime.Coordinator.State.DisplayOwnerContext,
                    "Calendar appearance changed the displayed Core owner.");
                return next;
            }

            var calendar = await OpenAsync();
            Require(PageButton(calendar, "sr5-downtime-calendar-review").IsEnabled,
                "Real Calendar authority is unavailable for this runner.");
            CalendarField<Entry>(calendar, "_year").Text = "2078";
            CalendarField<Entry>(calendar, "_week").Text = "12";
            await InvokePageActionAsync(calendar, "ReviewAsync");
            RefreshCalendar(calendar);
            var oldReview = CalendarField<Sr5DowntimeCalendarJournal>(calendar, "_journal");
            Require(oldReview.Phase == Sr5DowntimeCalendarJournalPhase.Review,
                "Creating a preview dispatched a Calendar mutation.");
            RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);

            var unchanged = await OpenAsync();
            Require(CalendarField<Sr5DowntimeCalendarDesktopSession>(unchanged, "_session").State.Resume.Restored
                    && !CalendarField<Sr5DowntimeCalendarDesktopSession>(unchanged, "_session").State.CanApply,
                "An unchanged review lost its resume or restored confirmation.");

            // Actual unrelated Core-owned save, not a fabricated revision in the view.
            var reward = await runtime.PrepareRewardAsync();
            await reward.ConfirmAsync();
            var rewarded = store.Get(runtime.Id).Value!;
            Require(rewarded.ContentRevision == original.ContentRevision + 1,
                "The unrelated saved reward did not advance the runner.");
            for (int reopen = 0; reopen < 2; reopen++)
            {
                calendar = await OpenAsync();
                Require(!CalendarField<bool>(calendar, "_outcomeUnknown"),
                    "An uncommitted stale review permanently locks Calendar as an unknown save.");
                Require(PageButton(calendar, "sr5-downtime-calendar-discard-review") is
                        { IsVisible: true, IsEnabled: true },
                    "A stale uncommitted preview has no explicit recovery action.");
                Require(!PageButton(calendar, "sr5-downtime-calendar-apply").IsEnabled
                        && CalendarField<Sr5DowntimeCalendarJournal>(calendar, "_journal") == oldReview,
                    "Reopening cleared the preview or granted implicit save permission.");
                RequireSameRewardDocument(rewarded, store.Get(runtime.Id).Value!);
            }
            await InvokePageActionAsync(calendar, "DiscardStaleReviewAsync");
            RefreshCalendar(calendar);
            Require(!Sr5DowntimeCalendarJournalStore.CreateDefault().TryRead(out _, out var blocker)
                    && string.IsNullOrEmpty(blocker)
                    && PageButton(calendar, "sr5-downtime-calendar-review").IsEnabled
                    && !PageButton(calendar, "sr5-downtime-calendar-apply").IsEnabled,
                "Discard did not restore fresh review without restoring confirmation.");
            RequireSameRewardDocument(rewarded, store.Get(runtime.Id).Value!);
            Require(!Sr5DowntimeCalendarJournalStore.CreateDefault().TryBeginApplying(oldReview, out _, out _, coreOwnerId: oldReview.CoreOwnerId),
                "The retained discarded review entered Applying.");

            CalendarField<Entry>(calendar, "_year").Text = "2078";
            CalendarField<Entry>(calendar, "_week").Text = "14";
            await InvokePageActionAsync(calendar, "ReviewAsync");
            var fresh = CalendarField<Sr5DowntimeCalendarJournal>(calendar, "_journal");
            var session = CalendarField<Sr5DowntimeCalendarDesktopSession>(calendar, "_session");
            Require(fresh.ActionId != oldReview.ActionId && fresh.Review.WorkspaceRevision == rewarded.SavedRevision
                    && !session.State.CanApply, "New review reused stale identity or confirmation.");
            // Explicit managed decision; native dialog interaction is separately smoke-tested.
            Require(session.TryConfirm(session.State.Preview!.PreviewDigest), "Fresh preview confirmation failed.");
            await InvokePageActionAsync(calendar, "ApplyAsync");
            RefreshCalendar(calendar);
            var saved = store.Get(runtime.Id).Value!;
            var current = await runtime.Coordinator.PrepareCareerCalendarEditAsync();
            Require(saved.ContentRevision == rewarded.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision
                    && current?.Weeks.Count == 1 && current.Weeks[0].Week == 14 && current.Weeks[0].Year == 2078,
                "Recovery failed to save the new chosen week exactly once.");
            var beforeXml = XElement.Parse(rewarded.Document.Content);
            var afterXml = XElement.Parse(saved.Document.Content);
            foreach (string element in new[] { "karma", "nuyen", "expenses", "improvements", "contacts" })
                Require(XNode.DeepEquals(beforeXml.Element(element), afterXml.Element(element)),
                    "Calendar recovery changed unrelated saved state: " + element);
            var reopened = await OpenAsync();
            Require(PageButton(reopened, "sr5-downtime-calendar-clear-applied").IsVisible
                    && !PageButton(reopened, "sr5-downtime-calendar-discard-review").IsVisible,
                "Saved receipt became discardable as an unapplied preview.");
            RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
            Console.WriteLine("PASS managed registered Core/same-owner Calendar: unattached refusal; eligible runner preview -> unrelated save -> repeated reopen -> explicit discard -> fresh confirm/save -> receipt reopen; no duplicate reward or old-preview replay.");
        }
        finally
        {
            if (window.Page is Sr5DowntimeCalendarWizardPage page)
                IssuedPageLifecycle(page, "OnDisappearing");
        }
    }
}
