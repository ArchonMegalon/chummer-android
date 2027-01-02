using System.Xml.Linq;
using System.Reflection;
using System.Globalization;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Microsoft.Extensions.DependencyInjection;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    private static async Task VerifyCalendarCoveredSaveAsync(NativeRewardRuntime runtime,
        IssuedPageUiContext ui, Sr5DowntimeCalendarWizardPage page,
        Sr5DowntimeCalendarJournalStore journals, CalendarReviewCheckpointBackend backend)
    {
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var original = store.Get(runtime.Id).Value!;
        var review = CalendarField<Sr5DowntimeCalendarJournal>(page, "_journal");
        var gate = CalendarField<SemaphoreSlim>(page, "_calendarOperationGate");
        foreach (bool modal in new[] { false, true })
        foreach (bool queued in new[] { false, true })
        {
            await InvokePageActionAsync(page, "ConfirmAsync");
            Require(CalendarField<Sr5DowntimeCalendarDesktopSession>(page, "_session").State.CanApply,
                "The covered-save fixture must start with an explicitly confirmed review.");
            await gate.WaitAsync();
            Task? applying = null;
            int writes = backend.Writes;
            try
            {
                if (queued)
                {
                    applying = InvokePageActionAsync(page, "ApplyAsync");
                    Require(!applying.IsCompleted, "The save did not wait for the held Calendar gate.");
                }
                if (modal) await page.Navigation.PushModalAsync(new ContentPage());
                else await page.Navigation.PushAsync(new ContentPage());
                if (!queued) applying = InvokePageActionAsync(page, "ApplyAsync");
            }
            finally { gate.Release(); }
            await applying!.WaitAsync(TimeSpan.FromSeconds(15));
            Require(backend.Writes == writes && journals.TryRead(out var retained, out _)
                && retained == review && retained.Phase == Sr5DowntimeCalendarJournalPhase.Review,
                "A covered Calendar save changed the admitted review while queued=" + queued + ", modal=" + modal);
            RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
            if (modal) await page.Navigation.PopModalAsync();
            else await page.Navigation.PopAsync();
            await ui.DrainDispatchedAsyncVoidAsync();
            RefreshCalendar(page);
        }
        await InvokePageActionAsync(page, "ConfirmAsync");
        await gate.WaitAsync();
        Task staleActivation = InvokePageActionAsync(page, "ApplyAsync");
        try
        {
            Require(!staleActivation.IsCompleted, "The identity fixture did not queue its save.");
            await runtime.Coordinator.SwitchWorkspaceAsync(
                runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == original.Id));
        }
        finally { gate.Release(); }
        await staleActivation.WaitAsync(TimeSpan.FromSeconds(15));
        Require(journals.TryRead(out var originalReview, out _) && originalReview == review,
            "A queued save adopted a replacement activation.");
        RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
        RefreshCalendar(page);
    }

    private static async Task VerifyCalendarCoveredApplyingAsync(NativeRewardRuntime runtime,
        IssuedPageUiContext ui, Sr5DowntimeCalendarWizardPage page,
        Sr5DowntimeCalendarJournalStore journals, CalendarReviewCheckpointBackend backend)
    {
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var original = store.Get(runtime.Id).Value!;
        var review = CalendarField<Sr5DowntimeCalendarJournal>(page, "_journal");
        await InvokePageActionAsync(page, "ConfirmAsync");
        backend.PauseNextWrite();
        Task applying = InvokePageActionAsync(page, "ApplyAsync");
        try
        {
            await backend.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await page.Navigation.PushModalAsync(new ContentPage());
            backend.ReleaseWrite();
            // Some hosts deliver departure with the cover; either continuation
            // must retain the admitted Applying and must never dispatch it.
            try { await applying.WaitAsync(TimeSpan.FromSeconds(15)); }
            catch (InvalidOperationException) { }
            Require(journals.TryReadRetained(out var retained, out _)
                && retained!.Phase == Sr5DowntimeCalendarJournalPhase.Applying
                && retained.ActionId == review.ActionId && retained.Review == review.Review,
                "A cover during the Applying fence lost or replaced the original save intent.");
            RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
            await page.Navigation.PopModalAsync();
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(CalendarField<object?>(page, "_editDraft") is null,
                "An uncertain mutation resurrected an editable draft.");
        }
        finally { backend.ReleaseWrite(); }
    }

    private static async Task VerifyCalendarDepartedEditDraftAsync(NativeRewardRuntime runtime,
        IssuedPageUiContext ui, Sr5DowntimeCalendarWizardPage page,
        Sr5DowntimeCalendarJournalStore journals, CalendarReviewCheckpointBackend backend)
    {
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var original = store.Get(runtime.Id).Value!;
        var notes = CalendarField<Editor>(page, "_notes");
        var color = CalendarField<Entry>(page, "_notesColor");
        string expectedNotes = notes.Text;
        string expectedColor = color.Text;
        backend.PauseNextRemove();
        Task changing = InvokePageActionAsync(page, "EditReviewAsync");
        try
        {
            await backend.RemoveStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
            IssuedPageLifecycle(page, "OnDisappearing");
            backend.ReleaseWrite();
            await changing.WaitAsync(TimeSpan.FromSeconds(15));
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
            RefreshCalendar(page);
            Require(notes.IsEnabled && notes.Text == expectedNotes && color.Text == expectedColor
                && CalendarField<Picker>(page, "_operation").SelectedIndex == 1
                && !journals.TryRead(out _, out var blocker) && string.IsNullOrEmpty(blocker),
                "Returning after durable review removal lost the editable notes or color.");
            notes.Text = "A newer draft after returning.";
            color.Text = "#334455";
            RefreshCalendar(page);
            IssuedPageLifecycle(page, "OnDisappearing");
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
            Require(notes.Text == "A newer draft after returning." && color.Text == "#334455",
                "A consumed edit draft overwrote newer notes or color on refresh/return.");
            notes.Text = expectedNotes;
            color.Text = expectedColor;
            await InvokePageActionAsync(page, "ReviewAsync");
            backend.PauseNextRemove();
            changing = InvokePageActionAsync(page, "EditReviewAsync");
            await backend.RemoveStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
            IssuedPageLifecycle(page, "OnDisappearing");
            await runtime.Coordinator.SwitchWorkspaceAsync(
                runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == original.Id));
            backend.ReleaseWrite();
            await changing.WaitAsync(TimeSpan.FromSeconds(15));
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
            Require(notes.Text != expectedNotes && color.Text != expectedColor,
                "A discarded review's draft crossed a replacement runner activation.");
            CalendarField<Picker>(page, "_operation").SelectedIndex = 1;
            notes.Text = expectedNotes;
            color.Text = expectedColor;
            RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
        }
        finally { backend.ReleaseWrite(); }
    }

    private static async Task CalendarSavedReadBudgetAsync(string contentRoot)
    {
        var owners = new ControlledLinkedOwner();
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(15));
        await runtime.LoadRunnerAsync();
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var before = store.Get(runtime.Id).Value!;
        await VerifyCalendarSavedReadBudgetAsync(runtime, owners, changeOwner: true);
        RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
    }

    // Exercise both an imported legacy runner and the real retained-rule Career
    // fixture below. Compare to the established presenter/proof path, not a
    // synthetic editor, and count actual owner-bound document reads.
    private static async Task VerifyCalendarSavedReadBudgetAsync(
        NativeRewardRuntime runtime, ControlledLinkedOwner owners, bool changeOwner = false)
    {
        var client = DispatchProxy.Create<IAfterRunCalendarProjectionClient, CalendarReadBudgetProxy>();
        var probe = (CalendarReadBudgetProxy)(object)client;
        probe.Inner = runtime.Client;
        Require(runtime.Client is IOwnerBoundWorkspaceDisplayObservationClient { SupportsNestedDisplayObservations: true },
            "The Calendar read regression requires the production nested observation capability.");
        var field = typeof(RunnerSessionCoordinator).GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var originalClient = field.GetValue(runtime.Coordinator);
        field.SetValue(runtime.Coordinator, client);
        try
        {
            var authority = new RunnerSessionSr5DowntimeCalendarAuthority(runtime.Coordinator);
            probe.Nested = false;
            var fallback = await authority.LoadAsync();
            Require(fallback.IsReady && probe.Reads >= 4,
                "An alternate Calendar client lost the existing full authority path: " + fallback.Blocker);
            probe.Nested = true;
            probe.Reads = 0;
            var observed = await authority.LoadAsync();
            Require(observed.IsReady && probe.Reads == 2 && observed.Binding == fallback.Binding
                    && System.Text.Json.JsonSerializer.Serialize(observed.Editor)
                        == System.Text.Json.JsonSerializer.Serialize(fallback.Editor),
                "Calendar must reproduce the established editor and binding with exactly two fresh document reads: " + observed.Blocker);

            probe.Reads = 0;
            probe.ChangeSecondFingerprint = true;
            Require(!(await authority.LoadAsync()).IsReady && probe.Reads == 2,
                "A changed display record must fail closed without falling back to another full Calendar read.");
            probe.ChangeSecondFingerprint = false;

            using var cancellation = new CancellationTokenSource();
            probe.Reads = 0;
            probe.AfterRead = count => { if (count == 1) cancellation.Cancel(); };
            bool canceled = false;
            try { await authority.LoadAsync(cancellation.Token); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { canceled = true; }
            Require(canceled && probe.Reads == 1, "A canceled Calendar load continued or published authority.");
            probe.AfterRead = null;

            if (changeOwner)
            {
                probe.Reads = 0;
                probe.AfterRead = count =>
                {
                    if (count != 1) return;
                    owners.Set(ContactsOwnerB);
                    owners.Set(Chummer.Contracts.Owners.OwnerScope.LocalSingleUser);
                };
                Require(!(await authority.LoadAsync()).IsReady && probe.Reads == 1,
                    "Owner ABA revived the Calendar read or triggered a compatibility retry.");
            }
            Console.WriteLine("PASS Calendar saved reads: two-read editor/binding parity, alternate-client fallback, fingerprint and cancellation fences.");
        }
        finally { field.SetValue(runtime.Coordinator, originalClient); }
    }

    internal static async Task RunCalendarStaleReviewAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousApp = Application.Current;
            var previousCulture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
            var app = new ReviewRouteApplication();
            Application.Current = app;
            var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
            try
            {
                await CalendarSavedReadBudgetAsync(contentRoot);
                await RunCalendarStaleReviewJourneyAsync(contentRoot, ui, window);
                await CalendarRecordedReceiptAdmissionAsync(contentRoot, ui, window);
                await CalendarTypedLostReplyAsync(contentRoot, ui, window);
                foreach (bool unknown in new[] { false, true })
                {
                    await CalendarTypedForegroundReplyAsync(contentRoot, ui, window, unknown, reappearBeforeReply: false);
                    await CalendarTypedForegroundReplyAsync(contentRoot, ui, window, unknown, reappearBeforeReply: true);
                }
                foreach (string transition in new[] { "owner-aba", "activation" })
                    await CalendarTypedForegroundReplyAsync(contentRoot, ui, window, unknown: true,
                        reappearBeforeReply: false, transitionBeforeReply: transition);
                await CalendarLegacySavedReplyAsync(contentRoot, ui, window, depart: false);
                await CalendarLegacySavedReplyAsync(contentRoot, ui, window, depart: true);
                await CalendarLegacySavedReplyAsync(contentRoot, ui, window, depart: true, reappearBeforeSavedReply: true);
                await CalendarLegacySavedReplyAsync(contentRoot, ui, window, depart: true, recreate: true);
                foreach (var interruption in new[] { CalendarReceiptClearInterruption.AuthorityUnavailable, CalendarReceiptClearInterruption.AppearanceLost })
                    await CalendarLegacySavedReplyAsync(contentRoot, ui, window, depart: true, recreate: true, clearInterruption: interruption);
                foreach (string transition in new[] { "owner", "owner-aba", "activation", "workspace" })
                    await CalendarLateReceiptAsync(contentRoot, ui, window, transition);
                ui.AssertHealthy();
            }
            finally
            {
                app.CloseWindow(window);
                Application.Current = previousApp!;
                CultureInfo.CurrentUICulture = previousCulture;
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
    private static async Task<Sr5DowntimeCalendarWizardPage> OpenCalendarReceiptReviewAsync(
        NativeRewardRuntime runtime, IssuedPageUiContext ui, Window window, bool confirm = true)
    {
        if (window.Page is Sr5DowntimeCalendarWizardPage previous)
            IssuedPageLifecycle(previous, "OnDisappearing");
        var page = new Sr5DowntimeCalendarWizardPage(runtime.Coordinator);
        window.Page = page;
        await ui.DrainDispatchedAsyncVoidAsync();
        IssuedPageLifecycle(page, "OnDisappearing");
        await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
        await ui.DrainDispatchedAsyncVoidAsync();
        RefreshCalendar(page);
        var review = MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == "sr5-downtime-calendar-review");
        Require(review.IsEnabled,
            "Receipt fixture did not load real Calendar authority.");
        CalendarField<Entry>(page, "_year").Text = "2078";
        CalendarField<Entry>(page, "_week").Text = "12";
        await ui.BeginAsyncVoid(() => ((IButtonController)review).SendClicked());
        await ui.DrainDispatchedAsyncVoidAsync();
        if (confirm)
        {
            var session = CalendarField<Sr5DowntimeCalendarDesktopSession>(page, "_session");
            Require(session.TryConfirm(session.State.Preview!.PreviewDigest),
                "Receipt fixture could not confirm its real reviewed week.");
        }
        return page;
    }

    private static void RequireNoEarlyCalendarReceipt(Sr5DowntimeCalendarWizardPage page, string boundary)
    {
        RefreshCalendar(page);
        Require(CalendarField<WorkspaceWizardResult?>(page, "_recordedResult") is null
                && !CalendarField<View>(page, "_receiptCard").IsVisible
                && !CalendarField<Label>(page, "_receiptStatus").IsVisible
                && !CalendarField<Label>(page, "_receiptWeek").IsVisible
                && string.IsNullOrEmpty(CalendarField<Label>(page, "_receiptWeek").Text)
                && !PageButton(page, "sr5-downtime-calendar-clear-applied").IsVisible,
            "A Legacy/obsolete reply became a typed recorded receipt at " + boundary);
        Require(!PageButton(page, "sr5-downtime-calendar-review").IsEnabled
                && !PageButton(page, "sr5-downtime-calendar-apply").IsEnabled,
            "An unresolved/obsolete Calendar operation offered another write at " + boundary);
        var visible = MinimalVisible(page).ToArray();
        Require(!visible.Any(x => x is Entry or Microsoft.Maui.Controls.Editor or Picker)
                && !visible.OfType<Button>().Any(x => x.AutomationId is "sr5-downtime-calendar-review"
                    or "sr5-downtime-calendar-edit-review" or "sr5-downtime-calendar-apply"
                    or "sr5-downtime-calendar-clear-applied")
                && !visible.OfType<Label>().Any(x => x.Text == "Calendar change saved."),
            "An unresolved/obsolete Calendar operation exposed a receipt or write control at " + boundary);
    }

    private static async Task CalendarTypedLostReplyAsync(
        string contentRoot, IssuedPageUiContext ui, Window window)
    {
        var owners = new ControlledLinkedOwner();
        await using var runtime = new NativeRewardRuntime(
            contentRoot, linkedOwners: owners, retainedRuleSources: true, creationFinalization: true);
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(15));
        PrepareActualFinalizationReadyContext(runtime);
        await runtime.Shell.InitializeAsync(default);
        await runtime.Presenter.InitializeAsync(default);
        await runtime.Presenter.LoadAsync(runtime.Id, default);
        var ready = runtime.Coordinator.LoadCreationFinalization().Value!;
        var quote = await runtime.Coordinator.ReviewCreationFinalizationAsync(ready.Binding, FinalizationFixtureCash(ready));
        Require(quote.Value is { CanConfirm: true }, "Calendar fixture finalization review failed.");
        var final = await runtime.Coordinator.ConfirmCreationFinalizationAsync(quote.Value!, "calendar-receipt-finalization");
        Require(final.Outcome == Chummer.Contracts.Characters.CharacterCreationFinalizationOutcomes.Applied,
            "Calendar fixture did not enter Career.");
        await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
        await CaptureNativeRunnerRulesAsync(runtime, runtime.Id);
        await runtime.Presenter.LoadAsync(runtime.Id, default);
        await VerifyCalendarSavedReadBudgetAsync(runtime, owners);
        var page = await OpenCalendarReceiptReviewAsync(runtime, ui, window, confirm: false);
        using var alerts = new IssuedPageAlerts(page, window, args =>
        {
            Require(args.Title == "Confirm Calendar change" && args.Accept == "Confirm",
                "Typed Calendar recovery did not use the real confirmation.");
            args.SetResult(true);
        });
        var store = (FileWorkspaceStore)runtime.Services.GetRequiredService<IWorkspaceStore>();
        var owner = owners.Capture();
        WorkspaceStoredDocument ReadSaved() =>
            store.WithCurrentRuleEnvironment(owners, owner, runtime.Id, (document, _) => document);
        var before = ReadSaved();
        var client = DispatchProxy.Create<IAfterRunCalendarProjectionClient, AfterRunCalendarProjectionProxy>();
        var mutation = (AfterRunCalendarProjectionProxy)(object)client;
        mutation.Inner = runtime.Client;
        mutation.PauseProjection = false;
        mutation.MutationFault = "lost-write-response";
        var field = typeof(CharacterOverviewPresenter).GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var originalClient = field.GetValue(runtime.Presenter);
        try
        {
            field.SetValue(runtime.Presenter, client);
            // The retained environment reopens the saved rule sources on each fenced read.
            // Use the managed Play journey's bounded wait for this slow path.
            var apply = PageButton(page, "sr5-downtime-calendar-apply");
            Require(apply.IsEnabled, "The typed Calendar review has no enabled save control.");
            await ui.BeginAsyncVoid(() => ((IButtonController)apply).SendClicked()).WaitAsync(TimeSpan.FromSeconds(110));
            await ui.DrainDispatchedAsyncVoidAsync();
            var saved = ReadSaved();
            Require(alerts.Titles.Count == 1 && mutation.ApplyCalls == 1 && mutation.ApplyResult?.Outcome == WorkspaceWizardOutcome.Applied
                    && mutation.ApplyResult.Receipt is not null && mutation.Pending is not null
                    && saved.ContentRevision == before.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision,
                $"Expected one typed retained-rule Calendar commit before reply loss, saw {mutation.ApplyCalls} dispatches, {mutation.ApplyResult?.Outcome}.");
            var receipt = mutation.ApplyResult!.Receipt!;
            Require(saved.Document.AuxiliaryState.WorkspaceWizardReceipts?.Count(r => r.OperationId == receipt.OperationId
                        && r.ReceiptDigest == receipt.ReceiptDigest) == 1,
                "The original Calendar save did not retain exactly one matching Core receipt.");
            var journalStore = Sr5DowntimeCalendarJournalStore.CreateDefault();
            Require(journalStore.TryReadRetained(out var retainedApplying, out _)
                    && retainedApplying is { Phase: Sr5DowntimeCalendarJournalPhase.Applying, CoreRequest: not null, CommittedReceipt: null }
                    && retainedApplying.CoreRequest == mutation.Pending && retainedApplying.CoreOwnerId == owner.Owner.NormalizedValue,
                "The lost typed reply did not retain the original unresolved request.");
            var applying = retainedApplying!;
            IssuedPageLifecycle(page, "OnDisappearing");
            await ui.DrainDispatchedAsyncVoidAsync();
            await runtime.Presenter.LoadAsync(runtime.Id, default);
            var lookups = new List<WorkspaceWizardResult>();
            bool acknowledged = false;
            mutation.AfterLookup = result =>
            {
                lookups.Add(result);
                // Delay only acknowledgement at the existing transport seam. The
                // original Core commit is already durable; never submit it again.
                return Task.FromResult(acknowledged ? result : new WorkspaceWizardResult(WorkspaceWizardOutcome.Unknown));
            };
            async Task ReopenAsync()
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                page = new Sr5DowntimeCalendarWizardPage(runtime.Coordinator);
                window.Page = page;
                await ui.DrainDispatchedAsyncVoidAsync();
                IssuedPageLifecycle(page, "OnDisappearing");
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                await ui.DrainDispatchedAsyncVoidAsync();
                RefreshCalendar(page);
            }
            await ReopenAsync();
            var unresolved = CalendarField<Sr5DowntimeCalendarJournal?>(page, "_journal");
            Require(lookups.Count > 0 && lookups.All(r => r.Outcome == WorkspaceWizardOutcome.Replayed
                        && r.Receipt?.ReceiptDigest == receipt.ReceiptDigest)
                    && CalendarField<bool>(page, "_outcomeUnknown") && !CalendarField<bool>(page, "_loadFailed")
                    && CalendarField<View>(page, "_outcomeUnknownCard").IsVisible
                    && CalendarField<Sr5DowntimeCalendarPhoneLoadResult?>(page, "_load") is { IsReady: true } load
                    && load.Binding!.WorkspaceRevision == saved.SavedRevision
                    && CalendarField<Sr5DowntimeCalendarDesktopSession?>(page, "_session") is null
                    && unresolved is { Phase: Sr5DowntimeCalendarJournalPhase.Applying, CommittedReceipt: null }
                    && unresolved.JournalDigest == applying.JournalDigest
                    && journalStore.TryReadRetained(out var pending, out _) && pending?.JournalDigest == applying.JournalDigest
                    && alerts.Titles.Count == 1 && mutation.ApplyCalls == 1,
                "Cold reopen acknowledged an unknown Calendar result, replaced its retained identity, or restored confirmation.");
            RequireNoEarlyCalendarReceipt(page, "cold reopen before typed acknowledgement");
            MinimalRequireNoMachineValues(page);
            RequireSameRewardDocument(saved, ReadSaved());

            acknowledged = true;
            await ReopenAsync();
            var restored = CalendarField<Sr5DowntimeCalendarJournal>(page, "_journal");
            Require(lookups.Count > 0 && lookups.All(r => r.Outcome == WorkspaceWizardOutcome.Replayed
                        && r.Receipt?.ReceiptDigest == receipt.ReceiptDigest)
                    && restored.Phase == Sr5DowntimeCalendarJournalPhase.Applied
                    && restored.IsExact() && restored.CommittedReceipt?.ReceiptDigest == receipt.ReceiptDigest
                    && restored.ActionId == applying.ActionId && restored.CoreRequest == applying.CoreRequest
                    && restored.CoreOwnerId == applying.CoreOwnerId
                    && !CalendarField<bool>(page, "_outcomeUnknown")
                    && CalendarField<Sr5DowntimeCalendarDesktopSession?>(page, "_session") is null
                    && PageButton(page, "sr5-downtime-calendar-clear-applied").IsVisible
                    && CalendarField<Label>(page, "_receiptStatus").IsVisible,
                $"Reopened Calendar did not display the recovered typed receipt ({lookups.Count} lookups, {restored?.Phase}).");
            await ReopenAsync();
            var visible = MinimalVisible(page).ToArray();
            var reentered = CalendarField<Sr5DowntimeCalendarJournal?>(page, "_journal");
            Require(reentered is { Phase: Sr5DowntimeCalendarJournalPhase.Applied }
                    && reentered.JournalDigest == restored.JournalDigest
                    && reentered.CommittedReceipt?.ReceiptDigest == receipt.ReceiptDigest
                    && !CalendarField<bool>(page, "_outcomeUnknown")
                    && CalendarField<Sr5DowntimeCalendarDesktopSession?>(page, "_session") is null
                    && visible.OfType<Button>().SingleOrDefault(x => x.AutomationId == "sr5-downtime-calendar-clear-applied") is { IsEnabled: true }
                    && visible.OfType<Label>().Count(x => x.Text == "Calendar change saved.") == 1
                    && !visible.Any(x => x is Entry or Microsoft.Maui.Controls.Editor or Picker)
                    && !visible.OfType<Button>().Any(x => x.AutomationId is "sr5-downtime-calendar-review"
                        or "sr5-downtime-calendar-edit-review" or "sr5-downtime-calendar-apply")
                    && journalStore.TryReadRetained(out var retained, out _) && retained?.JournalDigest == restored.JournalDigest
                    && alerts.Titles.Count == 1 && mutation.ApplyCalls == 1,
                "Reentry lost the original typed receipt, restored a write control, or dispatched the Calendar operation again.");
            MinimalRequireNoMachineValues(page);
            var editor = await runtime.Coordinator.PrepareCareerCalendarEditAsync();
            Require(mutation.ApplyCalls == 1 && editor?.Weeks.Count == 1
                    && editor.Weeks[0].Year == 2078 && editor.Weeks[0].Week == 12,
                "Calendar recovery changed or repeated the committed week.");
            RequireSameRewardDocument(saved, ReadSaved());
            Console.WriteLine("PASS Calendar retained-rule typed commit and lost response: cold reopen stays unresolved; delayed acknowledgement recovers only the original receipt; one saved week and no duplicate on reentry.");
        }
        finally
        {
            field.SetValue(runtime.Presenter, originalClient);
            IssuedPageLifecycle(page, "OnDisappearing");
            await ui.DrainDispatchedAsyncVoidAsync();
        }
    }


    private static async Task CalendarTypedForegroundReplyAsync(
        string contentRoot, IssuedPageUiContext ui, Window window, bool unknown, bool reappearBeforeReply,
        string? transitionBeforeReply = null)
    {
        Require(transitionBeforeReply is null || (unknown && !reappearBeforeReply
                && transitionBeforeReply is "owner-aba" or "activation"),
            "Typed Calendar selection transitions require a held Unknown reply in the same appearance.");
        var owners = new ControlledLinkedOwner();
        await using var runtime = new NativeRewardRuntime(
            contentRoot, linkedOwners: owners, retainedRuleSources: true, creationFinalization: true);
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(15));
        PrepareActualFinalizationReadyContext(runtime);
        await runtime.Shell.InitializeAsync(default);
        await runtime.Presenter.InitializeAsync(default);
        await runtime.Presenter.LoadAsync(runtime.Id, default);
        var ready = runtime.Coordinator.LoadCreationFinalization().Value!;
        var quote = await runtime.Coordinator.ReviewCreationFinalizationAsync(ready.Binding, FinalizationFixtureCash(ready));
        Require(quote.Value is { CanConfirm: true }, "Held typed Calendar fixture finalization review failed.");
        var final = await runtime.Coordinator.ConfirmCreationFinalizationAsync(quote.Value!, "calendar-foreground-finalization");
        Require(final.Outcome == Chummer.Contracts.Characters.CharacterCreationFinalizationOutcomes.Applied,
            "Held typed Calendar fixture did not enter Career.");
        await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
        await CaptureNativeRunnerRulesAsync(runtime, runtime.Id);
        await runtime.Presenter.LoadAsync(runtime.Id, default);
        var page = await OpenCalendarReceiptReviewAsync(runtime, ui, window, confirm: false);
        using var alerts = new IssuedPageAlerts(page, window, args =>
        {
            Require(args.Title == "Confirm Calendar change" && args.Accept == "Confirm",
                "Held typed Calendar save did not use the real confirmation.");
            args.SetResult(true);
        });
        var store = (FileWorkspaceStore)runtime.Services.GetRequiredService<IWorkspaceStore>();
        var owner = owners.Capture();
        WorkspaceStoredDocument ReadSaved() =>
            store.WithCurrentRuleEnvironment(owners, owner, runtime.Id, (document, _) => document);
        var before = ReadSaved();
        var client = DispatchProxy.Create<IAfterRunCalendarProjectionClient, CalendarSavedResponseProxy>();
        var mutation = (CalendarSavedResponseProxy)(object)client;
        mutation.Inner = runtime.Client;
        mutation.PauseProjection = false;
        mutation.HoldTypedResponse = true;
        mutation.ReturnUnknownTypedResponse = unknown;
        mutation.ShouldPause = () => ReadSaved() is { } saved
            && saved.ContentRevision == before.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision;
        var lookups = new List<WorkspaceWizardResult>();
        mutation.AfterLookup = result =>
        {
            lookups.Add(result);
            // Withhold acknowledgement only; Core has committed the real request.
            return Task.FromResult(unknown ? new WorkspaceWizardResult(WorkspaceWizardOutcome.Unknown) : result);
        };
        var field = typeof(CharacterOverviewPresenter).GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var originalClient = field.GetValue(runtime.Presenter);
        Task? applying = null;
        try
        {
            field.SetValue(runtime.Presenter, client);
            var save = PageButton(page, "sr5-downtime-calendar-apply");
            var review = PageButton(page, "sr5-downtime-calendar-review");
            var edit = PageButton(page, "sr5-downtime-calendar-edit-review");
            var progress = CalendarField<ActivityIndicator>(page, "_loadProgress");
            Require(save is { IsVisible: true, IsEnabled: true } && !progress.IsVisible && !progress.IsRunning,
                "The typed Calendar review must be idle before its real save control is pressed.");
            applying = ui.BeginAsyncVoid(() => ((IButtonController)save).SendClicked());
            await Task.WhenAny(mutation.Saved.Task, applying).WaitAsync(TimeSpan.FromSeconds(110));
            Require(mutation.Saved.Task.IsCompletedSuccessfully && !applying.IsCompleted
                    && mutation.ApplyResult is { Outcome: WorkspaceWizardOutcome.Applied, Receipt: not null }
                    && mutation.Pending is not null && mutation.PendingOwner == owner,
                "Calendar did not hold the original typed Core response after a single durable dispatch.");
            var receipt = mutation.ApplyResult!.Receipt!;
            var saved = ReadSaved();
            Require(saved.ContentRevision == before.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision
                    && saved.Document.AuxiliaryState.WorkspaceWizardReceipts?.Count(r => r.OperationId == receipt.OperationId
                        && r.ReceiptDigest == receipt.ReceiptDigest) == 1,
                "The held typed response did not follow exactly one saved revision with its original receipt.");
            var journalStore = Sr5DowntimeCalendarJournalStore.CreateDefault();
            var admitted = CalendarField<Sr5DowntimeCalendarJournal>(page, "_journal");
            Require(admitted is { Phase: Sr5DowntimeCalendarJournalPhase.Applying, CoreRequest: not null, CommittedReceipt: null }
                    && admitted.IsExact() && admitted.CoreRequest == mutation.Pending
                    && admitted.CoreRequest.OperationId == receipt.OperationId && admitted.CoreOwnerId == owner.Owner.NormalizedValue,
                "The held typed response lost its admitted Applying identity.");

            void RequireHeld(string boundary)
            {
                // Observe actual page feedback before the older helper refreshes it.
                Require(!applying.IsCompleted && progress is { IsVisible: true, IsRunning: true }
                        && SemanticProperties.GetDescription(progress) == "Saving calendar change…"
                        && MinimalVisible(page).Contains(progress),
                    "Typed Calendar saving progress stopped before response completion at " + boundary);
                Require(alerts.Titles.Count == 1 && mutation.ApplyCalls == 1 && mutation.SaveCalls == 0
                        && lookups.Count == 0 && runtime.Coordinator.WizardMutationDispatched
                        && ((CharacterOverviewPresenter)runtime.Presenter).LastWizardMutationRequest == admitted.CoreRequest
                        && runtime.Coordinator.LastWizardMutationResult is { Outcome: WorkspaceWizardOutcome.Unknown, Receipt: null },
                    "The held typed response prompted, dispatched, saved, or acknowledged again at " + boundary);
                Require(journalStore.TryReadRetained(out var retained, out _)
                        && retained is { Phase: Sr5DowntimeCalendarJournalPhase.Applying, CommittedReceipt: null }
                        && retained.JournalDigest == admitted.JournalDigest && retained.CoreRequest == admitted.CoreRequest
                        && retained.ActionId == admitted.ActionId && retained.CoreOwnerId == admitted.CoreOwnerId
                        && CalendarField<Sr5DowntimeCalendarJournal?>(page, "_journal")?.JournalDigest == admitted.JournalDigest,
                    "The held typed response replaced its retained operation at " + boundary);
                RequireNoEarlyCalendarReceipt(page, boundary);
                MinimalRequireNoMachineValues(page);
                RequireSameRewardDocument(saved, ReadSaved());
            }

            void AttemptDuplicateControls(string boundary)
            {
                foreach (var button in new[] { save, review, edit })
                {
                    Require(!button.IsEnabled, "An Applying Calendar control remained enabled: " + button.AutomationId);
                    int starts = ui.AsyncVoidStarts;
                    ((IButtonController)button).SendClicked();
                    Require(ui.AsyncVoidStarts == starts,
                        "A disabled Calendar control admitted an ordinary duplicate tap: " + button.AutomationId);
                    // Exercise an already-propagated callback through the real control,
                    // including the page's production action gate, without enabling it.
                    var buttonElement = typeof(Button).Assembly.GetType("Microsoft.Maui.Controls.Internals.IButtonElement", true)!;
                    var propagate = buttonElement.GetMethod("PropagateUpClicked")
                        ?? throw new InvalidOperationException("The real Calendar button's Clicked propagation is unavailable.");
                    propagate.Invoke(button, null);
                    Require(ui.AsyncVoidStarts > starts, "The duplicate Calendar callback did not reach its real handler.");
                    RequireHeld(boundary + ": " + button.AutomationId);
                }
            }

            RequireHeld("foreground response held");
            AttemptDuplicateControls("foreground duplicate controls");
            if (reappearBeforeReply)
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                int starts = ui.AsyncVoidStarts;
                // Join this appearance with the original async-void tracker after
                // release; it must wait behind the still-admitted Calendar operation.
                IssuedPageLifecycle(page, "OnAppearing");
                Require(ui.AsyncVoidStarts > starts && !applying.IsCompleted,
                    "Calendar reentry did not start while the typed response was held.");
                RequireHeld("reentry before the typed response");
                AttemptDuplicateControls("returning appearance duplicate controls");
            }
            if (transitionBeforeReply is not null)
            {
                // Change only selection authority after the real typed save is
                // durable, while its acknowledgement is still held by the proxy.
                var context = runtime.Coordinator.State;
                var activation = runtime.Coordinator.CaptureAfterRunRewardBinding(Guid.NewGuid()).ActivationGeneration;
                if (transitionBeforeReply == "owner-aba")
                {
                    owners.Set(ContactsOwnerB);
                    owners.Set(owner.Owner);
                    Require(owners.Capture().Owner == owner.Owner && owners.Capture() != owner,
                        "Typed Calendar owner ABA did not restore the owner with a different stamp.");
                }
                else
                {
                    await runtime.Coordinator.SwitchWorkspaceAsync(
                        runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                    Require(runtime.Coordinator.State.WorkspaceId == runtime.Id
                            && runtime.Coordinator.CaptureAfterRunRewardBinding(Guid.NewGuid()).ActivationGeneration != activation,
                        "Typed Calendar same-workspace transition did not advance activation.");
                }
                Require(!applying.IsCompleted
                        && !runtime.Coordinator.IsWizardReceiptSelectionCurrent(context, activation),
                    "Typed Calendar selection did not expire before the Unknown acknowledgement.");
            }
            mutation.ReleaseSaved.TrySetResult();
            await applying.WaitAsync(TimeSpan.FromSeconds(110));
            await ui.DrainDispatchedAsyncVoidAsync();
            // Do not call RefreshCalendar: completion itself must clear progress.
            var completionCounts = $"alerts={alerts.Titles.Count}, apply={mutation.ApplyCalls}, save={mutation.SaveCalls}, lookups={lookups.Count}";
            Require(!progress.IsVisible,
                $"Typed Calendar completion left progress visible ({completionCounts}).");
            Require(!progress.IsRunning,
                $"Typed Calendar completion left progress running ({completionCounts}).");
            Require(!CalendarField<bool>(page, "_calendarOperationPending"),
                $"Typed Calendar completion left its operation pending ({completionCounts}).");
            Require(!CalendarField<bool>(page, "_loading"),
                $"Typed Calendar completion left loading active ({completionCounts}).");
            Require(!CalendarField<bool>(page, "_loadFailed"),
                $"Typed Calendar completion failed its read ({completionCounts}).");
            Require(alerts.Titles.Count == 1,
                $"Typed Calendar completion expected exactly one confirmation alert ({completionCounts}).");
            Require(mutation.ApplyCalls == 1,
                $"Typed Calendar completion expected exactly one typed dispatch ({completionCounts}).");
            Require(mutation.SaveCalls == 0,
                $"Typed Calendar completion expected no separate save calls ({completionCounts}).");
            if (transitionBeforeReply is not null)
            {
                void RequireObsoleteReplyRefused(string boundary)
                {
                    Require(alerts.Titles.Count == 1 && mutation.ApplyCalls == 1 && mutation.SaveCalls == 0,
                        "Obsolete typed Calendar reply prompted, dispatched, or saved again at " + boundary);
                    Require(mutation.LookupCalls == 0 && lookups.Count == 0,
                        "Obsolete typed Calendar reply attempted receipt recovery for the wrong selection at " + boundary);
                    Require(CalendarField<Sr5DowntimeCalendarJournal?>(page, "_journal") is null
                            && CalendarField<Sr5DowntimeCalendarDesktopSession?>(page, "_session") is null
                            && CalendarField<WorkspaceWizardResult?>(page, "_recordedResult") is null,
                        "Obsolete typed Calendar reply adopted a journal, edit session, or receipt at " + boundary);
                    Require(journalStore.TryReadRetained(out var retainedApplying, out _)
                            && retainedApplying is { Phase: Sr5DowntimeCalendarJournalPhase.Applying,
                                CoreRequest: not null, CommittedReceipt: null }
                            && retainedApplying.IsExact() && retainedApplying.JournalDigest == admitted.JournalDigest
                            && retainedApplying.CoreRequest == admitted.CoreRequest
                            && retainedApplying.ActionId == admitted.ActionId
                            && retainedApplying.CoreOwnerId == admitted.CoreOwnerId,
                        "Obsolete typed Calendar reply changed the exact retained Applying operation at " + boundary);
                    RequireNoEarlyCalendarReceipt(page, boundary);
                    MinimalRequireNoMachineValues(page);
                    // The original captured owner stamp is intentionally stale
                    // after ABA; inspect the saved document under the live owner.
                    RequireSameRewardDocument(saved, store.WithCurrentRuleEnvironment(
                        owners, owners.Capture(), runtime.Id, (document, _) => document));
                }

                RequireObsoleteReplyRefused("Unknown after " + transitionBeforeReply);
                await InvokePageActionAsync(page, "ApplyAsync");
                await ui.DrainDispatchedAsyncVoidAsync();
                RequireObsoleteReplyRefused("stale Apply after " + transitionBeforeReply);
                Console.WriteLine("PASS Calendar held typed Unknown refusal after " + transitionBeforeReply
                    + "; one typed dispatch, no extra save or recovery, exact original Applying retained.");
                return;
            }
            Require(lookups.All(r => r.Outcome == WorkspaceWizardOutcome.Replayed
                        && r.Receipt?.OperationId == receipt.OperationId && r.Receipt.ReceiptDigest == receipt.ReceiptDigest)
                    && (!(unknown || reappearBeforeReply) || lookups.Count > 0),
                "Typed Calendar recovery did not read only the original committed receipt.");
            var completed = CalendarField<Sr5DowntimeCalendarJournal>(page, "_journal");
            Require(completed.IsExact() && completed.ActionId == admitted.ActionId
                    && completed.CoreRequest == admitted.CoreRequest && completed.CoreOwnerId == admitted.CoreOwnerId
                    && journalStore.TryReadRetained(out var retained, out _) && retained?.JournalDigest == completed.JournalDigest
                    && CalendarField<Sr5DowntimeCalendarDesktopSession?>(page, "_session") is null,
                "Typed Calendar completion replaced the operation or restored its confirmed edit session.");
            if (unknown)
            {
                Require(completed is { Phase: Sr5DowntimeCalendarJournalPhase.Applying, CommittedReceipt: null }
                        && completed.JournalDigest == admitted.JournalDigest
                        && runtime.Coordinator.LastWizardMutationResult is { Outcome: WorkspaceWizardOutcome.Unknown, Receipt: null }
                        && CalendarField<bool>(page, "_outcomeUnknown")
                        && CalendarField<View>(page, "_outcomeUnknownCard").IsVisible,
                    "Unknown without a receipt unlocked or falsely completed the typed Calendar operation.");
                RequireNoEarlyCalendarReceipt(page, "typed Unknown without a receipt");
            }
            else
            {
                var visible = MinimalVisible(page).ToArray();
                Require(completed.Phase == Sr5DowntimeCalendarJournalPhase.Applied
                        && completed.CommittedReceipt?.OperationId == receipt.OperationId
                        && completed.CommittedReceipt.ReceiptDigest == receipt.ReceiptDigest
                        && !CalendarField<bool>(page, "_outcomeUnknown")
                        && CalendarField<View>(page, "_receiptCard").IsVisible
                        && visible.OfType<Label>().Count(x => x.Text == "Calendar change saved.") == 1
                        && visible.OfType<Button>().SingleOrDefault(x => x.AutomationId == "sr5-downtime-calendar-clear-applied") is { IsEnabled: true }
                        && !visible.Any(x => x is Entry or Microsoft.Maui.Controls.Editor or Picker)
                        && !visible.OfType<Button>().Any(x => x.AutomationId is "sr5-downtime-calendar-review"
                            or "sr5-downtime-calendar-edit-review" or "sr5-downtime-calendar-apply"),
                    "The confirmed typed response lost its original receipt or exposed another Calendar request.");
            }
            MinimalRequireNoMachineValues(page);
            RequireSameRewardDocument(saved, ReadSaved());
            var editor = await runtime.Coordinator.PrepareCareerCalendarEditAsync();
            Require(editor?.Weeks.Count == 1 && editor.Weeks[0].Year == 2078 && editor.Weeks[0].Week == 12
                    && mutation.ApplyCalls == 1 && mutation.SaveCalls == 0,
                "Held typed Calendar completion changed or repeated the committed week.");
            RequireSameRewardDocument(saved, ReadSaved());
            Console.WriteLine("PASS Calendar held typed foreground response: "
                + (unknown ? "Unknown without a receipt" : "original confirmed receipt")
                + (reappearBeforeReply ? "; departure/reentry before completion" : "; same appearance")
                + "; progress clears only after completion, duplicate controls retain one operation and one saved week.");
        }
        finally
        {
            mutation.ReleaseSaved.TrySetResult();
            try { if (applying is not null) await applying.WaitAsync(TimeSpan.FromSeconds(110)); }
            finally
            {
                field.SetValue(runtime.Presenter, originalClient);
                IssuedPageLifecycle(page, "OnDisappearing");
                await ui.DrainDispatchedAsyncVoidAsync();
            }
        }
    }

    private static async Task CalendarRecordedReceiptAdmissionAsync(
        string contentRoot, IssuedPageUiContext ui, Window window)
    {
        var owners = new ControlledLinkedOwner();
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
        await runtime.Coordinator.InitializeAsync();
        await runtime.LoadRunnerAsync();
        var page = await OpenCalendarReceiptReviewAsync(runtime, ui, window);
        try
        {
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var original = store.Get(runtime.Id).Value!;
            var owner = owners.Capture();
            var add = CalendarField<Sr5DowntimeCalendarDesktopSession>(page, "_session").CreateAddRequest();
            var action = new WorkspaceCalendarAdd(add.ExpectedCalendarRevision, add.ExpectedSourceAuthorityDigest,
                add.NewIdentity, add.RequestedFirstYear, add.RequestedFirstWeek);
            var request = new WorkspaceWizardRequest(original.Id, original.ContentRevision,
                WorkspaceWizardTransaction.OperationIdentity(original.Id, original.ContentRevision, action), action);

            // This is an admission contract, not an imported-runner typed commit.
            // Core builds the exact receipt; it is never injected into the presenter,
            // the store, or a mutation-client response to manufacture authorization.
            var proposed = WorkspaceWizardTransaction.Build(original, request, owner.Owner.NormalizedValue,
                runtime.SourceResolver, out var receipt);
            Require(WorkspaceWizardTransaction.ValidLedger(original.Id, receipt.CommittedRevision,
                        proposed.AuxiliaryState.WorkspaceWizardReceipts)
                    && proposed.AuxiliaryState.WorkspaceWizardReceipts?.Single() == receipt
                    && proposed.Content != original.Document.Content
                    && receipt.PreviousRevision == request.ExpectedContentRevision
                    && receipt.CommittedRevision == request.ExpectedContentRevision + 1
                    && receipt.CommandDigest == WorkspaceWizardTransaction.RequestDigest(request)
                    && receipt.PayloadDigest == WorkspaceWizardTransaction.Hash(proposed.Content),
                "The contract must use a real Core-valid typed Calendar receipt.");
            var result = new WorkspaceWizardResult(WorkspaceWizardOutcome.Applied, Receipt: receipt);
            bool Admits(WorkspaceWizardRequest reviewed, WorkspaceWizardResult? observed)
                => runtime.Coordinator.IsRecordedCalendarMutationCurrent(reviewed, observed, owner,
                    owner.Owner.NormalizedValue);
            Require(runtime.Coordinator.State.ContentRevision == request.ExpectedContentRevision
                    && runtime.Coordinator.State.SavedRevision == request.ExpectedContentRevision
                    && Admits(request, result)
                    && Admits(request, new(WorkspaceWizardOutcome.Replayed, Receipt: receipt)),
                "A Core-valid recorded receipt was refused while the display still has the reviewed revision.");

            // All mismatched receipts below are also produced by Core. A failure
            // cannot be explained solely by an invented/invalid receipt digest.
            var otherOperation = request with { OperationId = Guid.NewGuid() };
            _ = WorkspaceWizardTransaction.Build(original, otherOperation, owner.Owner.NormalizedValue,
                runtime.SourceResolver, out var otherOperationReceipt);
            var otherWeek = request with { Action = action with { FirstWeek = 13 } };
            _ = WorkspaceWizardTransaction.Build(original, otherWeek, owner.Owner.NormalizedValue,
                runtime.SourceResolver, out var otherWeekReceipt);
            _ = WorkspaceWizardTransaction.Build(original, request, ContactsOwnerB.NormalizedValue,
                runtime.SourceResolver, out var otherOwnerReceipt);
            foreach (var foreign in new[] { otherOperationReceipt, otherWeekReceipt, otherOwnerReceipt })
            {
                Require(WorkspaceWizardTransaction.ValidLedger(original.Id, foreign.CommittedRevision, [foreign]),
                    "Negative admission fixture is not a coherent Core receipt.");
                Require(!Admits(request, new(WorkspaceWizardOutcome.Applied, Receipt: foreign)),
                    "Recorded admission accepted a receipt for another operation, week, or owner.");
            }
            Require(!Admits(otherWeek, result)
                    && !Admits(request with { WorkspaceId = new("another-calendar-runner") }, result)
                    && !Admits(request, null)
                    && !Admits(request, new(WorkspaceWizardOutcome.Legacy))
                    && !Admits(request, new(WorkspaceWizardOutcome.Unknown))
                    && !Admits(request, new(WorkspaceWizardOutcome.Applied))
                    && !Admits(request, new(WorkspaceWizardOutcome.Applied,
                        Receipt: receipt with { ReceiptDigest = new string('0', 64) }))
                    && !runtime.Coordinator.IsRecordedCalendarMutationCurrent(request, result, null, owner.Owner.NormalizedValue)
                    && !runtime.Coordinator.IsRecordedCalendarMutationCurrent(request, result, owner, ContactsOwnerB.NormalizedValue),
                "Recorded admission accepted a changed review, missing authority, or malformed receipt.");
            RequireSameRewardDocument(original, store.Get(original.Id).Value!);

            var originalSelection = runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == original.Id);
            await runtime.LoadRunnerAsync();
            Require(runtime.Coordinator.State.WorkspaceId != original.Id && !Admits(request, result),
                "A late recorded receipt followed the user to another workspace.");
            await runtime.Coordinator.SwitchWorkspaceAsync(originalSelection);
            Require(Admits(request, result), "Returning to the unchanged runner did not restore admission prerequisites.");
            // Activation fencing belongs to the page and is exercised below;
            // this method independently enforces the live Core owner stamp.
            owners.Set(ContactsOwnerB);
            Require(!Admits(request, result), "A late recorded receipt crossed an owner change.");
            owners.Set(Chummer.Contracts.Owners.OwnerScope.LocalSingleUser);
            Require(owners.Capture() != owner && !Admits(request, result),
                "An owner ABA transition revived the old receipt authority.");
            RequireSameRewardDocument(original, store.Get(original.Id).Value!);
            Console.WriteLine("PASS Calendar typed receipt admission contract: Core-built receipt at reviewed revision; mismatched operation/week/owner, Legacy, unknown, corrupt, workspace and owner-ABA refusal; no typed commit claimed.");
        }
        finally
        {
            IssuedPageLifecycle(page, "OnDisappearing");
            await ui.DrainDispatchedAsyncVoidAsync();
        }
    }

    private static async Task CalendarLegacySavedReplyAsync(
        string contentRoot, IssuedPageUiContext ui, Window window, bool depart, bool recreate = false,
        CalendarReceiptClearInterruption? clearInterruption = null, bool reappearBeforeSavedReply = false)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot);
        await runtime.LoadRunnerAsync();
        var page = await OpenCalendarReceiptReviewAsync(runtime, ui, window, confirm: false);
        using var trainingBackend = new TrainingRetryBackend();
        var trainingPlans = new Sr5DowntimeTrainingStore(trainingBackend);
        using var alerts = new IssuedPageAlerts(page, window, args =>
        {
            Require(args.Title == "Confirm Calendar change" && args.Accept == "Confirm",
                "Interrupted Calendar save did not use the real confirmation.");
            args.SetResult(true);
        });
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var original = store.Get(runtime.Id).Value!;
        var client = DispatchProxy.Create<IAfterRunCalendarProjectionClient, CalendarSavedResponseProxy>();
        var mutation = (CalendarSavedResponseProxy)(object)client;
        mutation.Inner = runtime.Client;
        mutation.PauseProjection = false;
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var clientField = typeof(CharacterOverviewPresenter).GetField("_client", fields)!;
        var originalClient = clientField.GetValue(runtime.Presenter);
        async Task<Sr5DowntimeCalendarWizardPage> RecreateOrdinaryCalendarAsync()
        {
            var reopened = new Sr5DowntimeCalendarWizardPage(runtime.Coordinator);
            typeof(Sr5DowntimeCalendarWizardPage).GetField("_trainingStore", fields)!.SetValue(reopened, trainingPlans);
            window.Page = reopened;
            await ui.DrainDispatchedAsyncVoidAsync();
            IssuedPageLifecycle(reopened, "OnDisappearing");
            return reopened;
        }
        mutation.ShouldPause = () => store.Get(original.Id).Value is { } saved
            && saved.ContentRevision == original.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision;
        Task? applying = null;
        try
        {
            clientField.SetValue(runtime.Presenter, client);
            var save = MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == "sr5-downtime-calendar-apply");
            Require(save.IsEnabled, "The reviewed Calendar change has no enabled save control.");
            applying = ui.BeginAsyncVoid(() => ((IButtonController)save).SendClicked());
            await Task.WhenAny(mutation.Saved.Task, applying).WaitAsync(TimeSpan.FromSeconds(30));
            Require(mutation.Saved.Task.IsCompletedSuccessfully && !applying.IsCompleted,
                "Calendar did not pause the real saved response before completion/refresh.");
            Require(alerts.Titles.Count == 1 && mutation.ApplyCalls == 1 && mutation.SaveCalls == 1
                    && mutation.ApplyResult?.Outcome == WorkspaceWizardOutcome.Legacy,
                "The imported fixture must explicitly exercise Core's Legacy path, not claim a typed commit.");
            var saved = store.Get(original.Id).Value!;
            var applyingJournal = CalendarField<Sr5DowntimeCalendarJournal>(page, "_journal");
            Require(saved.ContentRevision == original.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision
                    && applyingJournal is { Phase: Sr5DowntimeCalendarJournalPhase.Applying, CoreRequest: not null },
                "The saved-response gate was not after one durable Calendar save with the journal still locked.");
            RequireNoEarlyCalendarReceipt(page, "saved response held before completion/refresh");
            if (depart) IssuedPageLifecycle(page, "OnDisappearing");
            if (reappearBeforeSavedReply)
            {
                // BeginAsyncVoid rejects overlapping admissions. The existing Apply
                // tracker joins the real async-void callbacks when they finish.
                int starts = ui.AsyncVoidStarts;
                IssuedPageLifecycle(page, "OnAppearing");
                Require(ui.AsyncVoidStarts > starts && !applying.IsCompleted,
                    "Same-page reappearance did not start while the saved reply was held.");
                RequireNoEarlyCalendarReceipt(page, "returning appearance while the saved response is held");
                int duplicateStarts = ui.AsyncVoidStarts;
                ((IButtonController)save).SendClicked();
                Require(ui.AsyncVoidStarts == duplicateStarts,
                    "The disabled Save control admitted an ordinary duplicate tap.");
                // Deliver an already-propagated click to this real button's registered
                // handler, without enabling it or replacing any page action.
                var buttonElement = typeof(Button).Assembly.GetType("Microsoft.Maui.Controls.Internals.IButtonElement", true)!;
                var propagate = buttonElement.GetMethod("PropagateUpClicked")
                    ?? throw new InvalidOperationException("The real Save button's Clicked propagation is unavailable.");
                propagate.Invoke(save, null);
                Require(ui.AsyncVoidStarts > duplicateStarts && !applying.IsCompleted
                        && alerts.Titles.Count == 1 && mutation.ApplyCalls == 1 && mutation.SaveCalls == 1,
                    "A duplicate Save callback escaped the held operation or prompted/dispatched/saved again.");
                RequireNoEarlyCalendarReceipt(page, "duplicate Save during the returning appearance");
                Require(Sr5DowntimeCalendarJournalStore.CreateDefault().TryReadRetained(out var held, out _)
                        && held is { Phase: Sr5DowntimeCalendarJournalPhase.Applying, CoreRequest: not null }
                        && held.JournalDigest == applyingJournal.JournalDigest
                        && CalendarField<Sr5DowntimeCalendarJournal?>(page, "_journal")?.JournalDigest == held.JournalDigest,
                    "The returning appearance or duplicate Save replaced the held Applying journal.");
                RequireSameRewardDocument(saved, store.Get(original.Id).Value!);
                // Release before joining: a serialized successor may wait for Apply.
            }
            mutation.ReleaseSaved.TrySetResult();
            await applying.WaitAsync(TimeSpan.FromSeconds(30));
            await ui.DrainDispatchedAsyncVoidAsync();
            if (reappearBeforeSavedReply)
                Require(alerts.Titles.Count == 1 && mutation.ApplyCalls == 1 && mutation.SaveCalls == 1,
                    "Releasing the saved response admitted a queued duplicate Save.");
            if (!reappearBeforeSavedReply) RefreshCalendar(page);
            if (depart)
            {
                var journalStore = Sr5DowntimeCalendarJournalStore.CreateDefault();
                if (!reappearBeforeSavedReply)
                {
                    RequireNoEarlyCalendarReceipt(page, "departed page's late save reply");
                    Require(journalStore.TryReadRetained(out var retained, out _)
                            && retained is { Phase: Sr5DowntimeCalendarJournalPhase.Applying, CoreRequest: not null }
                            && retained.JournalDigest == applyingJournal.JournalDigest,
                        "Departure must retain the actual Applying operation for read-only recovery.");
                    if (recreate)
                        page = await RecreateOrdinaryCalendarAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
                var visible = MinimalVisible(page).ToArray();
                var clear = visible.OfType<Button>().SingleOrDefault(x => x.AutomationId == "sr5-downtime-calendar-clear-applied");
                var recovered = CalendarField<Sr5DowntimeCalendarJournal?>(page, "_journal");
                Require(clear is { IsEnabled: true }
                        && visible.OfType<Label>().Count(x => x.Text == "Calendar change saved.") == 1
                        && recovered is { Phase: Sr5DowntimeCalendarJournalPhase.Applied, CommittedReceipt: null }
                        && recovered.ActionId == applyingJournal.ActionId && recovered.CoreRequest == applyingJournal.CoreRequest
                        && recovered.CoreOwnerId == applyingJournal.CoreOwnerId
                        && !visible.Any(x => x is Entry or Microsoft.Maui.Controls.Editor or Picker)
                        && !visible.OfType<Button>().Any(x => x.AutomationId is "sr5-downtime-calendar-review" or "sr5-downtime-calendar-apply"),
                    "Reopening an interrupted Calendar save lost its visible receipt or offered another write.");
                MinimalRequireNoMachineValues(page);
                RequireSameRewardDocument(saved, store.Get(original.Id).Value!);
                if (recreate)
                {
                    Require(trainingBackend.Reads == 0 && !CalendarField<bool>(page, "_trainingLoaded")
                            && CalendarField<string?>(page, "_checkJournalDigest") is null && mutation.ApplyCalls == 1,
                        "Ordinary Calendar must recover retained Applying before reading optional training, without redispatch.");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    page = await RecreateOrdinaryCalendarAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    visible = MinimalVisible(page).ToArray();
                    clear = visible.OfType<Button>().SingleOrDefault(x => x.AutomationId == "sr5-downtime-calendar-clear-applied");
                    var applied = CalendarField<Sr5DowntimeCalendarJournal?>(page, "_journal");
                    Require(trainingBackend.Reads == 0 && !CalendarField<bool>(page, "_trainingLoaded")
                            && CalendarField<string?>(page, "_checkJournalDigest") is null && mutation.ApplyCalls == 1
                            && applied is { Phase: Sr5DowntimeCalendarJournalPhase.Applied, CommittedReceipt: null }
                            && applied.JournalDigest == recovered!.JournalDigest && clear is { IsEnabled: true }
                            && visible.OfType<Label>().Count(x => x.Text == "Calendar change saved.") == 1
                            && !visible.Any(x => x is Entry or Microsoft.Maui.Controls.Editor or Picker)
                            && !visible.OfType<Button>().Any(x => x.AutomationId is "sr5-downtime-calendar-review" or "sr5-downtime-calendar-apply"),
                        "Ordinary Calendar must reopen retained Applied before optional training, with the same receipt and no redispatch.");
                    MinimalRequireNoMachineValues(page);
                    RequireSameRewardDocument(saved, store.Get(original.Id).Value!);
                }
                if (clearInterruption is { } interruption)
                    await VerifyCalendarClearedReceiptRecoveryAsync(runtime, ui, page, trainingBackend, mutation, interruption);
                else
                {
                    await ui.BeginAsyncVoid(() => ((IButtonController)clear!).SendClicked());
                    await ui.DrainDispatchedAsyncVoidAsync();
                    if (recreate)
                        Require(trainingBackend.Reads == 1 && trainingBackend.Writes == 0
                                && CalendarField<bool>(page, "_trainingLoaded"),
                            "Starting another Calendar change must load the skipped training ledger exactly once without writing it.");
                    Require(!journalStore.TryReadRetained(out _, out var blocker) && string.IsNullOrEmpty(blocker)
                            && MinimalVisible(page).OfType<Button>().Any(x => x.AutomationId == "sr5-downtime-calendar-review" && x.IsEnabled),
                        "The recovered receipt's control did not return to a usable Calendar form.");
                    if (reappearBeforeSavedReply)
                    {
                        var review = MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == "sr5-downtime-calendar-review");
                        await ui.BeginAsyncVoid(() => ((IButtonController)review).SendClicked());
                        await ui.DrainDispatchedAsyncVoidAsync();
                        var fresh = CalendarField<Sr5DowntimeCalendarJournal?>(page, "_journal");
                        var session = CalendarField<Sr5DowntimeCalendarDesktopSession?>(page, "_session");
                        Require(fresh is { Phase: Sr5DowntimeCalendarJournalPhase.Review }
                                && fresh.ActionId != applyingJournal.ActionId && fresh.Review.WorkspaceRevision == saved.SavedRevision
                                && session?.State.Preview is not null && !session.State.CanApply
                                && PageButton(page, "sr5-downtime-calendar-edit-review") is { IsVisible: true, IsEnabled: true }
                                && PageButton(page, "sr5-downtime-calendar-apply") is { IsVisible: true, IsEnabled: true }
                                && !PageButton(page, "sr5-downtime-calendar-clear-applied").IsVisible,
                            "Same-page reentry lost the current edit, restored stale confirmation, or retained obsolete receipt controls.");
                        MinimalRequireNoMachineValues(page);
                    }
                }
            }
            else
            {
                Require(PageButton(page, "sr5-downtime-calendar-clear-applied").IsVisible
                        && CalendarField<Sr5DowntimeCalendarJournal>(page, "_journal") is
                            { Phase: Sr5DowntimeCalendarJournalPhase.Applied, CommittedReceipt: null }
                        && CalendarField<WorkspaceWizardResult?>(page, "_recordedResult") is null,
                    "A completed Legacy save did not recover its compatibility receipt honestly.");
            }
            Require(mutation.ApplyCalls == 1 && mutation.SaveCalls == 1,
                "Calendar refresh dispatched or persisted the saved operation again.");
            RequireSameRewardDocument(saved, store.Get(original.Id).Value!);
            Console.WriteLine("PASS Calendar Legacy durable save with its reply held before completion/refresh: no early typed receipt; "
                + (depart ? (recreate ? "new page" : reappearBeforeSavedReply ? "same page reentered before reply" : "same page")
                    + " recovers retained Applying through visible controls."
                    : "ordinary compatibility receipt after refresh."));
        }
        finally
        {
            mutation.ReleaseSaved.TrySetResult();
            try { if (applying is not null) await applying.WaitAsync(TimeSpan.FromSeconds(30)); }
            finally
            {
                clientField.SetValue(runtime.Presenter, originalClient);
                IssuedPageLifecycle(page, "OnDisappearing");
                await ui.DrainDispatchedAsyncVoidAsync();
            }
        }
    }

    private enum CalendarReceiptClearInterruption { AuthorityUnavailable, AppearanceLost }

    private static async Task VerifyCalendarClearedReceiptRecoveryAsync(
        NativeRewardRuntime runtime, IssuedPageUiContext ui, Sr5DowntimeCalendarWizardPage page,
        TrainingRetryBackend trainingBackend, CalendarSavedResponseProxy mutation, CalendarReceiptClearInterruption interruption)
    {
        var applied = CalendarField<Sr5DowntimeCalendarJournal>(page, "_journal");
        Require(applied is { Phase: Sr5DowntimeCalendarJournalPhase.Applied, Receipt: not null }
                && applied.IsExact() && trainingBackend.Reads == 0,
            "Clear recovery must start from the actual verified saved receipt with training still deferred.");
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var saved = store.Get(runtime.Id).Value!;
        var client = DispatchProxy.Create<IAfterRunCalendarProjectionClient, CalendarReadBudgetProxy>();
        var reads = (CalendarReadBudgetProxy)(object)client;
        reads.Inner = runtime.Client;
        var field = typeof(RunnerSessionCoordinator).GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var originalClient = field.GetValue(runtime.Coordinator);
        async Task ClickAsync(string id)
        {
            var button = MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == id);
            Require(button.IsEnabled, "Calendar clear recovery has no enabled control: " + id);
            await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        Task? clearing = null;
        try
        {
            if (interruption == CalendarReceiptClearInterruption.AuthorityUnavailable)
            {
                field.SetValue(runtime.Coordinator, client);
                reads.FailReads = true;
                await ClickAsync("sr5-downtime-calendar-clear-applied");
                RefreshCalendar(page);
                Require(reads.Reads > 0 && trainingBackend.Reads == 0 && !CalendarField<bool>(page, "_trainingLoaded")
                        && CalendarField<bool>(page, "_loadFailed")
                        && CalendarField<Sr5DowntimeCalendarDesktopSession?>(page, "_session") is null
                        && !PageButton(page, "sr5-downtime-calendar-review").IsEnabled
                        && !PageButton(page, "sr5-downtime-calendar-apply").IsEnabled
                        && PageButton(page, "sr5-downtime-calendar-retry-load") is { IsVisible: true, IsEnabled: true },
                    "A cleared receipt with unavailable authority must offer a read retry, never an enabled Review without a session.");
                MinimalRequireNoMachineValues(page);
                RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
                reads.FailReads = false;
                await ClickAsync("sr5-downtime-calendar-retry-load");
            }
            else
            {
                trainingBackend.PauseNextRead();
                var clear = PageButton(page, "sr5-downtime-calendar-clear-applied");
                clearing = ui.BeginAsyncVoid(() => ((IButtonController)clear).SendClicked());
                await Task.WhenAny(trainingBackend.ReadStarted.Task, clearing).WaitAsync(TimeSpan.FromSeconds(30));
                Require(trainingBackend.ReadStarted.Task.IsCompletedSuccessfully && !clearing.IsCompleted
                        && trainingBackend.Reads == 1 && trainingBackend.Writes == 0,
                    "Clearing the verified receipt did not pause its first deferred training read.");
                RefreshCalendar(page);
                Require((!PageButton(page, "sr5-downtime-calendar-review").IsEnabled
                            || CalendarField<Sr5DowntimeCalendarDesktopSession?>(page, "_session") is not null)
                        && !PageButton(page, "sr5-downtime-calendar-apply").IsEnabled,
                    "Deferred training exposed an enabled Calendar Review without a session.");
                IssuedPageLifecycle(page, "OnDisappearing");
                trainingBackend.ReleaseRead();
                await clearing.WaitAsync(TimeSpan.FromSeconds(30));
                await ui.DrainDispatchedAsyncVoidAsync();
                RefreshCalendar(page);
                Require(!PageButton(page, "sr5-downtime-calendar-review").IsEnabled
                        && !PageButton(page, "sr5-downtime-calendar-apply").IsEnabled,
                    "A departed appearance offered Calendar write permission after its late training read.");
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            RefreshCalendar(page);
            var session = CalendarField<Sr5DowntimeCalendarDesktopSession?>(page, "_session");
            Require(session is not null && !session.State.CanApply
                    && CalendarField<Sr5DowntimeCalendarPhoneLoadResult?>(page, "_load") is { IsReady: true }
                    && !CalendarField<bool>(page, "_loadFailed") && !CalendarField<bool>(page, "_outcomeUnknown")
                    && CalendarField<bool>(page, "_trainingLoaded") && trainingBackend.Writes == 0
                    && PageButton(page, "sr5-downtime-calendar-review") is { IsVisible: true, IsEnabled: true }
                    && !PageButton(page, "sr5-downtime-calendar-apply").IsEnabled
                    && !PageButton(page, "sr5-downtime-calendar-clear-applied").IsVisible
                    && !Sr5DowntimeCalendarJournalStore.CreateDefault().TryReadRetained(out _, out var blocker)
                    && string.IsNullOrEmpty(blocker),
                "Retry/reappearance stranded the cleared receipt instead of restoring a usable, unconfirmed Calendar session.");
            await ClickAsync("sr5-downtime-calendar-review");
            var review = CalendarField<Sr5DowntimeCalendarJournal?>(page, "_journal");
            Require(review is { Phase: Sr5DowntimeCalendarJournalPhase.Review }
                    && review.ActionId != applied.ActionId && session!.State.Preview is not null && !session.State.CanApply
                    && mutation.ApplyCalls == 1 && trainingBackend.Writes == 0,
                "The recovered Review control did not create a fresh unconfirmed preview, or replayed the saved mutation.");
            RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
            Console.WriteLine("PASS ordinary Calendar verified receipt clear: " + interruption
                + "; usable fresh review after read retry/reappearance, no duplicate mutation or training write.");
        }
        finally
        {
            trainingBackend.ReleaseRead();
            try { if (clearing is not null) await clearing.WaitAsync(TimeSpan.FromSeconds(30)); }
            finally { field.SetValue(runtime.Coordinator, originalClient); }
        }
    }

    private static async Task CalendarLateReceiptAsync(
        string contentRoot, IssuedPageUiContext ui, Window window, string transition)
    {
        var owners = new ControlledLinkedOwner();
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
        await runtime.Coordinator.InitializeAsync();
        await runtime.LoadRunnerAsync();
        var page = await OpenCalendarReceiptReviewAsync(runtime, ui, window);
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var original = store.Get(runtime.Id).Value!;
        var client = DispatchProxy.Create<IAfterRunCalendarProjectionClient, CalendarSavedResponseProxy>();
        var probe = (CalendarSavedResponseProxy)(object)client;
        probe.Inner = runtime.Client;
        probe.PauseProjection = false;
        probe.ShouldPause = () => false;
        var observed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        probe.AfterLookup = async result =>
        {
            probe.AfterLookup = null;
            observed.TrySetResult();
            await release.Task;
            return result; // The actual Core reply, never a fabricated receipt.
        };
        var field = typeof(CharacterOverviewPresenter).GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var originalClient = field.GetValue(runtime.Presenter);
        Task? applying = null;
        try
        {
            field.SetValue(runtime.Presenter, client);
            applying = InvokePageActionAsync(page, "ApplyAsync");
            await Task.WhenAny(observed.Task, applying).WaitAsync(TimeSpan.FromSeconds(30));
            Require(observed.Task.IsCompletedSuccessfully && !applying.IsCompleted
                    && probe.ApplyResult?.Outcome == WorkspaceWizardOutcome.Legacy,
                "Late-reply fixture did not reach its real Legacy receipt lookup.");
            var saved = store.Get(original.Id).Value!;
            Require(saved.ContentRevision == original.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision,
                "Late-reply transition started before the Calendar save was durable.");
            var journalStore = Sr5DowntimeCalendarJournalStore.CreateDefault();
            Require(journalStore.TryReadRetained(out var applyingJournal, out _)
                    && applyingJournal is { Phase: Sr5DowntimeCalendarJournalPhase.Applying, CoreRequest: not null }
                    && probe.ApplyCalls == 1 && probe.SaveCalls == 1,
                "Late-reply transition did not retain the single dispatched and saved Applying operation.");
            RequireNoEarlyCalendarReceipt(page, "pending receipt lookup");
            var owner = owners.Capture();
            var activation = runtime.Coordinator.CaptureAfterRunRewardBinding(Guid.NewGuid()).ActivationGeneration;
            if (transition is "owner" or "owner-aba")
            {
                owners.Set(ContactsOwnerB);
                if (transition == "owner-aba") owners.Set(Chummer.Contracts.Owners.OwnerScope.LocalSingleUser);
                Require(owners.Capture() != owner, "Owner transition did not change the live owner stamp.");
            }
            else if (transition == "activation")
            {
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == original.Id));
                Require(runtime.Coordinator.CaptureAfterRunRewardBinding(Guid.NewGuid()).ActivationGeneration != activation,
                    "The same-workspace transition did not advance activation.");
            }
            else
            {
                await runtime.LoadRunnerAsync();
                Require(runtime.Coordinator.State.WorkspaceId != original.Id,
                    "The workspace transition did not activate another runner.");
            }
            release.TrySetResult();
            await applying.WaitAsync(TimeSpan.FromSeconds(30));
            await ui.DrainDispatchedAsyncVoidAsync();
            RequireNoEarlyCalendarReceipt(page, "late reply after " + transition);
            int dispatches = probe.ApplyCalls, saves = probe.SaveCalls;
            Require(dispatches == 1 && saves == 1, "A late receipt dispatched or saved the Calendar operation again.");
            await InvokePageActionAsync(page, "ApplyAsync");
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(probe.ApplyCalls == dispatches && probe.SaveCalls == saves,
                "A stale Apply dispatched or saved the Calendar operation again.");
            RequireNoEarlyCalendarReceipt(page, "stale Apply after " + transition);
            Require(journalStore.TryReadRetained(out var retained, out _)
                    && retained is { Phase: Sr5DowntimeCalendarJournalPhase.Applying, CoreRequest: not null }
                    && retained.JournalDigest == applyingJournal!.JournalDigest,
                "A late receipt or stale Apply changed the retained Applying journal.");
            RequireSameRewardDocument(saved, store.Get(original.Id).Value!);
            Console.WriteLine("PASS Calendar late real Legacy receipt refusal after " + transition + "; no duplicate save.");
        }
        finally
        {
            release.TrySetResult();
            try { if (applying is not null) await applying.WaitAsync(TimeSpan.FromSeconds(30)); }
            finally
            {
                field.SetValue(runtime.Presenter, originalClient);
                IssuedPageLifecycle(page, "OnDisappearing");
                await ui.DrainDispatchedAsyncVoidAsync();
            }
        }
    }
}

