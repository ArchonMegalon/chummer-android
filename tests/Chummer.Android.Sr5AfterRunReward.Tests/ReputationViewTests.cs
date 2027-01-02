using System.Globalization;
using System.Resources;
using System.Text.Json;
using Chummer.Android.Native;
using Microsoft.Maui.Controls;

namespace Chummer.Android.Sr5AfterRunReward.Tests;

internal static partial class ReputationTests
{
    internal static IEnumerable<(string Name, Func<Task> Run)> ViewCases =>
    [
        ("NativeReputationActualEditorsPreviewAndConfirm", ViewConfirmation),
        ("NativeReputationCancelAdjustmentKeepsDraft", () => ViewCancelPreview(false)),
        ("NativeReputationCancelBurnKeepsReason", () => ViewCancelPreview(true)),
        ("NativeReputationCanceledQuoteRejectsQueuedConfirmation", ViewCanceledConfirmation),
        ("NativeReputationActualBurnPreviewAndConfirm", ViewBurnConfirmation),
        ("NativeReputationBurnPreservesManualDraft", ViewBurnPreservesManualDraft),
        ("NativeReputationRetryOriginalAfterUnwrittenPreparation", ViewRetryPreparation),
        ("NativeReputationReopenPendingBurnBeforeRetry", ViewPendingBurn),
        ("NativeReputationSupersededCloseShowsClosedResult", ViewSupersededClose),
        ("NativeReputationQueuedOldAppearanceCannotConfirm", ViewOldAppearance),
        ("NativeReputationDepartureClearsFieldsWithoutReplacingDraft", ViewDeparture),
        ("NativeReputationLostResponseLocksEditorsUntilLookup", ViewRecovery),
        ("NativeReputationHistoryIsPagedAndExplicit", ViewHistory),
        ("NativeReputationHidesReviewOnOwnerChange", () => ViewSelectionChange(owner: true)),
        ("NativeReputationHidesReviewOnRunnerChange", () => ViewSelectionChange(owner: false)),
        ("NativeReputationPendingStaysWithOriginalOwner", ViewPendingSelectionChange),
        ("NativeReputationBusyRefreshRetainsDraft", ViewBusyRefresh),
        ("NativeReputationDEENSESResourcesAreComplete", ViewLanguages)
    ];

    private static async Task ViewConfirmation()
    {
        using var f = new Fixture();
        var ui = await ReputationView.Create(f);
        var inputs = ui.Find<VerticalStackLayout>("inputs");
        Check(inputs.IsVisible);
        Entry input = ui.Find<Entry>("street-cred");
        input.Text = "+01";
        ui.Find<Entry>("notoriety").Text = "-1";
        ui.Find<Editor>("reason").Text = "Quiet extraction";
        for (int i = 0; i < 15; i++) ui.View.Refresh();
        Check(ReferenceEquals(input, ui.Find<Entry>("street-cred")));
        Equal("+01", input.Text);
        await ui.Click("preview");
        Check(ui.Model.CanConfirm);
        Check(inputs.IsVisible);
        var text = ui.Find<Label>("review").Text;
        Check(text.Contains('6') && text.Contains('7'));
        Equal(0, f.Core.Commits);
        input.Text = "2";
        Check(!ui.Find<Button>("confirm").IsEnabled && ui.Model.Review is null);
        await ui.Click("preview");
        await ui.Click("confirm");
        Equal(1, f.Core.Commits);
        Check(ReferenceEquals(inputs, ui.Find<VerticalStackLayout>("inputs")));
        Check(ReferenceEquals(input, ui.Find<Entry>("street-cred")));
        await SavedInputsIgnoreCallbacks(f, ui);
        Check(ui.Find<Label>("receipt").Text.Contains('2'));
        await ui.Click("done");
        Equal(1, ui.Finishes);
        Equal(1, f.Core.Commits);
    }

