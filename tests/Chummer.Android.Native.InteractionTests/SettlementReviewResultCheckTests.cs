using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Storage;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunSettlementReviewResultCheckAsync()
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await NativeSettlementAdmissionSeparatesRecoveryAndDispatchAsync();
            foreach (string change in new[] { "dirty", "saved", "busy", "error" })
                await NativeSettlementLookupPreservesChangedRunnerAsync(ui, change);
            foreach (bool owned in new[] { false, true })
                await NativeSettlementDispatchReloadsOwnSuccessorAsync(ui, owned);
            await SettlementReviewRejectsBusyApplyResultAsync(ui);
            await SettlementReviewRejectsReselectedRunnerConfirmationAsync(ui);
            await SettlementReviewRejectsDepartedConfirmationAsync(ui);
            foreach (string change in new[] { "runner", "selection-returned", "owner-context", "busy", "saved" })
                await SettlementReviewWithdrawsFencedBeginAsync(ui, change);
            await SettlementPendingReleaseRequiresUndispatchedInvocationAsync();
            SettlementPendingReleasePreservesUncertainStorage();
            foreach (long revision in new[] { 42L, 44L })
                await SettlementReviewRecoversOriginalAsync(ui, revision);
            foreach (string change in new[] { "owner", "runner", "selection-returned", "departed", "returned", "covered", "disposed", "checkpoint", "busy" })
                await SettlementReviewRejectsStaleResultAsync(ui, change);
            foreach (string change in new[] { "owner", "runner", "busy" })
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

    public static async Task RunSettlementStorageFailureAsync()
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var f = new SettlementResultFixture(usePreferences: true);
            var preferences = (RuntimePreferences)Preferences.Default;
            preferences.FailSettlementWrite = true;
            Require(f.Apply.IsEnabled && !Sr5DurablePreferences.RequiresRestart, "Reviewed settlement was unavailable.");
            await f.ClickAsync(ui, f.Apply);
            string owner = f.Page.OwnerBackend.Payload;
            Require(Sr5DurablePreferences.RequiresRestart && preferences.RejectedWrites == 1
                && !string.IsNullOrWhiteSpace(owner) && f.Presenter.Dispatches == 0,
                "Failed Applying commit lost custody or dispatched the settlement.");
            string message = Sr5CareerFlowStrings.Text(
                "The last save could not be verified. Restart Chummer and reopen After Run to check the original settlement.");
            foreach (bool refresh in new[] { false, true })
            {
                if (refresh) f.Refresh();
                Require(!f.Apply.IsEnabled && !f.Resolve.IsEnabled && !f.Saving.IsRunning
                    && f.Status.IsVisible && f.Status.Text == message,
                    "Uncertain storage exposed stale confirmation or lost restart guidance.");
                await f.ClickAsync(ui, f.Apply);
            }
            Require(preferences.RejectedWrites == 1 && f.Page.OwnerBackend.Payload == owner && f.Presenter.Dispatches == 0,
                "The disabled settlement action wrote again, released custody or dispatched.");
            Console.WriteLine("PASS failed Applying save disables stale confirmation and retains the original owner");
        });
    }

    private static async Task NativeSettlementAdmissionSeparatesRecoveryAndDispatchAsync()
    {
        using var f = new SettlementResultFixture();
        foreach (long revision in new[] { 42L, 44L })
        {
            f.SetSavedRevision(revision);
            var command = f.Page.Checkpoint.Draft.ToCommand();
            bool refused = false;
            try { await f.Page.Coordinator.SettleAfterRunAsync(command); }
            catch (InvalidOperationException) { refused = true; }
            Require(refused, "Native dispatch admitted changed saved state.");
            // This fixture has no settlement service. Admission may return
            // unavailable for lookup, but must not reject a later clean save.
            Require(await f.Page.Coordinator.LookupAfterRunAsync(command) is null,
                "Missing recovery composition produced a settlement result.");
            Require(f.Page.ServiceCalls == 0, "Recovery admission called another mutation service.");
        }
    }

    private static async Task NativeSettlementLookupPreservesChangedRunnerAsync(IssuedPageUiContext ui, string change)
    {
        using var f = new SettlementResultFixture();
        using var native = new SettlementResultNativeRuntime(f);
        await f.SubmitUnknownAsync(ui);
        f.SetSavedRevision(43);
        f.Refresh();
        string applying = f.Page.Backend.Payload;
        string custody = f.Page.OwnerBackend.Payload;
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<CharacterAfterRunSettlementResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        native.Lookup = command =>
        {
            Require(command == f.Page.Checkpoint.Draft.ToCommand(), "Native lookup changed the captured command.");
            received.TrySetResult();
            return response.Task.GetAwaiter().GetResult();
        };
        f.Presenter.Lookup = command => native.Coordinator.LookupAfterRunAsync(command);
        CharacterOverviewState changed = f.Page.State;
        Task pending = ui.BeginAsyncVoid(() => ((IButtonController)f.Resolve).SendClicked());
        try
        {
            await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (change is "dirty" or "saved")
            {
                var edited = f.Page.State.ActiveWorkspace! with
                {
                    Name = "Newer settlement test edit",
                    ContentRevision = 44,
                    SavedRevision = change == "dirty" ? 43 : 44
                };
                f.Page.State = f.Page.State with
                {
                    OpenWorkspaces = [edited],
                    Session = new(WorkspaceId, [edited], [WorkspaceId])
                };
            }
            else if (change == "busy") f.Change("busy");
            else f.Page.State = f.Page.State with { Error = "A newer load failed." };
            changed = f.Page.State;
        }
        finally
        {
            response.TrySetResult(f.Success(f.Page.Checkpoint.Draft.ToCommand(), 43));
            await pending.WaitAsync(TimeSpan.FromSeconds(10));
        }
        Require(native.Reloads == 0 && native.ShellSyncs == 0 && ReferenceEquals(f.Page.State, changed),
            $"A delayed native {change} lookup reloaded or replaced the newer runner state.");
        Require(f.Page.Backend.Payload == applying && f.Page.OwnerBackend.Payload == custody
            && ResultCheckCheckpoint(f.Review).Phase == Sr5CareerCheckpointPhase.Applying,
            $"A delayed native {change} lookup changed Applying custody.");
        Require(native.Lookups == 1 && native.Dispatches == 0
            && f.Presenter.Dispatches == 1 && f.Presenter.Lookups == 1 && f.Page.ServiceCalls == 0
            && !f.Navigation.NavigationStack.OfType<Sr5AfterRunSettlementReceiptPage>().Any(),
            $"A delayed native {change} lookup redispatched or displayed a receipt.");
        Console.WriteLine($"PASS delayed native {change} settlement lookup retains runner edits and Applying custody without reload");
    }

    private static async Task NativeSettlementDispatchReloadsOwnSuccessorAsync(IssuedPageUiContext ui, bool owned)
    {
        using var f = new SettlementResultFixture(owned ? new ControlledLinkedOwner() : null);
        using var native = new SettlementResultNativeRuntime(f);
        native.Settle = command => SuccessResult(f.Page.Checkpoint.Draft,
            Receipt(f.Page.Checkpoint.Draft), command, replayed: false);
        f.Presenter.Dispatch = command => native.Coordinator.SettleAfterRunAsync(command);
        await f.ClickAsync(ui, f.Apply);
        Require(native.Dispatches == 1 && native.Lookups == 0 && native.Reloads == 1 && native.ShellSyncs == 1
            && f.Page.State.ContentRevision == 42 && f.Page.State.SavedRevision == 42 && !f.Page.State.IsDirty,
            "Original settlement dispatch failed to reload and synchronize its clean successor exactly once.");
        Require(f.Store.TryReadOwnedRecordedReceipt(out _, out string blocker), blocker);
        Require(f.Navigation.NavigationStack.Last() is Sr5AfterRunSettlementReceiptPage
            && f.Presenter.Dispatches == 1 && f.Presenter.Lookups == 0 && f.Page.ServiceCalls == 0,
            "Original native dispatch did not complete through the recorded receipt path.");
        Console.WriteLine($"PASS original native settlement dispatch reloads its own clean successor and records the receipt (owner-bound: {owned})");
    }

    private static async Task SettlementReviewRejectsBusyApplyResultAsync(IssuedPageUiContext ui)
    {
        using var f = new SettlementResultFixture();
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<CharacterAfterRunSettlementResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Presenter.Dispatch = _ => { received.TrySetResult(); return response.Task; };
        string applying = string.Empty;
        string custody = string.Empty;
        Task pending = ui.BeginAsyncVoid(() => ((IButtonController)f.Apply).SendClicked());
        try
        {
            await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
            applying = f.Page.Backend.Payload;
            custody = f.Page.OwnerBackend.Payload;
            f.SetSavedRevision();
            f.Change("busy");
        }
        finally
        {
            response.TrySetResult(SuccessResult(f.Page.Checkpoint.Draft, Receipt(f.Page.Checkpoint.Draft),
                f.Page.Checkpoint.Draft.ToCommand(), replayed: false));
            await pending.WaitAsync(TimeSpan.FromSeconds(10));
        }
        Require(f.Page.Backend.Payload == applying && f.Page.OwnerBackend.Payload == custody
            && ResultCheckCheckpoint(f.Review).Phase == Sr5CareerCheckpointPhase.Applying
            && !f.Navigation.NavigationStack.OfType<Sr5AfterRunSettlementReceiptPage>().Any(),
            "A busy settlement completion persisted or released Applying custody.");
        Require(f.Presenter.Dispatches == 1 && f.Presenter.Lookups == 0 && f.Page.ServiceCalls == 0
            && !f.Apply.IsEnabled && !f.Resolve.IsEnabled && !f.Saving.IsRunning && !f.Saving.IsVisible,
            "A busy settlement completion redispatched or retained enabled controls.");
        Console.WriteLine("PASS busy original settlement completion retains Applying custody without receipt navigation");
    }

    private static async Task SettlementReviewRecoversOriginalAsync(IssuedPageUiContext ui, long revision)
    {
        using var f = new SettlementResultFixture();
        Require(f.Apply.IsEnabled && !f.Resolve.IsVisible, "Reviewed checkpoint exposed recovery prematurely.");
        await f.SubmitUnknownAsync(ui);
        if (revision > 42)
        {
            f.SetSavedRevision(revision);
            f.Refresh();
            Require(!f.Apply.IsEnabled && f.Resolve.IsEnabled,
                "A later clean save stranded receipt recovery or reenabled confirmation.");
        }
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
            f.SetSavedRevision(revision);
            return Task.FromResult<CharacterAfterRunSettlementResult?>(f.Success(command, revision));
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
        Console.WriteLine($"PASS settlement review at revision {revision}: unknown -> unavailable -> offline -> verified original receipt; one settlement, zero reward calls");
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

    private static async Task SettlementReviewRejectsDepartedConfirmationAsync(IssuedPageUiContext ui)
    {
        using var f = new SettlementResultFixture();
        Require(f.Apply.IsVisible && f.Apply.IsEnabled, "Original reviewed runner could not confirm.");
        var originalState = f.Page.State;
        var originalSelection = f.Page.Coordinator.CaptureAfterRunRewardBinding(OwnerId);
        var reviewed = Sr5AfterRunSettlementCheckpointCas.From(ResultCheckCheckpoint(f.Review));
        string journal = f.Page.Backend.Payload;
        string custody = f.Page.OwnerBackend.Payload;

        f.Change("departed");
        Require(ReferenceEquals(f.Page.State, originalState)
            && f.Page.Coordinator.CaptureAfterRunRewardBinding(OwnerId).SameSelection(originalSelection)
            && f.Apply.IsEnabled,
            "The late Confirm case must retain the runner and previously enabled control.");
        int starts = ui.AsyncVoidStarts;
        await f.ClickAsync(ui, f.Apply);
        Require(ui.AsyncVoidStarts > starts, "The late Confirm click did not enter the actual page callback.");

        Require(ResultCheckCheckpoint(f.Review).Phase == Sr5CareerCheckpointPhase.Reviewed
            && Sr5AfterRunSettlementCheckpointCas.From(ResultCheckCheckpoint(f.Review)) == reviewed
            && f.Page.Backend.Payload == journal && f.Page.OwnerBackend.Payload == custody,
            "A departed Confirm click changed the durable Reviewed checkpoint or took Applying custody.");
        bool actionRunning = (bool)typeof(NativePageBase)
            .GetProperty("IsPageActionRunning", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(f.Review)!;
        Require(f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0 && f.Page.ServiceCalls == 0
            && !actionRunning && !f.Resolve.IsVisible && !f.Saving.IsRunning && !f.Saving.IsVisible
            && !f.Navigation.NavigationStack.OfType<Sr5AfterRunSettlementReceiptPage>().Any(),
            "A departed Confirm click dispatched, looked up, retained the action gate, or exposed recovery.");
        Console.WriteLine("PASS late Confirm after departure preserves Reviewed custody and releases the action gate");
    }

    private static async Task SettlementReviewRejectsReselectedRunnerConfirmationAsync(IssuedPageUiContext ui)
    {
        foreach (bool refresh in new[] { false, true })
        {
            using var f = new SettlementResultFixture();
            Require(f.Apply.IsEnabled && !f.Resolve.IsVisible, "Original reviewed runner could not confirm.");
            var originalState = f.Page.State;
            var originalSelection = f.Page.Coordinator.CaptureAfterRunRewardBinding(OwnerId);
            var reviewed = Sr5AfterRunSettlementCheckpointCas.From(ResultCheckCheckpoint(f.Review));
            string journal = f.Page.Backend.Payload;
            string custody = f.Page.OwnerBackend.Payload;

            f.Change("selection-returned");
            Require(ReferenceEquals(f.Page.State, originalState)
                && !f.Page.Coordinator.CaptureAfterRunRewardBinding(OwnerId).SameSelection(originalSelection),
                "A -> B -> A did not restore the original state with a different selection.");
            if (refresh)
            {
                f.Refresh();
                Require(!f.Apply.IsEnabled, "A -> B -> A reenabled stale settlement confirmation.");
            }
            else
                Require(f.Apply.IsEnabled, "The stale-click case refreshed before exercising apply admission.");

            // Exercise the previously enabled button before a refresh, as well
            // as the disabled control after the selection has been observed.
            await f.ClickAsync(ui, f.Apply);
            f.Refresh();
            Require(ResultCheckCheckpoint(f.Review).Phase == Sr5CareerCheckpointPhase.Reviewed
                && Sr5AfterRunSettlementCheckpointCas.From(ResultCheckCheckpoint(f.Review)) == reviewed
                && f.Page.Backend.Payload == journal && f.Page.OwnerBackend.Payload == custody,
                "Stale runner confirmation took Applying custody without dispatching a settlement.");
            Require(f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0 && f.Page.ServiceCalls == 0
                && !f.Apply.IsEnabled && !f.Resolve.IsVisible && !f.Saving.IsRunning && !f.Saving.IsVisible
                && !f.Navigation.NavigationStack.OfType<Sr5AfterRunSettlementReceiptPage>().Any(),
                "Stale runner confirmation dispatched work, exposed recovery, or retained enabled controls.");
        }
        Console.WriteLine("PASS A -> B -> A settlement confirmation retains Reviewed custody before and after refresh with zero dispatches");
    }

    private static async Task SettlementReviewWithdrawsFencedBeginAsync(IssuedPageUiContext ui, string change)
    {
        using var f = new SettlementResultFixture(new ControlledLinkedOwner());
        var reviewed = f.Page.Checkpoint;
        Guid cachedOwner = f.Owner.CurrentOwnerId;
        var selection = f.Page.Coordinator.CaptureAfterRunRewardBinding(cachedOwner);
        Require(f.Page.State.DisplayOwnerContext is not null, "The write race needs a linked display owner context.");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resume = new ManualResetEventSlim();
        f.Page.Backend.BeforeWrite = () =>
        {
            f.Page.Backend.BeforeWrite = null;
            entered.TrySetResult();
            if (!resume.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("The Applying write was not resumed.");
        };
        Task click = f.ClickAsync(ui, f.Apply);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Require(!click.IsCompleted && f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0
                && !string.IsNullOrWhiteSpace(f.Page.OwnerBackend.Payload)
                && JsonSerializer.Deserialize<Sr5AfterRunSettlementCheckpoint>(f.Page.Backend.Payload)!.Phase
                    == Sr5CareerCheckpointPhase.Reviewed,
                "The race was not paused between owner reservation and the Applying write.");
            if (change == "saved")
            {
                long successor = reviewed.Draft.ExpectedWorkspaceRevision + 1;
                f.SetSavedRevision(successor);
                Require(f.Page.State.ContentRevision == successor && f.Page.State.SavedRevision == successor
                    && !f.Page.State.IsDirty
                    && f.Page.Coordinator.CaptureAfterRunRewardBinding(cachedOwner).SameSelection(selection),
                    "The write race needs a clean n+1 save of the same selected runner.");
            }
            else
                f.Change(change);
            Require(f.Owner.CurrentOwnerId == cachedOwner,
                "The owner-context race must leave the production-style cached owner GUID unchanged.");
        }
        finally
        {
            resume.Set();
            await click;
        }
        var restored = JsonSerializer.Deserialize<Sr5AfterRunSettlementCheckpoint>(f.Page.Backend.Payload)!;
        Require(restored.Phase == Sr5CareerCheckpointPhase.Reviewed
            && restored.Version == reviewed.Version + 2 && restored.MatchesActionDraft(reviewed.Draft)
            && Sr5AfterRunSettlementCheckpointCas.From(restored).Matches(ResultCheckCheckpoint(f.Review))
            && string.IsNullOrWhiteSpace(f.Page.OwnerBackend.Payload),
            $"Fenced {change} confirmation stranded its newly reserved Applying marker.");
        Require(f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0 && f.Page.ServiceCalls == 0
            && !f.Apply.IsEnabled && !f.Resolve.IsVisible && !f.Saving.IsRunning && !f.Saving.IsVisible
            && !string.IsNullOrWhiteSpace(f.Status.Text)
            && !f.Navigation.NavigationStack.OfType<Sr5AfterRunSettlementReceiptPage>().Any(),
            $"Fenced {change} confirmation dispatched, retried, or exposed a receipt.");
        Console.WriteLine($"PASS {change} during Applying write releases only newly begun undispatched custody");
    }

    private static async Task SettlementPendingReleaseRequiresUndispatchedInvocationAsync()
    {
        foreach (bool lookup in new[] { false, true })
        {
            using var f = new SettlementResultFixture();
            Require(f.Store.TryBeginApplyForDispatch(Sr5AfterRunSettlementCheckpointCas.From(f.Page.Checkpoint),
                out var applying, out var pending, out var blocker) && pending is not null, blocker);
            using var release = pending!;
            string journal = f.Page.Backend.Payload;
            string custody = f.Page.OwnerBackend.Payload;
            var coordinator = new Sr5AfterRunSettlementCoordinator(f.Presenter, f.Owner);
            // A different store over the same journal must also invalidate the
            // original invocation's release capability, even for an unknown result.
            if (lookup) await coordinator.ResolveAsync(applying, f.Page.Store);
            else await coordinator.ApplyAsync(applying.Draft, applying, f.Page.Store);
            Require(!f.Store.TryReleaseBeforeDispatch(release, out _, out _)
                && f.Page.Backend.Payload == journal && f.Page.OwnerBackend.Payload == custody
                && f.Presenter.Dispatches == (lookup ? 0 : 1) && f.Presenter.Lookups == (lookup ? 1 : 0),
                "Execution or lookup left an uncertain attempt eligible for pre-dispatch release.");
        }
        using (var f = new SettlementResultFixture())
        {
            Require(f.Store.TryBeginApplyForDispatch(Sr5AfterRunSettlementCheckpointCas.From(f.Page.Checkpoint),
                out var applying, out var pending, out var blocker) && pending is not null, blocker);
            using var release = pending!;
            string journal = f.Page.Backend.Payload;
            string custody = f.Page.OwnerBackend.Payload;
            using (await f.Page.Store.AcquireDurableApplyingLeaseAsync(applying, CancellationToken.None))
                Require(!f.Store.TryReleaseBeforeDispatch(release, out _, out _),
                    "Pre-dispatch release waited for or bypassed an active execution lease.");
            Require(!f.Store.TryReleaseBeforeDispatch(release, out _, out _)
                && f.Page.Backend.Payload == journal && f.Page.OwnerBackend.Payload == custody,
                "A release refused during execution became retryable after the lease ended.");
        }
        using (var f = new SettlementResultFixture())
        {
            var reviewed = f.Page.Checkpoint;
            Require(f.Store.TryBeginApply(Sr5AfterRunSettlementCheckpointCas.From(reviewed), out _, out var blocker), blocker);
            // Simulate an uncertain old begin whose domain rollback survived
            // while its shared marker remained durable. It is not a new reservation.
            f.Page.Backend.Payload = JsonSerializer.Serialize(reviewed);
            string custody = f.Page.OwnerBackend.Payload;
            Require(!f.Store.TryBeginApplyForDispatch(Sr5AfterRunSettlementCheckpointCas.From(reviewed),
                out _, out var pending, out _) && pending is null
                && f.Page.Backend.Payload == JsonSerializer.Serialize(reviewed)
                && f.Page.OwnerBackend.Payload == custody,
                "An existing uncertain reservation acquired fresh dispatch/release authority.");
        }
        Console.WriteLine("PASS pre-dispatch release cannot adopt old custody or release an executed/observed attempt");
    }

    private static void SettlementPendingReleasePreservesUncertainStorage()
    {
        foreach (string change in new[] { "checkpoint", "owner", "malformed-owner", "pending-resolution", "write-failure" })
        {
            using var f = new SettlementResultFixture();
            Require(f.Store.TryBeginApplyForDispatch(Sr5AfterRunSettlementCheckpointCas.From(f.Page.Checkpoint),
                out var applying, out var pending, out var blocker) && pending is not null, blocker);
            using var release = pending!;
            switch (change)
            {
                case "checkpoint":
                    f.Page.Backend.Payload = JsonSerializer.Serialize(applying with { Version = applying.Version + 1 });
                    break;
                case "owner":
                    var owner = JsonSerializer.Deserialize<Sr5CareerMutationOwner>(f.Page.OwnerBackend.Payload)!;
                    f.Page.OwnerBackend.Payload = JsonSerializer.Serialize(owner with { ActionId = Guid.NewGuid() });
                    break;
                case "malformed-owner":
                    f.Page.OwnerBackend.Payload = "unreadable shared custody";
                    break;
                case "pending-resolution":
                    var staged = JsonSerializer.SerializeToNode(applying)!;
                    staged["PendingResolution"] = JsonSerializer.SerializeToNode(applying);
                    f.Page.Backend.Payload = staged.ToJsonString();
                    break;
                case "write-failure":
                    f.Page.Backend.BeforeWrite = () => throw new IOException("Injected withdrawal write failure.");
                    break;
            }
            string journal = f.Page.Backend.Payload;
            string custody = f.Page.OwnerBackend.Payload;
            Require(!f.Store.TryReleaseBeforeDispatch(release, out _, out _)
                && f.Page.Backend.Payload == journal && f.Page.OwnerBackend.Payload == custody,
                $"Pre-dispatch release cleared {change} custody without exact durable proof.");
            f.Page.Backend.BeforeWrite = null;
            Require(!f.Store.TryReleaseBeforeDispatch(release, out _, out _)
                && f.Page.Backend.Payload == journal && f.Page.OwnerBackend.Payload == custody,
                "A failed withdrawal was silently retryable.");
        }
        using (var f = new SettlementResultFixture())
        {
            int writes = 0;
            f.Page.Backend.BeforeWrite = () =>
            {
                if (++writes > 1) throw new IOException("Injected begin rollback failure.");
                f.Page.Backend.BeforeRead = () => throw new IOException("Injected begin read-back failure.");
            };
            Require(!f.Store.TryBeginApplyForDispatch(Sr5AfterRunSettlementCheckpointCas.From(f.Page.Checkpoint),
                out _, out var pending, out _) && pending is null
                && JsonSerializer.Deserialize<Sr5AfterRunSettlementCheckpoint>(f.Page.Backend.Payload)!.Phase
                    == Sr5CareerCheckpointPhase.Applying
                && !string.IsNullOrWhiteSpace(f.Page.OwnerBackend.Payload),
                "An uncertain Applying write produced a pre-dispatch release capability.");
            f.Page.Backend.BeforeWrite = f.Page.Backend.BeforeRead = null;
        }
        Console.WriteLine("PASS changed CAS, staged resolution, and uncertain writes retain custody without retry");
    }

    private static Sr5AfterRunSettlementCheckpoint ResultCheckCheckpoint(Page page)
        => (Sr5AfterRunSettlementCheckpoint)page.GetType()
            .GetField("_checkpoint", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;

    private sealed class SettlementResultFixture : IDisposable
    {
        public readonly PageFixture Page;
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
        private readonly IPreferences _priorPreferences = Preferences.Default;
        private readonly MethodInfo _setPreferences = typeof(Preferences).GetMethod("SetDefault",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;

        public SettlementResultFixture(ControlledLinkedOwner? receiptOwner = null, bool usePreferences = false)
        {
            // The owner-bound wizard captures natural recovery during construction,
            // before the native settlement runtime is created.
            var preferences = new RuntimePreferences();
            preferences.Set("sr5.career.owner.v1", Owner.CurrentOwnerId.ToString("D"));
            _setPreferences.Invoke(null, [preferences]);
            try
            {
                Page = new(staleCatalog: false, receiptOwner: receiptOwner);
                Presenter = new(() => new RunnerSessionSr5AfterRunSettlementPresenter(Page.Coordinator).Binding,
                    Page.Checkpoint.Draft);
                var authority = new Sr5AfterRunSettlementLiveCheckpointAuthority(Owner, Page.EditorState, () => Presenter.Binding);
                ISr5CareerCheckpointBackend backend = Page.Backend;
                if (usePreferences)
                {
                    backend = new PreferencesSr5AfterRunSettlementCheckpointBackend();
                    backend.Write(Page.Backend.Payload);
                }
                Store = new(backend, authority, new Sr5CareerMutationOwnerStore(Page.OwnerBackend));
                Review = new(Page.Coordinator, Page.EditorState, Page.Checkpoint.Draft, Page.Checkpoint,
                    new(Presenter, Owner), Store, authority);
                Navigation = new(Review);
                ((NavigationProxy)Review.Navigation).Inner = Navigation;
                Admit();
            }
            catch
            {
                _setPreferences.Invoke(null, [_priorPreferences]);
                throw;
            }
        }
        public async Task SubmitUnknownAsync(IssuedPageUiContext ui)
        {
            await ClickAsync(ui, Apply);
            Require(Presenter.Dispatches == 1 && !Apply.IsEnabled && Resolve.IsVisible && Resolve.IsEnabled,
                "Unknown settlement did not expose a reachable result-check action.");
        }
        public Task ClickAsync(IssuedPageUiContext ui, Button button)
        {
            if (button.IsEnabled)
                return ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()).WaitAsync(TimeSpan.FromSeconds(10));

            // MAUI suppresses disabled clicks before invoking the async-void
            // handler. Keep the real click and verify that no callback began.
            int starts = ui.AsyncVoidStarts;
            ((IButtonController)button).SendClicked();
            Require(ui.AsyncVoidStarts == starts, "A disabled settlement button entered a page callback.");
            return Task.CompletedTask;
        }
        public void Refresh() => typeof(Sr5AfterRunSettlementReviewPage)
            .GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Review, null);
        public void SetSavedRevision(long revision = 42)
        {
            var saved = Page.State.ActiveWorkspace! with { ContentRevision = revision, SavedRevision = revision };
            Page.State = Page.State with
            {
                OpenWorkspaces = [saved],
                Session = Page.State.Session with { OpenWorkspaces = [saved] }
            };
        }
        public CharacterAfterRunSettlementResult Success(CharacterAfterRunSettlementCommand command, long revision = 42)
            => SuccessResult(Page.Checkpoint.Draft, Receipt(Page.Checkpoint.Draft), command, replayed: true, observedRevision: revision);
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
                case "owner-context":
                    Page.State = Page.State with { DisplayOwnerContext = null,
                        Session = Page.State.Session with { OwnerContext = null } };
                    break;
                case "runner": Page.State = Page.State with { WorkspaceId = new(Guid.NewGuid().ToString("D")) }; break;
                case "busy": Page.State = Page.State with { IsBusy = true }; break;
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
        public void Dispose()
        {
            try { Depart(); Page.Dispose(); }
            finally { _setPreferences.Invoke(null, [_priorPreferences]); }
        }
    }

    private sealed class ResultCheckOwner : ISr5CareerCheckpointOwnerAuthority
    {
        public Guid CurrentOwnerId { get; set; } = OwnerId;
    }

    private sealed class ResultCheckPresenter(Func<Sr5CareerRunnerBinding> binding, Sr5AfterRunSettlementDraft draft) : ISr5AfterRunSettlementPresenter
    {
        public int Dispatches;
        public int Lookups;
        public Func<CharacterAfterRunSettlementCommand, Task<CharacterAfterRunSettlementResult?>> Dispatch = _ => Task.FromResult<CharacterAfterRunSettlementResult?>(null);
        public Func<CharacterAfterRunSettlementCommand, Task<CharacterAfterRunSettlementResult?>> Lookup = _ => Task.FromResult<CharacterAfterRunSettlementResult?>(null);
        public Sr5CareerRunnerBinding Binding => binding();
        public Task<Sr5AfterRunSettlementEditorState> LoadAsync(CancellationToken token) => throw new NotSupportedException();
        public Task<CharacterAfterRunSettlementResult?> SettleAsync(CharacterAfterRunSettlementCommand command, CancellationToken token)
        {
            Dispatches++;
            return Dispatch(command);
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

    // Exercise the real native settlement/reload path with controlled service and
    // presenter boundaries. Unexpected calls fail rather than touching a provider.
    private sealed class SettlementResultNativeRuntime : IDisposable
    {
        public readonly RunnerSessionCoordinator Coordinator;
        public int Dispatches;
        public int Lookups;
        public int Reloads;
        public int ShellSyncs;
        public Func<CharacterAfterRunSettlementCommand, CharacterAfterRunSettlementResult> Settle
            = _ => throw new InvalidOperationException("Unexpected native settlement dispatch.");
        public Func<CharacterAfterRunSettlementCommand, CharacterAfterRunSettlementResult> Lookup
            = _ => throw new InvalidOperationException("Unexpected native settlement lookup.");
        public SettlementResultNativeRuntime(SettlementResultFixture f)
        {
            var owner = f.Page.State.DisplayOwnerContext;
            var service = ResourcesDisclosureDependencyProxy.Create<ISettlementResultCheckService>((method, args) =>
            {
                var command = (CharacterAfterRunSettlementCommand)args![0]!;
                if (method == "Lookup") { Interlocked.Increment(ref Lookups); return Lookup(command); }
                if (method == "Settle") { Interlocked.Increment(ref Dispatches); return Settle(command); }
                throw new InvalidOperationException("Unexpected native settlement service call: " + method);
            });
            var presenter = ResourcesDisclosureDependencyProxy.Create<ISettlementResultCheckOverview>((method, args) =>
            {
                if (method == "get_State") return f.Page.State;
                if (method is "LoadAsync" or "LoadBeforeShellSyncAsync")
                {
                    Require(owner is null
                            ? method == "LoadAsync" && Equals(args![0], WorkspaceId)
                            : method == "LoadBeforeShellSyncAsync" && Equals(args![0], owner) && Equals(args[1], WorkspaceId),
                        "Native settlement used the wrong owner/workspace reload path.");
                    Interlocked.Increment(ref Reloads);
                    f.SetSavedRevision();
                    return Task.CompletedTask;
                }
                throw new InvalidOperationException("Unexpected native settlement presenter call: " + method);
            });
            var shell = ResourcesDisclosureDependencyProxy.Create<IShellPresenter>((method, args) =>
            {
                if (method == "get_State") return ShellState.Empty with { OwnerContext = owner, ActiveWorkspaceId = WorkspaceId };
                if (method == "SyncWorkspaceContextAsync")
                {
                    Require(owner is null
                            ? Equals(args![0], WorkspaceId)
                            : Equals(args![0], owner) && Equals(args[1], WorkspaceId),
                        "Native settlement synchronized another owner/workspace.");
                    Interlocked.Increment(ref ShellSyncs);
                    return Task.CompletedTask;
                }
                throw new InvalidOperationException("Unexpected native settlement shell call: " + method);
            });
            Coordinator = new RunnerSessionCoordinator(presenter,
                owner is null ? null! : ResourcesDisclosureDependencyProxy.Create<IResourcesDisclosureClient>((method, _) =>
                    method == "CaptureOwnerContext" ? owner
                        : throw new InvalidOperationException("Unexpected native settlement client call: " + method)),
                null!, null!, null!, null!, null!, shell,
                ResourcesDisclosureDependencyProxy.Create<IShellSurfaceResolver>((method, _) =>
                    method == "Resolve" ? ShellSurfaceState.Empty
                        : throw new InvalidOperationException("Unexpected native settlement surface call: " + method)),
                null!, null!, null!, null!, StrictPageProxy.Create<IAndroidAccountLinkService>(), null!, null!,
                afterRunSettlementService: service);
        }

        public void Dispose() => Coordinator.Dispose();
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

public interface ISettlementResultCheckService : ICharacterAfterRunSettlementService, ICharacterAfterRunSettlementRecoveryService { }
public interface ISettlementResultCheckOverview : ICharacterOverviewPresenter, IOwnerBoundWorkspaceRefreshPresenter { }
