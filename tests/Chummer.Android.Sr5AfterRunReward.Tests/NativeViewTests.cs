using System.Globalization;
using Chummer.Android.Native;
using Chummer.Android.Sr5AfterRunReward.Tests;
using Chummer.Contracts.Characters;
using Microsoft.Maui.Controls;

internal static partial class RewardPhoneTests
{
    internal static IEnumerable<(string Name, Func<Task> Run)> NativeViewCases =>
    [
        (nameof(NativeRewardEditorsRemainStableAndInvalidateReview), NativeRewardEditorsRemainStableAndInvalidateReview),
        (nameof(NativeRewardRejectsAnOversizedAmountWithoutTruncatingIt), NativeRewardRejectsAnOversizedAmountWithoutTruncatingIt),
        (nameof(NativeRewardButtonsPreviewConfirmAndFinishThroughRealCore), NativeRewardButtonsPreviewConfirmAndFinishThroughRealCore),
        (nameof(NativeRewardDefaultZeroNeedsExplicitNoAward), NativeRewardDefaultZeroNeedsExplicitNoAward),
        (nameof(NativeRewardQueuedClickCannotBorrowNewAppearance), NativeRewardQueuedClickCannotBorrowNewAppearance),
        (nameof(NativeRewardLostAcknowledgementRecoversWithoutSecondCredit), NativeRewardLostAcknowledgementRecoversWithoutSecondCredit),
        (nameof(NativeRewardHistorySelectionLooksUpWithoutCommit), NativeRewardHistorySelectionLooksUpWithoutCommit),
        (nameof(NativeRewardChangedRunnerCannotShowCompletedState), NativeRewardChangedRunnerCannotShowCompletedState),
        ("NativeRewardHidesReviewOnOwnerChange", () => NativeRewardSelectionChange(owner: true)),
        ("NativeRewardHidesReviewOnRunnerChange", () => NativeRewardSelectionChange(owner: false)),
        (nameof(NativeRewardPendingStaysWithOriginalOwner), NativeRewardPendingStaysWithOriginalOwner),
        (nameof(NativeRewardBusyRefreshRetainsDraft), NativeRewardBusyRefreshRetainsDraft),
        (nameof(NativeRewardResourcesResolveAllSupportedLanguages), NativeRewardResourcesResolveAllSupportedLanguages),
        (nameof(NativeRewardHistoryIsPagedAndSelectionIsExplicit), NativeRewardHistoryIsPagedAndSelectionIsExplicit),
        (nameof(NativeRewardBusyControlsRejectSecondConfirmation), NativeRewardBusyControlsRejectSecondConfirmation),
        (nameof(NativeRewardChangeSavesOnlyTheUpdatedReview), NativeRewardChangeSavesOnlyTheUpdatedReview),
        (nameof(NativeRewardWaitFeedbackStaysAtTheAction), NativeRewardWaitFeedbackStaysAtTheAction),
        (nameof(NativeRewardRecoveryWaitFeedbackStaysAtTheAction), NativeRewardRecoveryWaitFeedbackStaysAtTheAction),
        (nameof(NativeRewardReturningWhileOldActionFinishesDoesNotStayBusy), NativeRewardReturningWhileOldActionFinishesDoesNotStayBusy)
    ];

    private static async Task NativeRewardRejectsAnOversizedAmountWithoutTruncatingIt()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        var ui = await RewardView.Create(host);
        const string oversized = "10000000000";
        foreach (string field in new[] { "karma", "nuyen" })
        {
            ui.Enter("0", "0");
            Entry entry = ui.Find<Entry>(field);
            Require(entry.MaxLength >= oversized.Length, "The native editor would truncate the reward into a valid amount.");
            entry.Text = oversized;
            await ui.Click("preview");
            Equal(oversized, entry.Text);
            Equal(Sr5AfterRunRewardPhoneStatus.InvalidInput, ui.Model.Status);
            Equal(0, host.Service.CommitCalls);
        }