    private static async Task ViewCancelPreview(bool burn)
    {
        using var f = new Fixture();
        var ui = await ReputationView.Create(f);
        var cancel = ui.Find<Button>("cancel");
        Check(!cancel.IsVisible && !cancel.IsEnabled);
        var action = burn ? "burn" : "preview";
        if (!burn) ui.Find<Entry>("street-cred").Text = "+01";
        ui.Find<Editor>("reason").Text = "Quiet extraction";
        var before = ui.Find<Label>("facts").Text;
        var draft = ui.Model.Draft;
        await ui.Click(action);
        Check(cancel.IsVisible && cancel.IsEnabled && ui.Model.CanConfirm);
        await ui.Click("cancel");
        Check(ui.Model.Review is null && ui.Model.CanEdit && !ui.Model.HasRetainedIntent);
        Check(!cancel.IsVisible && !ui.Find<Button>("confirm").IsVisible && !ui.Find<Label>("review").IsVisible);
        Equal(before, ui.Find<Label>("facts").Text);
        Equal(draft, ui.Model.Draft);
        Equal(draft.StreetCred, ui.Find<Entry>("street-cred").Text);
        Equal(draft.Reason, ui.Find<Editor>("reason").Text);
        await ui.Click("confirm");
        Equal(0, f.Backend.Writes);
        Equal(0, f.Core.Commits);
        await ui.Click(action);
        Check(ui.Model.CanConfirm);
        await ui.Click("confirm");
        Equal(1, f.Core.Commits);
        Check(!cancel.IsVisible && !cancel.IsEnabled);
    }

    private static async Task ViewCanceledConfirmation()
    {
        using var f = new Fixture();
        var ui = await ReputationView.Create(f);
        ui.Find<Entry>("street-cred").Text = "1";
        await ui.Click("preview");
        var first = ui.Model.Review;
        ui.Defer = true;
        ui.Send("confirm");
        ui.Model.CancelReview();
        await ui.Model.PreviewAsync();
        Check(ui.Model.CanConfirm && !ReferenceEquals(first, ui.Model.Review));
        await ui.Release();
        Equal(0, f.Core.Commits);
        Equal(0, f.Backend.Writes);
        Check(ui.Model.CanConfirm);
    }

    private static async Task ViewBurnPreservesManualDraft()
    {
        using var f = new Fixture();
        var ui = await ReputationView.Create(f);
        var burn = ui.Find<Button>("burn");
        var guidance = ui.Find<Label>("separate-burn");
        var reason = ui.Find<Editor>("reason");
        reason.Text = "Low profile";
        foreach (var field in new[] { "street-cred", "notoriety", "awareness" })
        {
            Check(burn.IsEnabled && !guidance.IsVisible);
            var entry = ui.Find<Entry>(field);
            ui.Defer = true;
            ui.Send("burn");
            entry.Text = "+1";
            Check(!burn.IsEnabled && guidance.IsVisible);
            var draft = ui.Model.Draft;
            await ui.Release();
            Check(!ui.Model.CanConfirm && ui.Model.Review is null);
            Equal(draft, ui.Model.Draft);
            Equal("+1", entry.Text);
            ui.Defer = false;
            await ui.Click("preview");
            Check(ui.Model.CanConfirm);
            var manual = ui.Model.Review;
            await ui.Model.PreviewAsync(burnStreetCred: true);
            Check(ReferenceEquals(manual, ui.Model.Review) && ui.Model.CanConfirm);
            entry.Text = "";
            Check(!ui.Model.CanConfirm && burn.IsEnabled && !guidance.IsVisible);
        }
        await ui.Click("burn");
        Check(ui.Model.CanConfirm);
        Equal("Low profile", ui.Model.Review!.Preview.Command.Request.Reason);
        Equal(2, ui.Model.Review.Preview.Quote.After.Inputs.BurntStreetCred);
        Equal(0, f.Core.Commits);
        Equal(0, f.Backend.Writes);
    }

