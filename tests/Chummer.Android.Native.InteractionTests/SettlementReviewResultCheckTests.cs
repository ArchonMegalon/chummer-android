using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunSettlementReviewResultCheckAsync()
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await SettlementReviewRecoversOriginalAsync(ui);
            foreach (string change in new[] { "owner", "runner", "selection-returned", "departed", "returned", "covered", "disposed", "checkpoint" })
                await SettlementReviewRejectsStaleResultAsync(ui, change);
            foreach (string change in new[] { "owner", "runner" })
                await SettlementReviewRejectsStaleEntryAsync(ui, change);
            foreach (string culture in new[] { "en-GB", "de-AT", "es-MX" })
            {
                var locale = CultureInfo.GetCultureInfo(culture);
                foreach (string key in new[] { "Check whether settlement was saved", "Checking whether settlement was saved…" })
                    Require(!string.IsNullOrWhiteSpace(Sr5CareerFlowStrings.Text(key, locale))
                        && (culture == "en-GB" || Sr5CareerFlowStrings.Text(key, locale) != key),
                        $"Missing result-check localization for {culture}.");
            }
            Console.WriteLine("PASS settlement review result-check localized labels en-GB/de-AT/es-MX");
        });
    }

    private static async Task SettlementReviewRecoversOriginalAsync(IssuedPageUiContext ui)
    {
        using var f = new SettlementResultFixture();
        Require(f.Apply.IsEnabled && !f.Resolve.IsVisible, "Reviewed checkpoint exposed recovery prematurely.");
        await f.SubmitUnknownAsync(ui);
        string applying = f.Page.Backend.Payload;
        string custody = f.Page.OwnerBackend.Payload;
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<CharacterAfterRunSettlementResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Presenter.Lookup = _ => { received.TrySetResult(); return response.Task; };
        Task pending = ui.BeginAsyncVoid(() => ((IButtonController)f.Resolve).SendClicked());
        try
        {
            await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Require(!pending.IsCompleted && !f.Apply.IsEnabled && !f.Resolve.IsEnabled
                && f.Saving.IsVisible && f.Saving.IsRunning
                && f.Resolve.Text == Sr5CareerFlowStrings.Text("Check whether settlement was saved")
                && f.Status.Text == Sr5CareerFlowStrings.Text("Checking whether settlement was saved…"), "Lookup did not immediately show progress and disable both actions.");
            ((IButtonController)f.Resolve).SendClicked();
            ((IButtonController)f.Apply).SendClicked();
            Require(f.Presenter.Lookups == 1 && f.Presenter.Dispatches == 1, "An overlapping click dispatched work.");
        }
        finally
        {
            response.TrySetResult(null);
            await pending.WaitAsync(TimeSpan.FromSeconds(10));
        }
        f.RequireUncertain(applying, custody);
        f.Presenter.Lookup = _ => throw new IOException("Offline test transport");
        await f.ClickAsync(ui, f.Resolve);
        f.RequireUncertain(applying, custody);
        f.Presenter.Lookup = command =>
        {
            f.SetSavedRevision();
            return Task.FromResult<CharacterAfterRunSettlementResult?>(f.Success(command));
        };
        await f.ClickAsync(ui, f.Resolve);
        Require(f.Presenter.Dispatches == 1 && f.Presenter.Lookups == 3 && f.Page.ServiceCalls == 0,
            "Result checking resubmitted a settlement or reward.");
        Require(f.Store.TryReadOwnedRecordedReceipt(out var recorded, out string blocker), blocker);
        Require(recorded.Draft.Plan.TransactionId == f.Page.Checkpoint.Draft.Plan.TransactionId
            && recorded.Version == f.Page.Checkpoint.Version + 2
            && recorded.Receipt!.ReceiptDigest == Receipt(f.Page.Checkpoint.Draft).ReceiptDigest,
            "Lookup failed to record the original checkpoint's verified receipt.");
        Require(f.Navigation.NavigationStack.Last() is Sr5AfterRunSettlementReceiptPage receiptPage
            && Sr5AfterRunSettlementCheckpointCas.From(ResultCheckCheckpoint(receiptPage))
                == Sr5AfterRunSettlementCheckpointCas.From(recorded),
            "Verified lookup did not open the original durable receipt.");
        Require(!f.Apply.IsEnabled && !f.Saving.IsRunning && !f.Saving.IsVisible,
            "Verified completion left confirmation enabled or progress running.");
        f.Navigation.Stack.RemoveAt(f.Navigation.Stack.Count - 1);
        f.Refresh();
        await f.ClickAsync(ui, f.Resolve);
        Require(f.Navigation.NavigationStack.Last() is Sr5AfterRunSettlementReceiptPage
            && f.Presenter.Dispatches == 1 && f.Presenter.Lookups == 3 && !f.Apply.IsEnabled,
            "Reopening the recorded result performed another lookup or mutation.");
        Console.WriteLine("PASS settlement review unknown -> unavailable -> offline -> verified original receipt; one settlement, zero reward calls");
    }

    private static async Task SettlementReviewRejectsStaleResultAsync(IssuedPageUiContext ui, string change)
    {
        using var f = new SettlementResultFixture();
        await f.SubmitUnknownAsync(ui);
        string applying = f.Page.Backend.Payload;
        string custody = f.Page.OwnerBackend.Payload;
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<CharacterAfterRunSettlementResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Presenter.Lookup = _ => { received.TrySetResult(); return response.Task; };
        Task pending = ui.BeginAsyncVoid(() => ((IButtonController)f.Resolve).SendClicked());
        try
        {
            await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
            f.SetSavedRevision();
            f.Change(change);
            if (change == "checkpoint")
            {
                // Inject changed storage; ordinary competing completion is blocked
                // by the active lookup lease. The page must retain its original CAS.
                var checkpoint = ResultCheckCheckpoint(f.Review);
                f.Page.Backend.Payload = JsonSerializer.Serialize(checkpoint with { Version = checkpoint.Version + 1 });
                applying = f.Page.Backend.Payload;
                custody = f.Page.OwnerBackend.Payload;
            }
        }
        finally
        {
            response.TrySetResult(f.Success(f.Page.Checkpoint.Draft.ToCommand()));
            await pending.WaitAsync(TimeSpan.FromSeconds(10));
        }
        Require(!f.Navigation.NavigationStack.OfType<Sr5AfterRunSettlementReceiptPage>().Any(),
            $"A stale {change} response displayed a receipt.");
        Require(f.Page.Backend.Payload == applying && f.Page.OwnerBackend.Payload == custody,
            $"A stale {change} response rewrote the journal or custody.");
        Require(f.Presenter.Dispatches == 1 && f.Presenter.Lookups == 1 && f.Page.ServiceCalls == 0
            && !f.Apply.IsEnabled && !f.Saving.IsRunning && !f.Saving.IsVisible,
            $"Stale {change} response changed dispatch counts or left incorrect controls.");
        Console.WriteLine($"PASS settlement review ignores late {change} lookup");
    }

    private static async Task SettlementReviewRejectsStaleEntryAsync(IssuedPageUiContext ui, string change)
    {
        using var f = new SettlementResultFixture();
        await f.SubmitUnknownAsync(ui);
        string applying = f.Page.Backend.Payload;
        f.Change(change);
        // The visible control has not refreshed yet: admission must still reject it.
        await f.ClickAsync(ui, f.Resolve);
        f.Refresh();
        Require(!f.Resolve.IsEnabled && !f.Apply.IsEnabled, $"Stale {change} entry retained enabled controls.");
        ((IButtonController)f.Resolve).SendClicked();
        Require(f.Presenter.Lookups == 0 && f.Presenter.Dispatches == 1 && f.Page.Backend.Payload == applying,
            $"Stale {change} entry admitted lookup or mutation.");
        Console.WriteLine($"PASS settlement review rejects {change} before lookup");
    }

    private static Sr5AfterRunSettlementCheckpoint ResultCheckCheckpoint(Page page)
        => (Sr5AfterRunSettlementCheckpoint)page.GetType()
            .GetField("_checkpoint", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;

    private sealed class SettlementResultFixture : IDisposable
    {
        public readonly PageFixture Page = new(staleCatalog: false);
        public readonly ResultCheckOwner Owner = new();
        public readonly ResultCheckPresenter Presenter;
        public readonly Sr5AfterRunSettlementCheckpointStore Store;
        public readonly Sr5AfterRunSettlementReviewPage Review;
        public readonly ResultCheckNavigation Navigation;
        public Button Apply => PageButton(Review, "sr5-after-run-confirm");
        public Button Resolve => PageButton(Review, "sr5-after-run-review-resolve");
        public ActivityIndicator Saving => Controls.OfType<ActivityIndicator>().Single();
        public Label Status => Controls.OfType<Label>().Single(x => x.AutomationId == "sr5-after-run-review-status");
        private IEnumerable<IView> Controls => ((VerticalStackLayout)((ScrollView)Review.Content!).Content).Children;

        public SettlementResultFixture()
        {
            Presenter = new(() => new RunnerSessionSr5AfterRunSettlementPresenter(Page.Coordinator).Binding,
                Page.Checkpoint.Draft);
            var authority = new Sr5AfterRunSettlementLiveCheckpointAuthority(Owner, Page.EditorState, () => Presenter.Binding);
            Store = new(Page.Backend, authority, new Sr5CareerMutationOwnerStore(Page.OwnerBackend));
            Review = new(Page.Coordinator, Page.EditorState, Page.Checkpoint.Draft, Page.Checkpoint,
                new(Presenter, Owner), Store, authority);
            Navigation = new(Review);
            ((NavigationProxy)Review.Navigation).Inner = Navigation;
            Admit();
        }
        public async Task SubmitUnknownAsync(IssuedPageUiContext ui)
        {
            await ClickAsync(ui, Apply);
            Require(Presenter.Dispatches == 1 && !Apply.IsEnabled && Resolve.IsVisible && Resolve.IsEnabled,
                "Unknown settlement did not expose a reachable result-check action.");
        }
        public Task ClickAsync(IssuedPageUiContext ui, Button button)
            => ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()).WaitAsync(TimeSpan.FromSeconds(10));
        public void Refresh() => typeof(Sr5AfterRunSettlementReviewPage)
            .GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Review, null);
        public void SetSavedRevision()
        {
            var saved = Page.State.ActiveWorkspace! with { ContentRevision = 42, SavedRevision = 42 };
            Page.State = Page.State with { OpenWorkspaces = [saved], Session = new(WorkspaceId, [saved], [WorkspaceId]) };
        }
        public CharacterAfterRunSettlementResult Success(CharacterAfterRunSettlementCommand command)
            => SuccessResult(Page.Checkpoint.Draft, Receipt(Page.Checkpoint.Draft), command, replayed: true);
        public void RequireUncertain(string applying, string custody)
            => Require(Page.Backend.Payload == applying && Page.OwnerBackend.Payload == custody
                && !Apply.IsEnabled && Resolve.IsVisible && Resolve.IsEnabled
                && !Saving.IsVisible && !Saving.IsRunning && !string.IsNullOrWhiteSpace(Status.Text)
                && Resolve.Text == Sr5CareerFlowStrings.Text("Check whether settlement was saved")
                && !Navigation.NavigationStack.OfType<Sr5AfterRunSettlementReceiptPage>().Any(),
                "Unavailable lookup lost custody, enabled mutation, or stranded recovery.");
        public void Change(string change)
        {
            switch (change)
            {
                case "owner": Owner.CurrentOwnerId = Guid.NewGuid(); break;
                case "runner": Page.State = Page.State with { WorkspaceId = new(Guid.NewGuid().ToString("D")) }; break;
                case "selection-returned":
                    var original = Page.State;
                    Change("runner");
                    Page.Coordinator.CaptureAfterRunRewardBinding(OwnerId);
                    Page.State = original;
                    break;
                case "departed": Depart(); break;
                case "returned": Depart(); Admit(); break;
                case "covered": Navigation.Stack.Add(new ContentPage()); break;
                case "disposed": Page.Coordinator.Dispose(); break;
            }
        }
        private void Admit()
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var generation = typeof(NativePageBase).GetField("_appearanceGeneration", flags)!;
            generation.SetValue(Review, (long)generation.GetValue(Review)! + 1);
            typeof(NativePageBase).GetField("_subscribed", flags)!.SetValue(Review, 1);
        }
        private void Depart() => typeof(NativePageBase).GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Review, null);
        public void Dispose() { Depart(); Page.Dispose(); }
    }

    private sealed class ResultCheckOwner : ISr5CareerCheckpointOwnerAuthority
    {
        public Guid CurrentOwnerId { get; set; } = OwnerId;
    }

    private sealed class ResultCheckPresenter(Func<Sr5CareerRunnerBinding> binding, Sr5AfterRunSettlementDraft draft) : ISr5AfterRunSettlementPresenter
    {
        public int Dispatches;
        public int Lookups;
        public Func<CharacterAfterRunSettlementCommand, Task<CharacterAfterRunSettlementResult?>> Lookup = _ => Task.FromResult<CharacterAfterRunSettlementResult?>(null);
        public Sr5CareerRunnerBinding Binding => binding();
        public Task<Sr5AfterRunSettlementEditorState> LoadAsync(CancellationToken token) => throw new NotSupportedException();
        public Task<CharacterAfterRunSettlementResult?> SettleAsync(CharacterAfterRunSettlementCommand command, CancellationToken token)
        {
            Dispatches++;
            return Task.FromResult<CharacterAfterRunSettlementResult?>(null);
        }
        public Task<CharacterAfterRunSettlementResult?> LookupAsync(CharacterAfterRunSettlementCommand command, CancellationToken token)
        {
            Lookups++;
            Require(CharacterAfterRunSettlementServiceIntegrity.TryComputeCommandDigest(command, out var actual)
                && CharacterAfterRunSettlementServiceIntegrity.TryComputeCommandDigest(draft.ToCommand(), out var expected)
                && actual == expected, "Lookup changed the original settlement command identity.");
            return Lookup(command);
        }
    }

    // Real MAUI button events and pages; navigation records pushes without claiming native rendering.
    private sealed class ResultCheckNavigation(Page page) : INavigation
    {
        public List<Page> Stack { get; } = [page];
        public IReadOnlyList<Page> NavigationStack => Stack;
        public IReadOnlyList<Page> ModalStack => [];
        public Task PushAsync(Page page) { Stack.Add(page); return Task.CompletedTask; }
        public Task PushAsync(Page page, bool animated) => PushAsync(page);
        public void InsertPageBefore(Page page, Page before) => throw new NotSupportedException();
        public Task<Page> PopAsync() => throw new NotSupportedException();
        public Task<Page> PopAsync(bool animated) => throw new NotSupportedException();
        public Task<Page> PopModalAsync() => throw new NotSupportedException();
        public Task<Page> PopModalAsync(bool animated) => throw new NotSupportedException();
        public Task PopToRootAsync() => throw new NotSupportedException();
        public Task PopToRootAsync(bool animated) => throw new NotSupportedException();
        public Task PushModalAsync(Page page) => throw new NotSupportedException();
        public Task PushModalAsync(Page page, bool animated) => throw new NotSupportedException();
        public void RemovePage(Page page) => throw new NotSupportedException();
    }
}