        ui.Enter("8", "12500");
        await ui.Click("preview");
        Require(ui.Find<Button>("confirm").IsEnabled, "The corrected reward should be available for confirmation.");
        Equal(0, host.Service.CommitCalls);
    }

    private static async Task NativeRewardEditorsRemainStableAndInvalidateReview()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        var ui = await RewardView.Create(host);
        Entry karma = ui.Find<Entry>("karma");
        karma.Text = "0008";
        ui.Find<Editor>("reason").Text = "Quiet extraction";
        for (int i = 0; i < 20; i++) ui.View.Refresh();
        Require(ReferenceEquals(karma, ui.Find<Entry>("karma")), "Render replaced the native editor.");
        Equal("0008", karma.Text);
        Equal("0008", ui.Model.Draft.Karma);
        await ui.Click("preview");
        Require(ui.Model.CanConfirm, "Native text events did not prepare a real Core preview.");
        karma.Text = "9";
        Require(ui.Model.Review is null && !ui.Find<Button>("confirm").IsEnabled,
            "Editing kept an old confirmation enabled.");
        Equal(0, host.Service.CommitCalls);
    }

    private static async Task NativeRewardButtonsPreviewConfirmAndFinishThroughRealCore()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        var ui = await RewardView.Create(host);
        ui.Enter("8", "12500");
        await ui.Click("preview");
        Equal(DateTimeKind.Unspecified, ui.Model.Review!.Preview.Command.ExpenseDateLocal.Kind);
        Require(ui.Find<Label>("review").Text.Contains("30") && ui.Find<Label>("review").Text.Contains("38"),
            "Before/after Core balances were not displayed.");
        Equal(0, host.Service.CommitCalls);
        await ui.Click("confirm");
        Equal(1, host.Service.CommitCalls);
        Equal(38, fixture.Service.Read(fixture.WorkspaceId).Snapshot!.AvailableKarma);
        Require(ui.Find<Label>("receipt").IsVisible && ui.Find<Button>("done").IsEnabled,
            "Saved receipt did not enable completion.");
        await ui.Click("done");
        Equal(1, ui.Finishes);
        Equal(1, host.Service.CommitCalls);
    }

    private static async Task NativeRewardDefaultZeroNeedsExplicitNoAward()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        var ui = await RewardView.Create(host);
        ui.Find<Editor>("reason").Text = "No payment this time";
        await ui.Click("preview");
        Equal(Sr5AfterRunRewardPhoneStatus.InvalidInput, ui.Model.Status);
        Require(!ui.Find<Button>("confirm").IsEnabled, "Default 0/0 was silently confirmed.");
        ui.Find<CheckBox>("no-award").IsChecked = true;
        await ui.Click("preview");
        Equal(CharacterAfterRunRewardKind.NoAward, ui.Model.Review!.Preview.Kind);
        await ui.Click("confirm");
        Equal(30, fixture.Service.Read(fixture.WorkspaceId).Snapshot!.AvailableKarma);
        Equal(0, fixture.Service.Read(fixture.WorkspaceId).Snapshot!.Expenses.Count);
    }

    private static async Task NativeRewardQueuedClickCannotBorrowNewAppearance()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        var ui = await RewardView.Create(host);
        ui.Enter("8", "0");
        await ui.Click("preview");
        using var oldAppearance = new CancellationTokenSource();
        ui.View.SetLifetime(oldAppearance.Token);
        ui.Defer = true;
        ui.Send("confirm");
        oldAppearance.Cancel();
        ui.View.SetLifetime(default);
        await ui.Release();
        Equal(0, host.Service.CommitCalls);
        Require(ui.Model.CanConfirm && !ui.Model.HasRetainedIntent,
            "Canceled queued click acquired the next appearance or discarded its review.");
    }

    private static async Task NativeRewardLostAcknowledgementRecoversWithoutSecondCredit()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        var ui = await RewardView.Create(host);
        ui.Enter("8", "1000");
        await ui.Click("preview");
        Guid operation = ui.Model.OperationId;
        host.Service.AfterCommit = _ => throw new IOException("Lost response after real Commit.");
        await ui.Click("confirm");
        Require(ui.Find<Button>("recover").IsEnabled && !ui.Find<Entry>("karma").IsEnabled,
            "Uncertain reward did not retain read-only recovery.");
        await ui.Click("recover");
        Equal(operation, ui.Model.OperationId);
        Equal(1, host.Service.CommitCalls);
        Require(ui.Model.CanContinue, "Lookup did not verify the original reward.");
    }

    private static async Task NativeRewardHistorySelectionLooksUpWithoutCommit()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        var first = await RewardView.Create(host);
        first.Enter("8", "1000");
        await first.Click("preview");
        await first.Click("confirm");
        var ui = await RewardView.Create(host);
        var history = ui.Find<Picker>("history");
        Equal(1, history.ItemsSource.Count);
        Require(!ui.Find<Button>("history-resume").IsEnabled, "Appearance selected a reward implicitly.");
        history.SelectedIndex = 0;
        await ui.Click("history-resume");
        Equal(first.Model.OperationId, ui.Model.OperationId);
        Equal(1, host.Service.CommitCalls);
        Require(ui.Model.CanContinue, "Recorded reward did not resolve through Core Lookup.");
    }

    private static async Task NativeRewardChangedRunnerCannotShowCompletedState()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        var ui = await RewardView.Create(host);
        ui.Enter("8", "0");
        await ui.Click("preview");
        await ui.Click("confirm");
        Require(!string.IsNullOrWhiteSpace(ui.Find<Label>("receipt").Text),
            "The fixture did not display a saved balance before switching runners.");
        host.Authority.Current = host.Authority.Current with { ActivationGeneration = 2 };
        ui.View.Refresh();
        AssertRewardPrivateControlsCleared(ui);
        await ui.Click("done");
        Equal(0, ui.Finishes);
        Equal(1, host.Service.CommitCalls);
    }

    private static void AssertRewardPrivateControlsCleared(RewardView ui)
    {
        foreach (string id in new[] { "karma", "nuyen" })
        {
            var entry = ui.Find<Entry>(id);
            Require(string.IsNullOrEmpty(entry.Text) && !entry.IsEnabled,
                $"The {id} editor retained another selection's reward.");
        }
        Require(string.IsNullOrEmpty(ui.Find<Editor>("reason").Text)
            && !ui.Find<Editor>("reason").IsEnabled, "The private reason remained in the native editor.");
        Require(ui.Find<DatePicker>("date").Date is null && ui.Find<TimePicker>("time").Time is null,
            "The private reward date or time remained in the native controls.");
        foreach (string id in new[] { "input-section", "review-section", "saved-section" })
            Require(!ui.Find<VerticalStackLayout>(id).IsVisible, $"The stale {id} remained visible.");
        foreach (string id in new[] { "review", "receipt", "saved-sync", "history-position" })
            Require(string.IsNullOrEmpty(ui.Find<Label>(id).Text), $"The {id} label retained private data.");
        Require(!ui.Find<Label>("review").IsVisible && !ui.Find<Label>("receipt").IsVisible,
            "A stale review or receipt remained visible.");
        var history = ui.Find<Picker>("history");
        Require(history.ItemsSource is not { Count: > 0 } && history.SelectedIndex == -1 && !history.IsEnabled,
            "The history picker retained private rewards or a resumable selection.");
        foreach (string id in new[]
        {
            "preview", "confirm", "change", "recover", "retry", "done", "history-resume",
            "history-previous", "history-next", "options-toggle", "reload-preparation"
        })
            Require(!ui.Find<Button>(id).IsEnabled, $"The stale {id} action remained available.");
        Require(!ui.Model.CanConfirm && !ui.Model.CanRecover && !ui.Model.CanContinue && !ui.Model.CanReviewHistory,
            "The model still authorized an action for another selection.");
        Equal(PhoneStrings.Get("AfterRunRewardRunnerChanged", "missing"), ui.Find<Label>("status").Text);
    }

    private static async Task NativeRewardSelectionChange(bool owner)
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        var recorded = await RewardView.Create(host);
        recorded.Enter("2", "300");
        recorded.Find<Editor>("reason").Text = "Private recorded reward";
        await recorded.Click("preview");
        await recorded.Click("confirm");
        Require(recorded.Model.CanContinue, "The history fixture was not saved through real Core.");

        var ui = await RewardView.Create(host);
        var history = ui.Find<Picker>("history");
        Equal(1, history.ItemsSource.Count);
        Require(history.ItemsSource[0]!.ToString()!.Contains("Private recorded reward"),
            "The fixture did not populate native history with private data.");
        history.SelectedIndex = 0;
        Require(ui.Find<Button>("history-resume").IsEnabled, "The history fixture was not selectable.");
        ui.Enter("0008", "01000");
        ui.Find<Editor>("reason").Text = "Runner A private preview";
        await ui.Click("preview");
        Require(ui.Model.CanConfirm && ui.Find<Label>("review").Text.Contains("Runner A private preview"),
            "The fixture did not display the private Core review.");
        int writes = host.Journal.Writes;
        ui.Defer = true;
        ui.Send("confirm");
        var original = host.Authority.Current;
        host.Authority.Current = owner
            ? original with { OwnerId = Guid.NewGuid() }
            : original with { WorkspaceId = new("different-runner") };
        // A queued click can arrive before the first page refresh for the new runner.
        if (owner)
        {
            ui.View.Refresh();
            AssertRewardPrivateControlsCleared(ui);
        }
        await ui.Release();
        AssertRewardPrivateControlsCleared(ui);
        Require(!ui.Model.HasRetainedIntent, "A queued stale confirmation acquired durable intent.");
        Equal(writes, host.Journal.Writes);
        Equal(1, host.Service.CommitCalls);

        host.Authority.Current = original with { ActivationGeneration = original.ActivationGeneration + 2 };
        ui.View.Refresh();
        AssertRewardPrivateControlsCleared(ui);
    }

    private static async Task NativeRewardPendingStaysWithOriginalOwner()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        var ui = await RewardView.Create(host);
        ui.Enter("8", "1000");
        ui.Find<Editor>("reason").Text = "Private uncertain reward";
        await ui.Click("preview");
        host.Service.AfterCommit = _ => throw new IOException("Lost response after real Commit.");
        await ui.Click("confirm");
        Equal(Sr5AfterRunRewardPhoneStatus.OutcomeUnknown, ui.Model.Status);
        Require(ui.Model.HasRetainedIntent && ui.Model.CanRecover, "The fixture did not retain uncertain intent.");
        var draft = ui.Model.Draft;
        Guid operation = ui.Model.OperationId;
        Guid reward = ui.Model.RewardId;
        var original = host.Authority.Current;
        int lookups = host.Service.LookupCalls;
        int writes = host.Journal.Writes;
        host.Authority.Current = original with { OwnerId = Guid.NewGuid(), ActivationGeneration = 2 };
        ui.View.Refresh();
        AssertRewardPrivateControlsCleared(ui);
        foreach (string id in new[] { "recover", "retry", "confirm", "done" })
            await ui.Click(id);
        AssertRewardPrivateControlsCleared(ui);
        Require(ui.Model.HasRetainedIntent, "Concealing foreign-owner data discarded the original pending intent.");
        Equal(draft, ui.Model.Draft);
        Equal(operation, ui.Model.OperationId);
        Equal(reward, ui.Model.RewardId);
        Equal(lookups, host.Service.LookupCalls);
        Equal(writes, host.Journal.Writes);
        Equal(0, ui.Finishes);

        host.Authority.Current = original with { ActivationGeneration = 3 };
        ui.View.Refresh();
        AssertRewardPrivateControlsCleared(ui);
        var reopened = await RewardView.Create(host);
        Require(reopened.Model.CanRecover, "The original owner could not resume the retained operation.");
        Equal(operation, reopened.Model.OperationId);
        Equal(reward, reopened.Model.RewardId);
        Equal(draft, reopened.Model.Draft);
        await reopened.Click("recover");
        Require(reopened.Model.CanContinue && reopened.Find<Label>("receipt").IsVisible,
            "Read-only recovery did not display the original owner's receipt.");
        Require(host.Service.LookupCalls > lookups, "The original reward was not verified through Core Lookup.");
        Equal(1, host.Service.CommitCalls);
        var saved = fixture.ColdReopenService().Read(fixture.WorkspaceId).Snapshot!;
        Equal(38, saved.AvailableKarma);
        Equal(2000m, saved.AvailableNuyen);
    }

    private static async Task NativeRewardBusyRefreshRetainsDraft()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        var ui = await RewardView.Create(host);
        ui.Enter("0008", "01000");
        ui.Find<Editor>("reason").Text = "Keep this draft during refresh";
        var draft = ui.Model.Draft;
        Guid operation = ui.Model.OperationId;
        var original = host.Authority.Current;
        host.Authority.Current = original with { IsBusy = true };
        ui.View.Refresh();
        Require(!ui.Find<Entry>("karma").IsEnabled && !ui.Find<Button>("preview").IsEnabled,
            "A busy runner allowed reward editing or review.");
        Equal(draft, ui.Model.Draft);
        host.Authority.Current = original;
        ui.View.Refresh();
        Equal(draft, ui.Model.Draft);
        Equal(operation, ui.Model.OperationId);
        Equal(draft.Karma, ui.Find<Entry>("karma").Text);
        Equal(draft.Nuyen, ui.Find<Entry>("nuyen").Text);
        Equal(draft.Reason, ui.Find<Editor>("reason").Text);
        Require(ui.Find<DatePicker>("date").Date == draft.Date && ui.Find<TimePicker>("time").Time == draft.Time,
            "A brief same-owner busy state lost the draft date or time.");
        await ui.Click("preview");
        Require(ui.Model.CanConfirm, "The retained same-owner draft could no longer be reviewed.");
        Equal(0, host.Service.CommitCalls);
    }

    private static async Task NativeRewardResourcesResolveAllSupportedLanguages()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        CultureInfo old = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var (locale, label) in new[]
            {
                ("en-GB", "Review reward"), ("de-AT", "Belohnung prüfen"), ("es-ES", "Revisar recompensa")
            })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
                var ui = await RewardView.Create(host);
                Equal(label, ui.Find<Button>("preview").Text);
                Require(PhoneStrings.Get("AfterRunRewardUnknown", "MISSING") != "MISSING",
                    "Recovery copy fell back to missing resources.");
            }
        }
        finally { CultureInfo.CurrentUICulture = old; }
    }

    private static async Task NativeRewardHistoryIsPagedAndSelectionIsExplicit()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        for (int i = 0; i < 26; i++)
        {
            var model = NewPhone(host, out _);
            await model.InitializeAsync();
            Require(model.UpdateDraft(model.Draft with { Reason = $"No award {i}", NoAward = true }), "Draft unavailable.");
            await model.PreviewAsync(CultureInfo.InvariantCulture);
            await model.ConfirmAsync();
            Require(model.CanContinue, "History fixture was not genuinely committed.");
        }
        var ui = await RewardView.Create(host);
        Equal(25, ui.Find<Picker>("history").ItemsSource.Count);
        await ui.Click("history-next");
        Equal(1, ui.Find<Picker>("history").ItemsSource.Count);
        Equal(-1, ui.Find<Picker>("history").SelectedIndex);
        Require(!ui.Find<Button>("history-next").IsEnabled && ui.Find<Button>("history-previous").IsEnabled,
            "History boundaries were not enforced.");
        await ui.Click("history-previous");
        Equal(25, ui.Find<Picker>("history").ItemsSource.Count);
        Equal(26, host.Service.CommitCalls);
    }

    private static async Task NativeRewardBusyControlsRejectSecondConfirmation()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        var ui = await RewardView.Create(host);
        ui.Enter("8", "0");
        await ui.Click("preview");
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        host.Service.BeforeCommit = _ => { entered.Set(); Require(release.Wait(TimeSpan.FromSeconds(10)), "Commit release timed out."); };
        ui.Send("confirm");
        Task first = ui.Pending;
        try
        {
            Require(entered.Wait(TimeSpan.FromSeconds(10)), "Commit was not entered.");
            Require(!ui.Find<Button>("confirm").IsEnabled && !ui.Find<Entry>("karma").IsEnabled,
                "Busy controls remained enabled.");
            ui.Send("confirm");
        }
        finally { release.Set(); }
        await first;
        Equal(1, host.Service.CommitCalls);
    }

    private static async Task NativeRewardChangeSavesOnlyTheUpdatedReview()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        // Supply the recorded-run preparation identity; previews and saving
        // still use the real file-backed Core, not a reward-service substitute.
        Guid preparedRun = Guid.NewGuid();
        var refresh = new PhoneRefresh(host);
        var model = new Sr5AfterRunRewardPhoneModel(host.Coordinator, host.Authority, refresh,
            new DateTime(2078, 9, 6, 18, 30, 0), _ => Task.FromResult<Guid?>(preparedRun));
        await model.InitializeAsync();
        var ui = new RewardView(model, refresh);
        Equal(preparedRun, ui.Model.RewardId);
        ui.Enter("8", "1000");
        await ui.Click("preview");
        var operation = ui.Model.OperationId;
        var reward = ui.Model.RewardId;
        await ui.Click("change");
        Require(ui.Find<VerticalStackLayout>("input-section").IsVisible, "Change did not reopen reward entry.");
        ui.Enter("9", "2000");
        ui.Find<Editor>("reason").Text = "Updated run reward";
        await ui.Click("confirm");
        Equal(0, host.Service.CommitCalls);
        await ui.Click("preview");
        var command = ui.Model.Review!.Preview.Command with { ExplicitlyConfirmed = true };
        Equal(9, command.KarmaAmount);
        Equal(2000, command.NuyenAmount);
        Require(ui.Find<Label>("review").Text.Contains("39")
            && ui.Find<Label>("review").Text.Contains(command.Reason), "Updated confirmation was not displayed.");
        await ui.Click("confirm");
        await ui.Click("confirm");
        Equal(command, host.Service.Commands.Single());
        Equal(operation, ui.Model.OperationId);
        Equal(reward, ui.Model.RewardId);
        Equal(1, host.Service.CommitCalls);
        var saved = fixture.ColdReopenService().Read(fixture.WorkspaceId).Snapshot!;
        Equal(39, saved.AvailableKarma);
        Equal(3000m, saved.AvailableNuyen);
        Equal(2L, saved.SavedRevision);
        Equal(1, fixture.ColdReopenStore().Get(fixture.WorkspaceId).Value!
            .Document.AuxiliaryState.CharacterAfterRunRewardReceipts!.Count);
        Require(ui.Find<VerticalStackLayout>("saved-section").IsVisible
            && !ui.Find<VerticalStackLayout>("review-section").IsVisible,
            "A repeated hidden Confirm redisplayed the completed review.");
    }

    private static async Task NativeRewardWaitFeedbackStaysAtTheAction()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        var ui = await RewardView.Create(host);
        ui.Enter("8", "1000");
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        host.Service.BeforePreview = () =>
        {
            entered.Set();
            Require(release.Wait(TimeSpan.FromSeconds(10)), "Preview release timed out.");
        };
        string previewLabel = ui.Find<Button>("preview").Text;
        ui.Send("preview");
        Task preview = ui.Pending;
        try
        {
            Require(entered.Wait(TimeSpan.FromSeconds(10)), "Preview not entered.");
            AssertWaitingAtAction(ui, "preview", "AfterRunRewardWorking");
            Require(ui.Find<VerticalStackLayout>("input-section").IsVisible, "Pending review hid its active control.");
            Require(!ui.Find<Entry>("karma").IsEnabled, "Reward input remained editable during review.");
        }
        finally { release.Set(); await preview; }
        Equal(previewLabel, ui.Find<Button>("preview").Text);
        Equal(0, host.Service.CommitCalls);

        entered.Reset();
        release.Reset();
        using var refreshing = new ManualResetEventSlim();
        using var finishRefresh = new ManualResetEventSlim();
        host.Service.BeforeCommit = _ =>
        {
            entered.Set();
            Require(release.Wait(TimeSpan.FromSeconds(10)), "Commit release timed out.");
        };
        ui.SavedRunnerRefresh.BeforeReload = () =>
        {
            refreshing.Set();
            Require(finishRefresh.Wait(TimeSpan.FromSeconds(10)), "Refresh release timed out.");
        };
        string confirmLabel = ui.Find<Button>("confirm").Text;
        ui.Send("confirm");
        Task save = ui.Pending;
        try
        {
            Require(entered.Wait(TimeSpan.FromSeconds(10)), "Commit not entered.");
            AssertWaitingAtAction(ui, "confirm", "AfterRunRewardWorking");
            Require(!ui.Find<Button>("change").IsEnabled, "Saving allowed a different reward input.");
            ui.Send("confirm");
            release.Set();
            Require(refreshing.Wait(TimeSpan.FromSeconds(10)), "Saved runner refresh not entered.");
            Require(ui.Find<VerticalStackLayout>("review-section").IsVisible,
                "Saved-but-refreshing reward hid the review and its local progress.");
            AssertWaitingAtAction(ui, "confirm", "AfterRunRewardSavedRefreshing");
            Require(!ui.Find<Button>("done").IsEnabled && !ui.Find<Button>("retry").IsEnabled,
                "Saved-but-refreshing reward allowed continuation or another write.");
        }
        finally { release.Set(); finishRefresh.Set(); await save; }
        Equal(confirmLabel, ui.Find<Button>("confirm").Text);
        Require(ui.Model.CanContinue && !ui.Find<ActivityIndicator>("working").IsRunning,
            "Successful save did not clear its progress.");
        Equal(1, host.Service.CommitCalls);
    }

    private static async Task NativeRewardRecoveryWaitFeedbackStaysAtTheAction()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        var ui = await RewardView.Create(host);
        ui.Enter("8", "1000");
        await ui.Click("preview");
        host.Service.AfterCommit = _ => throw new IOException("Lost response after real Commit.");
        await ui.Click("confirm");
        Require(ui.Find<Label>("status").Text == PhoneStrings.Get("AfterRunRewardUnknown", "missing"),
            "An uncertain save was not explained.");
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        host.Service.AfterLookup = () =>
        {
            entered.Set();
            Require(release.Wait(TimeSpan.FromSeconds(10)), "Lookup release timed out.");
        };
        string recoveryLabel = ui.Find<Button>("recover").Text;
        ui.Send("recover");
        Task recovery = ui.Pending;
        try
        {
            Require(entered.Wait(TimeSpan.FromSeconds(10)), "Lookup not entered.");
            AssertWaitingAtAction(ui, "recover", "AfterRunRewardWorking");
            Require(!ui.Find<Button>("retry").IsEnabled && !ui.Find<Entry>("karma").IsEnabled,
                "Recovery allowed a replacement input or parallel retry.");
        }
        finally { release.Set(); await recovery; }
        Equal(recoveryLabel, ui.Find<Button>("recover").Text);
        Require(ui.Model.CanContinue && !ui.Find<ActivityIndicator>("working").IsRunning,
            "Read-only recovery did not finish its progress.");
        Equal(1, host.Service.CommitCalls);
    }

    private static void AssertWaitingAtAction(RewardView ui, string id, string statusKey)
    {
        var button = ui.Find<Button>(id);
        Require(button.IsVisible && !button.IsEnabled
            && button.Text.Contains(PhoneStrings.Get(statusKey, "missing")),
            $"The {id} control provides no wait feedback beside the action.");
        Require(ui.Find<ActivityIndicator>("working").IsVisible && ui.Find<ActivityIndicator>("working").IsRunning,
            "Pending reward work has no activity indicator.");
    }

    private static async Task NativeRewardReturningWhileOldActionFinishesDoesNotStayBusy()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        var ui = await RewardView.Create(host);
        ui.Enter("8", "0");
        await ui.Click("preview");
        using var oldAppearance = new CancellationTokenSource();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        ui.View.SetLifetime(oldAppearance.Token);
        host.Service.BeforeCommit = _ => { entered.Set(); Require(release.Wait(TimeSpan.FromSeconds(10)), "Release timed out."); };
        ui.Send("confirm");
        Task pending = ui.Pending;
        try
        {
            Require(entered.Wait(TimeSpan.FromSeconds(10)), "Commit not entered.");
            oldAppearance.Cancel();
            ui.View.SetLifetime(default);
            ui.View.Refresh();
            Require(ui.Find<ActivityIndicator>("working").IsRunning, "Fixture did not reappear during the old action.");
        }
        finally { release.Set(); }
        await pending;
        Require(!ui.Find<ActivityIndicator>("working").IsRunning,
            "Returning page stayed busy after its canceled old action completed.");
        Equal(PhoneStrings.Get("AfterRunRewardConfirm", "missing"), ui.Find<Button>("confirm").Text);
        Equal(1, host.Service.CommitCalls);
    }

    private sealed class RewardView
    {
        public Sr5AfterRunRewardPhoneModel Model { get; }
        public Sr5AfterRunRewardView View { get; }
        public PhoneRefresh SavedRunnerRefresh { get; }
        public Task Pending { get; private set; } = Task.CompletedTask;
        public bool Defer { get; set; }
        public int Finishes { get; private set; }
        private Func<Task>? _queued;
        private TaskCompletionSource? _release;

        public RewardView(Sr5AfterRunRewardPhoneModel model, PhoneRefresh refresh)
        {
            Model = model;
            SavedRunnerRefresh = refresh;
            View = new(model, Run, () => { Finishes++; return Task.CompletedTask; });
        }

        public static async Task<RewardView> Create(Host host)
        {
            var model = NewPhone(host, out var refresh);
            await model.InitializeAsync();
            return new(model, refresh);
        }

        private Task Run(Func<Task> action)
        {
            if (Defer)
            {
                _queued = action;
                _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
                return Pending = _release.Task;
            }
            return Pending = action();
        }

        public async Task Release()
        {
            await _queued!();
            _release!.SetResult();
            await Pending;
        }

        public T Find<T>(string id) where T : View
            => Descendants(View).OfType<T>().Single(item => item.AutomationId == "sr5-reward-" + id);
        public void Send(string id) => ((IButtonController)Find<Button>(id)).SendClicked();
        public async Task Click(string id) { Send(id); await Pending.WaitAsync(TimeSpan.FromSeconds(20)); }
        public void Enter(string karma, string nuyen)
        {
            Find<Entry>("karma").Text = karma;
            Find<Entry>("nuyen").Text = nuyen;
            Find<Editor>("reason").Text = "Local test reward";
        }

        private static IEnumerable<View> Descendants(View view)
        {
            yield return view;
            IEnumerable<View> children = view switch
            {
                ContentView content => content.Content is { } child ? [child] : [],
                Layout layout => layout.Children.OfType<View>(),
                _ => []
            };
            foreach (var child in children)
                foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