    private static async Task ViewBurnConfirmation()
    {
        using var f = new Fixture();
        var ui = await ReputationView.Create(f);
        Check(ui.Find<VerticalStackLayout>("inputs").IsVisible);
        Check(ui.Find<Button>("burn").IsEnabled);
        ui.Find<Editor>("reason").Text = "Keep a lower profile";
        await ui.Click("burn");
        Check(ui.Model.CanConfirm && ui.Find<Button>("confirm").IsVisible);
        Check(ui.Find<VerticalStackLayout>("inputs").IsVisible);
        Equal(2, ui.Model.Review!.Preview.Quote.After.Inputs.BurntStreetCred);
        Equal(0, f.Core.Commits);
        Equal(0, f.Backend.Writes);
        await ui.Click("confirm");
        Equal(1, f.Core.Commits);
        Equal(2, ui.Model.Checkpoint!.Receipt!.Quote.After.Inputs.BurntStreetCred);
        await SavedInputsIgnoreCallbacks(f, ui);
        await ui.Click("done");
        Equal(1, ui.Finishes);
        Equal(1, f.Core.Commits);
    }

    private static void SavedControlsVisible(ReputationView ui)
    {
        Check(ui.Model.CanFinish && !ui.Find<VerticalStackLayout>("inputs").IsVisible);
        Check(ui.Find<Label>("facts").IsVisible && !string.IsNullOrEmpty(ui.Find<Label>("facts").Text));
        Check(ui.Find<Label>("receipt").IsVisible && !string.IsNullOrEmpty(ui.Find<Label>("receipt").Text));
        Check(ui.Find<Button>("done").IsVisible && ui.Find<Button>("done").IsEnabled);
    }

    private static async Task ViewSupersededClose()
    {
        using var f = new Fixture();
        var ui = await ReputationView.Create(f);
        ui.Find<Entry>("street-cred").Text = "1";
        await ui.Click("preview");
        Guid operation = ui.Model.OperationId;
        f.Core.BeforeCommit = _ => f.SavedEdit();
        await ui.Click("confirm");
        Equal(Sr5CareerReputationPhoneStatus.OutcomeUnknown, ui.Model.Status);
        Check(ui.Find<VerticalStackLayout>("inputs").IsVisible);
        Check(ui.Find<Button>("close-superseded").IsVisible && ui.Find<Button>("close-superseded").IsEnabled);
        await ui.Click("close-superseded");
        Equal(Sr5CareerReputationPhoneStatus.Superseded, ui.Model.Status);
        Equal(operation, ui.Model.OperationId);
        var checkpoint = ui.Model.Checkpoint!;
        Check(checkpoint.Receipt is null);
        SavedControlsVisible(ui);
        var resources = new ResourceManager("Chummer.Android.Resources.Localization.PhoneStrings", typeof(Sr5CareerReputationView).Assembly);
        string closedFormat = resources.GetString("ReputationWizardClosedReceipt", CultureInfo.CurrentUICulture)!;
        Check(!string.IsNullOrEmpty(closedFormat));
        Equal(string.Format(CultureInfo.CurrentCulture, closedFormat, checkpoint.SupersededAtRevision!),
            ui.Find<Label>("receipt").Text);
        Equal(1, f.Core.Commits);
        await ui.Click("done");
        Equal(1, ui.Finishes);
        Equal(1, f.Core.Commits);
        Check(ui.Model.Checkpoint!.Receipt is null);
    }

    private static async Task SavedInputsIgnoreCallbacks(Fixture f, ReputationView ui)
    {
        SavedControlsVisible(ui);
        var draft = ui.Model.Draft;
        var checkpoint = ui.Model.Checkpoint;
        var snapshot = ui.Model.Snapshot;
        Guid operation = ui.Model.OperationId;
        int commits = f.Core.Commits, writes = f.Backend.Writes, coreCalls = f.Core.Threads.Count;
        string workspace = JsonSerializer.Serialize(f.Store.Get(f.Id).Value);
        // Exercise retained native controls even though their parent is hidden.
        ui.Find<Entry>("street-cred").Text = "999";
        ui.Find<Entry>("notoriety").Text = "999";
        ui.Find<Entry>("awareness").Text = "999";
        ui.Find<Editor>("reason").Text = "Retained editor callback";
        await ui.Click("preview");
        await ui.Click("burn");
        Equal(draft, ui.Model.Draft);
        Equal(operation, ui.Model.OperationId);
        Equal(checkpoint, ui.Model.Checkpoint);
        Equal(snapshot, ui.Model.Snapshot);
        Equal(draft.StreetCred, ui.Find<Entry>("street-cred").Text);
        Equal(draft.Notoriety, ui.Find<Entry>("notoriety").Text);
        Equal(draft.PublicAwareness, ui.Find<Entry>("awareness").Text);
        Equal(draft.Reason, ui.Find<Editor>("reason").Text);
        Equal(commits, f.Core.Commits);
        Equal(writes, f.Backend.Writes);
        Equal(coreCalls, f.Core.Threads.Count);
        Equal(workspace, JsonSerializer.Serialize(f.Store.Get(f.Id).Value));
        SavedControlsVisible(ui);
    }