// Count real reads and corrupt only returned read evidence in refusal cases.
public class CalendarReadBudgetProxy : DispatchProxy
{
    internal IChummerClient Inner = null!;
    internal bool Nested = true;
    internal int Reads;
    internal bool FailReads;
    internal bool ChangeSecondFingerprint;
    internal Action<int>? AfterRead;

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == "get_SupportsNestedDisplayObservations") return Nested;
        if (method.Name == nameof(IChummerClient.GetWorkspaceAsync)) return ReadAsync(method, args);
        return Forward(method, args);
    }

    private async Task<CommandResult<WorkspaceDocumentSnapshot>> ReadAsync(MethodInfo method, object?[]? args)
    {
        int count = ++Reads;
        if (FailReads) throw new IOException("PRIVATE Calendar read unavailable.");
        var result = await (Task<CommandResult<WorkspaceDocumentSnapshot>>)Forward(method, args)!;
        AfterRead?.Invoke(count);
        return ChangeSecondFingerprint && count == 2 && result.Value is { } snapshot
            ? result with { Value = snapshot with { CurrentDisplayRecordFingerprint = "changed-calendar-display" } }
            : result;
    }

    private object? Forward(MethodInfo method, object?[]? args)
    {
        try { return method.Invoke(Inner, args); }
        catch (TargetInvocationException error) when (error.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }
}