    private static async Task ViewDeparture()
    {
        using var f = new Fixture();
        var preview = await f.Coordinator.PreviewAsync(f.Request());
        Recorded(await f.Coordinator.ConfirmAsync(preview.Review!));
        await f.Refresh.ReloadAsync(f.Id, default);
        var ui = await ReputationView.Create(f);
        ui.Find<Picker>("history").SelectedIndex = 0;
        ui.Find<Entry>("street-cred").Text = "1";
        ui.Find<Entry>("notoriety").Text = "1";
        ui.Find<Entry>("awareness").Text = "1";
        ui.Find<Editor>("reason").Text = "Private reputation draft";
        await ui.Click("preview");
        Check(ui.Model.CanConfirm && ui.Find<Label>("review").Text.Length > 0);
        var draft = ui.Model.Draft;
        var review = ui.Model.Review;
        var operation = ui.Model.OperationId;
        int writes = f.Backend.Writes;

        ui.View.SetLifetime(new CancellationToken(canceled: true));
        CheckPrivateFieldsCleared(ui);
        Check(!ui.Find<ActivityIndicator>("working").IsRunning);
        ui.View.RefreshForObservation();
        CheckPrivateFieldsCleared(ui);
        Check(ui.Find<ActivityIndicator>("working").IsRunning);
        await ui.Click("confirm");
        CheckPrivateFieldsCleared(ui);
        Equal(draft, ui.Model.Draft);
        Check(ReferenceEquals(review, ui.Model.Review));
        Equal(operation, ui.Model.OperationId);
        Equal(writes, f.Backend.Writes);
        Equal(1, f.Core.Commits);

        ui.View.SetLifetime(default);
        Equal(draft.Reason, ui.Find<Editor>("reason").Text);
        Equal(1, ui.Find<Picker>("history").ItemsSource.Count);
        Equal(-1, ui.Find<Picker>("history").SelectedIndex);
        Check(ui.Find<Button>("confirm").IsEnabled && !ui.Find<ActivityIndicator>("working").IsRunning);
    }

    private static async Task ViewOldAppearance()
    {
        using var f = new Fixture();
        var ui = await ReputationView.Create(f);
        ui.Find<Entry>("street-cred").Text = "1";
        await ui.Click("preview");
        using var old = new CancellationTokenSource();
        ui.View.SetLifetime(old.Token);
        ui.Defer = true;
        ui.Send("confirm");
        old.Cancel();
        ui.View.SetLifetime(default);
        await ui.Release();
        Equal(0, f.Core.Commits);
        Check(ui.Model.CanConfirm && !ui.Model.HasRetainedIntent);
    }

    private static async Task ViewRetryPreparation()
    {
        using var f = new Fixture();
        var ui = await ReputationView.Create(f);
        ui.Find<Entry>("street-cred").Text = "1";
        await ui.Click("preview");
        var operation = ui.Model.OperationId;
        var original = ui.Model.Review!.Preview.Command with { ExplicitlyConfirmed = true };
        f.Backend.RejectBeforeWrite = true;
        await ui.Click("confirm");
        Check(!ui.Model.CanEdit && ui.Model.CanRetry && ui.Find<Label>("review").IsVisible);
        Check(!ui.Find<Button>("cancel").IsVisible);
        ui.Model.CancelReview();
        Check(ui.Model.CanRetry && ui.Model.HasRetainedIntent);
        Equal(operation, ui.Model.OperationId);
        Equal(0, f.Core.Commits);
        await ui.Click("retry");
        Equal(0, f.Core.Commits);
        f.Backend.RejectBeforeWrite = false;
        int writes = f.Backend.Writes;
        await ui.Click("recover");
        Equal(writes, f.Backend.Writes);
        Equal(0, f.Core.Commits);
        Check(ui.Model.CanRetry);
        await ui.Click("retry");
        Check(ui.Model.CanFinish);
        Equal(operation, ui.Model.OperationId);
        Equal(original, ui.Model.Checkpoint!.Receipt!.Command);
        Equal(1, f.Core.Commits);
        Equal(1, (await f.Coordinator.InspectAsync()).History.Count);
    }

    private static async Task ViewPendingBurn()
    {
        using var f = new Fixture();
        var ui = await ReputationView.Create(f);
        const string reason = "Keep a lower profile";
        ui.Find<Editor>("reason").Text = reason;
        await ui.Click("burn");
        var operation = ui.Model.OperationId;
        f.Backend.LoseAtWrite = 1;
        await ui.Click("confirm");
        Equal(0, f.Core.Commits);
        f.Backend.LoseAtWrite = 0;
        var reopened = await ReputationView.Create(f);
        Equal(operation, reopened.Model.OperationId);
        var label = reopened.Find<Label>("review");
        Check(label.IsVisible && !reopened.Find<VerticalStackLayout>("inputs").IsVisible);
        Equal(PhoneStrings.Get("ReputationWizardPendingBurn", "PendingBurn") + Environment.NewLine + reason, label.Text);
        Check(!reopened.Find<Button>("confirm").IsVisible && reopened.Find<Button>("retry").IsEnabled);
        Equal(0, f.Core.Commits);
        await reopened.Click("retry");
        Check(reopened.Model.CanFinish);
        Equal(operation, reopened.Model.Checkpoint!.Receipt!.Command.Request.OperationId);
        Equal(2, reopened.Model.Checkpoint.Receipt.Quote.After.Inputs.BurntStreetCred);
        Equal(1, f.Core.Commits);
    }

    private static async Task ViewRecovery()
    {
        using var f = new Fixture();
        var ui = await ReputationView.Create(f);
        ui.Find<Entry>("street-cred").Text = "1";
        await ui.Click("preview");
        f.Core.LoseResponse = true;
        await ui.Click("confirm");
        Check(ui.Find<VerticalStackLayout>("inputs").IsVisible);
        Check(!ui.Find<Button>("done").IsVisible);
        Check(ui.Find<Button>("recover").IsEnabled && !ui.Find<Entry>("street-cred").IsEnabled);
        Check(!ui.Find<Button>("preview").IsEnabled && !ui.Find<Button>("burn").IsEnabled);
        Guid operation = ui.Model.OperationId;
        await ui.Click("recover");
        Equal(1, f.Core.Commits);
        Equal(operation, ui.Model.OperationId);
        Check(ui.Model.CanFinish);
        SavedControlsVisible(ui);
    }

    private static async Task ViewHistory()
    {
        using var f = new Fixture();
        for (int i = 0; i < 21; i++)
        {
            var preview = await f.Coordinator.PreviewAsync(f.Request() with { Adjustment = new(1, null, null) });
            Recorded(await f.Coordinator.ConfirmAsync(preview.Review!));
            await f.Refresh.ReloadAsync(f.Id, default);
        }
        var ui = await ReputationView.Create(f);
        Check(ui.Find<VerticalStackLayout>("inputs").IsVisible);
        Equal(20, ui.Find<Picker>("history").ItemsSource.Count);
        Equal(-1, ui.Find<Picker>("history").SelectedIndex);
        Check(!ui.Find<Button>("resume").IsEnabled);
        await ui.Click("older");
        Equal(1, ui.Find<Picker>("history").ItemsSource.Count);
        ui.Find<Picker>("history").SelectedIndex = 0;
        await ui.Click("resume");
        Equal(21, f.Core.Commits);
        Check(ui.Model.CanFinish);
        SavedControlsVisible(ui);
        Equal(2L, ui.Model.Checkpoint!.Receipt!.CommittedWorkspaceRevision);
        Equal(22L, ui.Model.Snapshot!.SavedRevision);
    }