// Extend the existing forwarding client seam. Hold a successful owner-bound
// save reply only after the actual store proves the reviewed change is durable.
// This does not substitute a mutation result or an overview implementation.
public class CalendarSavedResponseProxy : AfterRunCalendarProjectionProxy
{
    internal Func<bool> ShouldPause = null!;
    internal bool HoldTypedResponse;
    internal bool ReturnUnknownTypedResponse;
    internal int LookupCalls;
    internal int SaveCalls;
    internal readonly TaskCompletionSource Saved = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal readonly TaskCompletionSource ReleaseSaved = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _paused;

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == nameof(IWorkspaceWizardMutationClient.LookupWizardMutationAsync))
            Interlocked.Increment(ref LookupCalls);
        var result = base.Invoke(method, args);
        if (HoldTypedResponse && method!.DeclaringType == typeof(IWorkspaceWizardMutationClient)
            && method.Name == nameof(IWorkspaceWizardMutationClient.ApplyWizardMutationAsync)
            && result is Task<WorkspaceWizardResult> typed)
            return HoldTypedReplyAsync(typed);
        if (method!.DeclaringType == typeof(IOwnerBoundWorkspacePersistenceClient)
            && method.Name == nameof(IOwnerBoundWorkspacePersistenceClient.SaveAsync)
            && result is Task<CommandResult<WorkspaceSaveReceipt>> save)
        {
            Interlocked.Increment(ref SaveCalls);
            return HoldSavedReplyAsync(save);
        }
        return result;
    }

    private async Task<WorkspaceWizardResult> HoldTypedReplyAsync(Task<WorkspaceWizardResult> response)
    {
        var result = await response;
        if (result is { Outcome: WorkspaceWizardOutcome.Applied, Receipt: not null }
            && ShouldPause() && Interlocked.CompareExchange(ref _paused, 1, 0) == 0)
        {
            Saved.TrySetResult();
            await ReleaseSaved.Task;
            return ReturnUnknownTypedResponse ? new(WorkspaceWizardOutcome.Unknown) : result;
        }
        return result;
    }

    private async Task<CommandResult<WorkspaceSaveReceipt>> HoldSavedReplyAsync(
        Task<CommandResult<WorkspaceSaveReceipt>> save)
    {
        var result = await save;
        if (result.Success && ShouldPause() && Interlocked.CompareExchange(ref _paused, 1, 0) == 0)
        {
            Saved.TrySetResult();
            await ReleaseSaved.Task;
        }
        return result;
    }
}