    private static void CheckPrivateFieldsCleared(ReputationView ui)
    {
        Equal("", ui.Find<Editor>("reason").Text);
        foreach (var id in new[] { "street-cred", "notoriety", "awareness" })
            Equal("", ui.Find<Entry>(id).Text);
        Check(!ui.Find<VerticalStackLayout>("inputs").IsVisible);
        foreach (var id in new[] { "facts", "review", "receipt" })
            Equal("", ui.Find<Label>(id).Text);
        Check(!ui.Find<Picker>("history").IsVisible);
        Check(ui.Find<Picker>("history").ItemsSource is not { Count: > 0 });
        foreach (var id in new[] { "confirm", "resume", "recover", "retry", "close-superseded", "done" })
            Check(!ui.Find<Button>(id).IsVisible && !ui.Find<Button>(id).IsEnabled);
        Check(!string.IsNullOrWhiteSpace(ui.Find<Label>("status").Text));
    }

    private static async Task ViewSelectionChange(bool owner)
    {
        using var f = new Fixture();
        var preview = await f.Coordinator.PreviewAsync(f.Request());
        Recorded(await f.Coordinator.ConfirmAsync(preview.Review!));
        await f.Refresh.ReloadAsync(f.Id, default);
        var ui = await ReputationView.Create(f);
        var history = ui.Find<Picker>("history");
        Equal(1, history.ItemsSource.Count);
        history.SelectedIndex = 0;
        ui.Find<Entry>("street-cred").Text = "1";
        ui.Find<Entry>("notoriety").Text = "1";
        ui.Find<Entry>("awareness").Text = "1";
        ui.Find<Editor>("reason").Text = "Runner A private reason";
        await ui.Click("preview");
        Check(ui.Model.CanConfirm && ui.Find<Label>("review").Text.Length > 0);
        ui.Defer = true;
        ui.Send("confirm");
        var original = f.Authority.Current;
        f.Authority.Current = owner
            ? original with { OwnerId = Guid.NewGuid() }
            : original with { WorkspaceId = new("different-runner") };
        ui.View.Refresh();
        CheckPrivateFieldsCleared(ui);
        Check(!ui.Find<Button>("cancel").IsVisible);
        await ui.Release();
        f.Authority.Current = original with { ActivationGeneration = original.ActivationGeneration + 2 };
        ui.View.Refresh();
        CheckPrivateFieldsCleared(ui);
        Equal(1, f.Core.Commits);
    }

    private static async Task ViewPendingSelectionChange()
    {
        using var f = new Fixture();
        var ui = await ReputationView.Create(f);
        ui.Find<Entry>("street-cred").Text = "1";
        ui.Find<Editor>("reason").Text = "Private pending award";
        await ui.Click("preview");
        f.Core.LoseResponse = true;
        await ui.Click("confirm");
        Check(ui.Model.CanRecover);
        var operation = ui.Model.OperationId;
        ui.View.SetLifetime(new CancellationToken(canceled: true));
        CheckPrivateFieldsCleared(ui);
        Check(ui.Model.HasRetainedIntent);
        Equal(operation, ui.Model.OperationId);
        ui.View.SetLifetime(default);
        Check(ui.Find<Button>("recover").IsEnabled);
        var original = f.Authority.Current;
        f.Authority.Current = original with { OwnerId = Guid.NewGuid(), ActivationGeneration = 2 };
        ui.View.Refresh();
        CheckPrivateFieldsCleared(ui);
        Check(ui.Model.HasRetainedIntent);
        Equal(operation, ui.Model.OperationId);
        f.Authority.Current = original with { ActivationGeneration = 3 };
        var reopened = await ReputationView.Create(f);
        Check(reopened.Model.CanRecover);
        Equal(operation, reopened.Model.OperationId);
        await reopened.Click("recover");
        Check(reopened.Model.CanFinish);
        Equal(1, f.Core.Commits);
    }

    private static async Task ViewBusyRefresh()
    {
        using var f = new Fixture();
        var ui = await ReputationView.Create(f);
        ui.Find<Editor>("reason").Text = "Retain this draft";
        ui.Find<Entry>("street-cred").Text = "+01";
        var original = f.Authority.Current;
        f.Authority.Current = original with { IsBusy = true };
        ui.View.Refresh();
        f.Authority.Current = original;
        ui.View.Refresh();
        Equal("Retain this draft", ui.Find<Editor>("reason").Text);
        Equal("+01", ui.Find<Entry>("street-cred").Text);
        Equal(0, f.Core.Commits);
    }

    private static async Task ViewLanguages()
    {
        using var f = new Fixture();
        var original = CultureInfo.CurrentUICulture;
        var manager = new ResourceManager("Chummer.Android.Resources.Localization.PhoneStrings", typeof(Sr5CareerReputationView).Assembly);
        try
        {
            var keys = manager.GetResourceSet(CultureInfo.InvariantCulture, true, false)!
                .Cast<System.Collections.DictionaryEntry>().Select(pair => (string)pair.Key)
                .Where(key => key.StartsWith("ReputationWizard", StringComparison.Ordinal)).ToArray();
            Equal(43, keys.Length);
            Check(keys.Contains("ReputationWizardCancelReview"));
            Check(keys.Contains("ReputationWizardSeparateBurn"));
            Check(keys.Contains("ReputationWizardPendingBurn"));
            Check(keys.Contains("ReputationWizardPendingAdjustment"));
            foreach (string language in new[] { "en-GB", "de-AT", "es-MX" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                foreach (string key in keys) Check(!string.IsNullOrEmpty(manager.GetString(key, CultureInfo.CurrentUICulture)));
                var ui = await ReputationView.Create(f);
                Equal(manager.GetString("ReputationWizardConfirm", CultureInfo.CurrentUICulture), ui.Find<Button>("confirm").Text);
                Equal(manager.GetString("ReputationWizardCancelReview", CultureInfo.CurrentUICulture), ui.Find<Button>("cancel").Text);
                ui.Find<Entry>("street-cred").Text = "1";
                var guidance = ui.Find<Label>("separate-burn");
                Check(guidance.IsVisible);
                Equal(manager.GetString("ReputationWizardSeparateBurn", CultureInfo.CurrentUICulture), guidance.Text);
                await ui.Click("preview");
                Check(ui.Model.CanConfirm && !ui.Find<Label>("review").Text.Contains("{0}"));
            }
            foreach (string language in new[] { "de", "es" })
            {
                var satellite = manager.GetResourceSet(CultureInfo.GetCultureInfo(language), true, false)!;
                foreach (string key in keys) Check(!string.IsNullOrEmpty(satellite.GetString(key)));
            }
        }
        finally { CultureInfo.CurrentUICulture = original; }
        Equal(0, f.Core.Commits);
    }

    private sealed class ReputationView
    {
        public Sr5CareerReputationPhoneModel Model { get; }
        public Sr5CareerReputationView View { get; }
        private Task _pending = Task.CompletedTask;
        private Func<Task>? _queued;
        private TaskCompletionSource? _released;
        public bool Defer { get; set; }
        public int Finishes { get; private set; }
        private ReputationView(Sr5CareerReputationPhoneModel model)
        {
            Model = model;
            View = new(model, action =>
            {
                if (!Defer) return _pending = action();
                _queued = action;
                _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
                return _pending = _released.Task;
            }, () => { Finishes++; return Task.CompletedTask; });
        }
        public static async Task<ReputationView> Create(Fixture fixture)
        { var model = fixture.Phone(); await model.InitializeAsync(); return new(model); }
        public T Find<T>(string id) where T : View
            => Descendants(View).OfType<T>().Single(control => control.AutomationId == "sr5-reputation-" + id);
        public void Send(string id) => ((IButtonController)Find<Button>(id)).SendClicked();
        public async Task Click(string id) { Send(id); await _pending.WaitAsync(TimeSpan.FromSeconds(20)); }
        public async Task Release() { await _queued!(); _released!.SetResult(); await _pending; }
        private static IEnumerable<Element> Descendants(Element element)
        {
            yield return element;
            if (element is IElementController controller)
                foreach (var child in controller.LogicalChildren)
                    foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}
