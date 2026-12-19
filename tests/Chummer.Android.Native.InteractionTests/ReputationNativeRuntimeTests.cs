using System.Globalization;
using System.Reflection;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    private static async Task NativeReputationContinuationPersistsAndReturnsAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(() => NativeReputationContinuationPersistsAndReturnsOnUiAsync(contentRoot, ui));
        await ui.RunAsync(() => NativeReputationActionsOnUiAsync(contentRoot, ui));
    }

    private static async Task NativeReputationActionsOnUiAsync(string contentRoot, IssuedPageUiContext ui)
    {
        foreach (bool permitsBurn in new[] { false, true })
        {
            ReputationActionProbe? probe = null;
            await using var runtime = new NativeRewardRuntime(contentRoot, reputation: true,
                reputationDecorator: service => probe = new(service));
            await runtime.LoadRunnerAsync(permitsBurn ? null : """
                <character><name>Reputation without burn</name><gameedition>SR5</gameedition>
                <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings>
                <metatype>Human</metatype><buildmethod>Priority</buildmethod>
                <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                <created>True</created><karma>0</karma><nuyen>1000</nuyen>
                <streetcred>0</streetcred><notoriety>4</notoriety><publicawareness>6</publicawareness>
                <burntstreetcred>0</burntstreetcred><improvements/>
                <contacts/><expenses/><notes>Retain unrelated data</notes></character>
                """);
            var owner = new ReputationActionOwner(runtime.Owner.CurrentOwnerId);
            var model = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: owner);
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var original = store.Get(runtime.Id).Value!;
            bool defer = false;
            Func<Task>? queued = null;
            var view = new Sr5CareerReputationView(model, action =>
            {
                if (!defer) return action();
                queued = action;
                return Task.CompletedTask;
            }, () => Task.CompletedTask);
            Button Button(string id) => ReputationElement<Button>(view, id);
            async Task ClickAsync(string id, bool retained = false)
            {
                await ui.BeginAsyncVoid(() =>
                {
                    if (retained) RewardPropagateClick(Button(id));
                    else ((IButtonController)Button(id)).SendClicked();
                });
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            Require(model.CanEdit && model.Snapshot?.Reputation.CanBurnStreetCred == permitsBurn,
                "SETUP: real Core did not establish the requested burn capability.");
            Require(Button("burn").IsVisible == permitsBurn && Button("burn").IsEnabled == permitsBurn
                    && Button("preview").IsVisible && Button("preview").IsEnabled && !Button("reload").IsVisible,
                "Ordinary editing exposed an irrelevant action or hid a permitted preview/burn.");
            Require(new[] { "history-heading", "history", "resume", "older", "newer", "receipt", "separate-burn" }
                    .All(id => !ReputationElement<View>(view, id).IsVisible),
                "An empty history/result retained its heading, controls or blank label.");
            if (!permitsBurn)
            {
                await ClickAsync("burn", retained: true);
                Require(probe!.Previews == 0 && model.Review is null,
                    "A hidden unavailable Burn still dispatched a Core preview.");
                RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
                continue;
            }

            var cred = ReputationElement<Entry>(view, "street-cred");
            var reason = ReputationElement<Editor>(view, "reason");
            cred.Text = "1";
            reason.Text = "Original reputation intent";
            var draft = model.Draft;
            var operation = model.OperationId;
            view.Refresh();
            Require(!Button("burn").IsVisible && ReputationElement<Label>(view, "separate-burn").IsVisible
                    && model.Draft == draft && cred.Text == "1" && reason.Text == draft.Reason,
                "Rendering lost the draft or omitted the separate-burn explanation.");
            await ClickAsync("burn", retained: true);
            Require(probe!.Previews == 0, "A retained conflicting Burn dispatched a preview.");

            defer = true;
            await ClickAsync("preview");
            Require(queued is not null, "The real Preview control did not enter the action runner.");
            owner.CurrentOwnerId = Guid.NewGuid();
            await queued!();
            defer = false;
            Require(!ReputationElement<View>(view, "inputs").IsVisible && cred.Text == "" && reason.Text == ""
                    && ReputationElement<Label>(view, "facts").Text == ""
                    && !Button("reload").IsVisible && !Button("preview").IsVisible && !Button("burn").IsVisible,
                "A changed selection exposed retained runner facts or editing actions.");
            foreach (string id in new[] { "preview", "burn", "reload", "recover", "retry", "close-superseded", "resume", "done" })
                await ClickAsync(id, retained: true);
            Require(probe.Previews == 0 && model.Draft == draft && model.OperationId == operation,
                "A stale selection dispatched or replaced the original intent.");
            await model.InitializeAsync();
            owner.CurrentOwnerId = runtime.Owner.CurrentOwnerId;
            view.Refresh();
            Require(model.HasCurrentSelection && Button("reload").IsVisible && Button("reload").IsEnabled,
                "The original selection could not recover its cleared observation.");
            await ClickAsync("reload");
            Require(model.CanEdit && model.Draft == draft && !Button("reload").IsVisible,
                "In-scope Reload failed to restore editing without replacing the draft.");

            probe.FailRead = true;
            await model.InitializeAsync();
            view.Refresh();
            Require(model.Status == Sr5CareerReputationPhoneStatus.Unavailable
                    && Button("reload").IsVisible && Button("reload").IsEnabled
                    && !Button("preview").IsVisible && !Button("burn").IsVisible,
                "A failed read hid recovery or exposed editing actions.");
            probe.FailRead = false;
            await ClickAsync("reload");
            Require(model.CanEdit && model.Draft == draft && !Button("reload").IsVisible,
                "Read recovery did not preserve the original editable draft.");

            defer = true;
            await ClickAsync("preview");
            cred.Text = "2";
            await queued!();
            Require(probe.Previews == 0, "A queued Preview acted on a newer draft.");
            cred.Text = "";
            await ClickAsync("burn");
            using var nextLifetime = new CancellationTokenSource();
            view.SetLifetime(nextLifetime.Token);
            await queued!();
            defer = false;
            Require(probe.Previews == 0, "A queued Burn acquired a newer page lifetime.");

            cred.Text = "1";
            probe.FailPreview = true;
            await ClickAsync("preview");
            Require(model.Status == Sr5CareerReputationPhoneStatus.ReviewUnavailable
                    && Button("reload").IsVisible && Button("reload").IsEnabled,
                "An unavailable review hid the scoped reload action.");
            probe.FailPreview = false;
            await ClickAsync("reload");
            await ClickAsync("preview");
            Require(model.CanConfirm && probe.Previews > 0 && !Button("reload").IsVisible,
                "The current real Preview control did not produce the Core review.");
            probe.FailCommit = true;
            await ClickAsync("confirm");
            var command = model.Checkpoint!.Command;
            Require(model.Status == Sr5CareerReputationPhoneStatus.OutcomeUnknown && probe.Commits == 1
                    && new[] { "recover", "retry", "close-superseded" }.All(id => Button(id).IsVisible && Button(id).IsEnabled)
                    && !Button("preview").IsVisible && !Button("burn").IsVisible && !Button("reload").IsVisible,
                "Unknown outcome lost its original recovery actions or exposed fresh editing/reload.");
            var pending = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: owner);
            var pendingView = new Sr5CareerReputationView(pending, action => action(), () => Task.CompletedTask);
            Require(pending.Status == Sr5CareerReputationPhoneStatus.Pending && pending.Checkpoint?.Command == command
                    && new[] { "recover", "retry", "close-superseded" }
                        .All(id => ReputationElement<Button>(pendingView, id) is { IsVisible: true, IsEnabled: true })
                    && !ReputationElement<Button>(pendingView, "reload").IsVisible,
                "Reopened pending intent lost its recovery controls or original operation.");
            await ClickAsync("recover");
            Require(probe.Commits == 1 && probe.Lookups > 0 && model.Checkpoint?.Command == command,
                "Lookup recovery replayed or rebound the pending command.");
            RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
            probe.FailCommit = false;
            await ClickAsync("retry");
            Require(model.CanFinish && model.OperationId == operation && model.Checkpoint?.Command == command
                    && Button("done").IsVisible && !Button("reload").IsVisible,
                "Explicit Retry failed to finish the original operation.");
            var saved = store.Get(runtime.Id).Value!;
            foreach (string id in new[] { "confirm", "retry", "recover", "burn" })
                await ClickAsync(id, retained: true);
            Require(probe.Commits == 2 && saved.SavedRevision == original.SavedRevision + 1
                    && saved.Document.AuxiliaryState.CharacterCareerReputationReceipts?.Count == 1,
                "Retained terminal clicks repeated a reputation mutation.");
            var historyModel = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: owner);
            Func<Task>? resume = null;
            var historyView = new Sr5CareerReputationView(historyModel, action =>
            { resume = action; return Task.CompletedTask; }, () => Task.CompletedTask);
            var history = ReputationElement<Picker>(historyView, "history");
            var historyOperation = historyModel.OperationId;
            Require(ReputationElement<Label>(historyView, "history-heading").IsVisible && history.Items.Count == 1,
                "Nonempty history lost its heading or actual saved receipt.");
            history.SelectedIndex = 0;
            await ui.BeginAsyncVoid(() => ((IButtonController)ReputationElement<Button>(historyView, "resume")).SendClicked());
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(resume is not null, "The actual history control did not queue its selected receipt.");
            owner.CurrentOwnerId = Guid.NewGuid();
            await resume!();
            Require(history.SelectedIndex == -1 && history.ItemsSource is null
                    && !ReputationElement<Label>(historyView, "history-heading").IsVisible
                    && !history.IsVisible && !ReputationElement<Button>(historyView, "resume").IsVisible
                    && historyModel.OperationId == historyOperation && probe.Commits == 2,
                "A queued history click exposed or resumed a different selection's receipt.");
            RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
        }
        Console.WriteLine("PASS actual reputation control visibility, scoped reload, stale delivery and original-operation recovery");
    }

    private sealed class ReputationActionOwner(Guid ownerId) : ISr5CareerCheckpointOwnerAuthority
    {
        public Guid CurrentOwnerId { get; set; } = ownerId;
    }

    private sealed class ReputationActionProbe(ICharacterCareerReputationService inner) : ICharacterCareerReputationService
    {
        public bool FailRead, FailPreview, FailCommit;
        public int Previews, Commits, Lookups;
        public CharacterCareerReputationReadResult Read(CharacterWorkspaceId id)
            => FailRead ? throw new IOException("Controlled reputation read failure") : inner.Read(id);
        public CharacterCareerReputationPreviewResult Preview(CharacterCareerReputationRequest request)
        {
            Interlocked.Increment(ref Previews);
            return FailPreview ? throw new IOException("Controlled reputation preview failure") : inner.Preview(request);
        }
        public CharacterCareerReputationResult Commit(CharacterCareerReputationCommand command, CancellationToken token = default)
        {
            Interlocked.Increment(ref Commits);
            return FailCommit ? throw new IOException("Controlled reputation commit interruption") : inner.Commit(command, token);
        }
        public CharacterCareerReputationResult Lookup(CharacterWorkspaceId id, Guid operation, string digest)
        { Interlocked.Increment(ref Lookups); return inner.Lookup(id, operation, digest); }
    }

    private static async Task NativeReputationContinuationPersistsAndReturnsOnUiAsync(
        string contentRoot, IssuedPageUiContext ui)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot, reputation: true);
        await runtime.LoadRunnerAsync();
        Require(runtime.Coordinator.SupportsCareerReputationEntry, "Actual Core/DI reputation capability was not composed.");
        var reward = await runtime.PrepareRewardAsync();
        var page = new Sr5AfterRunRewardWizardPage(runtime.Coordinator, reward);
        var navigation = new NavigationPage(page);
        var rewardView = RewardPageView(page);
        var reputationButton = RewardElement<Button>(rewardView, "sr5-reward-reputation");
        Require(!reputationButton.IsVisible && !reputationButton.IsEnabled,
            "Unconfirmed rewards exposed an authorized consequence entry.");
        await ExpectConsequencesRejectedAsync(() => page.OpenReputationAsync(default));
        await reward.ConfirmAsync();
        await ShowSavedRewardOptionsAsync(page, ui);
        Require(reward.CanContinue && reputationButton.IsVisible && reputationButton.IsEnabled,
            "Saved rewards did not expose ordinary local reputation review.");
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var rewarded = store.Get(runtime.Id).Value!;
        using (var canceled = new CancellationTokenSource())
        {
            canceled.Cancel();
            await ExpectConsequencesRejectedAsync(() => page.OpenReputationAsync(canceled.Token), canceled: true);
            Require(navigation.Navigation.NavigationStack.Count == 1, "Canceled entry navigated.");
        }
        await ui.BeginAsyncVoid(() => ((IButtonController)reputationButton).SendClicked());
        await ui.DrainDispatchedAsyncVoidAsync();
        IssuedPageLifecycle(page, "OnDisappearing");
        Require(navigation.CurrentPage is Sr5CareerReputationWizardPage, "Reputation entry used the generic XML editor.");
        var reputationPage = (Sr5CareerReputationWizardPage)navigation.CurrentPage;
        var model = ReputationField<Sr5CareerReputationPhoneModel>(reputationPage, "_model");
        var view = ReputationField<Sr5CareerReputationView>(reputationPage, "_view");
        var inputs = ReputationElement<VerticalStackLayout>(view, "inputs");
        Require(!ReputationButton(reputationPage, "preview").IsEnabled, "Unattached page enabled actions.");
        using var lifetime = InstallManagedReputationLifetime(reputationPage);
        await InvokeTokenPageActionAsync(reputationPage, "PrepareForAppearanceRefreshAsync", lifetime.Token);
        var coreRead = runtime.ReputationService.Read(runtime.Id);
        Require(model.CanEdit && ReputationButton(reputationPage, "preview").IsEnabled,
            $"Actual saved runner reputation projection unavailable: {model.Status}; {coreRead.Outcome}: {coreRead.Error}");
        Require(inputs.IsVisible, "Fresh reputation entry hid its input form.");
        var cred = ReputationElement<Entry>(view, "street-cred");
        var notoriety = ReputationElement<Entry>(view, "notoriety");
        cred.Text = "1";
        notoriety.Text = "-1";
        ReputationElement<Editor>(view, "reason").Text = "Local after-run reputation decision";
        Require(model.Draft.StreetCred == "1" && model.Draft.Notoriety == "-1" && model.Draft.PublicAwareness == "",
            "Native controls changed signed input intent or made an empty field a zero.");
        await model.PreviewAsync(culture: CultureInfo.InvariantCulture);
        view.Refresh();
        Require(model.CanConfirm && ReputationButton(reputationPage, "confirm").IsEnabled,
            "Actual Core preview did not become reviewable: " + model.Status);
        RequireSameRewardDocument(rewarded, store.Get(runtime.Id).Value!);
        await model.ConfirmAsync(); // Explicit managed decision, not a native Android click/alert proof.
        view.Refresh();
        Require(model.CanFinish && model.Status == Sr5CareerReputationPhoneStatus.Recorded,
            "Reputation commit failed to reload actual presenter/shell: " + model.Status);
        Require(!inputs.IsVisible && ReputationButton(reputationPage, "done").IsVisible
            && ReputationButton(reputationPage, "done").IsEnabled,
            "Saved reputation did not replace its disabled form with the finish action.");
        var saved = store.Get(runtime.Id).Value!;
        var xml = XDocument.Parse(saved.Document.Content).Root!;
        Require(saved.ContentRevision == rewarded.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision
                && runtime.Coordinator.State.SavedRevision == saved.SavedRevision
                && runtime.Shell.State.ActiveWorkspaceId == runtime.Id,
            "The native presenter did not adopt the exact reputation save.");
        Require(xml.Element("streetcred")?.Value == "11" && xml.Element("notoriety")?.Value == "3"
                && xml.Element("publicawareness")?.Value == "6" && xml.Element("karma")?.Value == "38"
                && xml.Element("nuyen")?.Value == "13500" && xml.Element("notes")?.Value == "Retain unrelated data"
                && saved.Document.AuxiliaryState.CharacterAfterRunRewardReceipts?.Count == 1
                && saved.Document.AuxiliaryState.CharacterCareerReputationReceipts?.Count == 1
                && (saved.Document.AuxiliaryState.CharacterAfterRunSettlementReceipts?.Count ?? 0) == 0,
            "Local reputation changed unrelated values, duplicated rewards or invented GM settlement.");
        await model.ConfirmAsync();
        RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
        var reopened = await runtime.Coordinator.PrepareCareerReputationEntryAsync();
        Require(reopened.History.Count == 1 && reopened.CanEdit && !reopened.CanFinish,
            "Reconstructed entry lost history or auto-resumed a write.");
        var reopenedView = new Sr5CareerReputationView(reopened, action => action(), () => Task.CompletedTask);
        var historyPicker = ReputationElement<Picker>(reopenedView, "history");
        var resume = ReputationElement<Button>(reopenedView, "resume");
        string expectedHistoryRow = string.Format(CultureInfo.CurrentCulture,
            PhoneStrings.Get("ReputationWizardHistoryRow", "HistoryRow"), saved.SavedRevision,
            PhoneStrings.Get("ReputationWizardRecorded", "Recorded"), model.Checkpoint!.Command.Request.Reason);
        Require(ReputationElement<Label>(reopenedView, "history-heading").IsVisible
                && historyPicker.IsVisible && historyPicker.IsEnabled && historyPicker.Items.Count == 1
                && historyPicker.Items[0] == expectedHistoryRow,
            "Reentered reputation picker did not show the actual committed character save.");
        Require(historyPicker.SelectedIndex == -1 && !resume.IsEnabled,
            "Reentered reputation history selected or resumed an operation automatically.");
        historyPicker.SelectedIndex = 0;
        Require(historyPicker.SelectedIndex == 0 && resume.IsEnabled,
            "Selecting the saved reputation receipt did not enable explicit history resume.");
        await ui.BeginAsyncVoid(() => ((IButtonController)resume).SendClicked());
        await ui.DrainDispatchedAsyncVoidAsync();
        Require(reopened.CanFinish && reopened.Checkpoint?.CommandDigest == model.Checkpoint?.CommandDigest,
            "Explicit receipt history resume did not preserve the original operation.");
        Require(reopened.OperationId == model.OperationId
                && reopened.Checkpoint?.Receipt?.CommittedWorkspaceRevision == saved.SavedRevision
                && historyPicker.Items.Count == 1 && historyPicker.Items[0] == expectedHistoryRow,
            "Picker resume changed the operation or disagreed with its committed character save.");
        RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
        Require(!reward.CanContinue, "Child save left the old reward handoff current.");
        await navigation.PopAsync();
        await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
        await ui.DrainDispatchedAsyncVoidAsync();
        Require(reward.CanContinue && reward.Handoff?.Runner.SavedRevision == saved.SavedRevision,
            "Returning from a saved child left After Run stranded on a stale handoff.");
        RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
        IssuedPageLifecycle(page, "OnDisappearing");
        Console.WriteLine("PASS saved reward → local reputation controls/preview/confirmed file save/history → fresh After Run return");
    }

    private static async Task NativeReputationEntryLifecycleFencesAsync(string contentRoot)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot, reputation: true);
        await runtime.LoadRunnerAsync();
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var original = store.Get(runtime.Id).Value!;
        var model = await runtime.Coordinator.PrepareCareerReputationEntryAsync();
        int checks = 0;
        var changed = new Sr5CareerReputationWizardPage(runtime.Coordinator, model, () => ++checks == 1);
        using var changedLifetime = InstallManagedReputationLifetime(changed);
        await ExpectConsequencesRejectedAsync(() => InvokeTokenPageActionAsync(changed,
            "PrepareForAppearanceRefreshAsync", changedLifetime.Token));
        Require(checks == 2 && !ReputationButton(changed, "preview").IsEnabled,
            "An expired contextual handoff enabled the destination after observation.");
        var replaced = new Sr5CareerReputationWizardPage(runtime.Coordinator,
            await runtime.Coordinator.PrepareCareerReputationEntryAsync());
        using (var missingLifetime = new CancellationTokenSource())
        {
            await ExpectConsequencesRejectedAsync(() => InvokeTokenPageActionAsync(replaced,
                "PrepareForAppearanceRefreshAsync", missingLifetime.Token), canceled: true);
        }
        Require(!ReputationButton(replaced, "preview").IsEnabled, "Missing appearance was treated as attached.");
        using var activeLifetime = InstallManagedReputationLifetime(replaced);
        await InvokeTokenPageActionAsync(replaced, "PrepareForAppearanceRefreshAsync", activeLifetime.Token);
        Require(ReputationButton(replaced, "preview").IsEnabled, "Current appearance did not enable read-only review.");
        typeof(Sr5CareerReputationWizardPage).GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(replaced, null);
        Require(!ReputationButton(replaced, "preview").IsEnabled && activeLifetime.IsCancellationRequested,
            "Departure retained action authority.");
        var detachedModel = ReputationField<Sr5CareerReputationPhoneModel>(replaced, "_model");
        var beforeDraft = detachedModel.Draft;
        var detachedView = ReputationField<Sr5CareerReputationView>(replaced, "_view");
        ReputationElement<Entry>(detachedView, "street-cred").Text = "9";
        Require(detachedModel.Draft == beforeDraft, "A late detached editor callback changed retained intent.");
        using var nextLifetime = InstallManagedReputationLifetime(replaced);
        await InvokeTokenPageActionAsync(replaced, "PrepareForAppearanceRefreshAsync", nextLifetime.Token);
        Require(ReputationButton(replaced, "preview").IsEnabled, "Returning page could not reacquire its same runner.");
        RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
        Console.WriteLine("PASS actual reputation destination context checks, unattached/departed/reappearing lifecycle segments");
    }

    private static T ReputationField<T>(Sr5CareerReputationWizardPage page, string name)
        => (T)typeof(Sr5CareerReputationWizardPage).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;

    private static async Task NativeReputationRefreshInterruptionRecoversAsync(string contentRoot, bool cancel)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot, reputation: true);
        await runtime.LoadRunnerAsync();
        var model = await runtime.Coordinator.PrepareCareerReputationEntryAsync();
        Require(model.UpdateDraft(new("1", "", "", "Interrupted native reputation refresh")), "Initial draft unavailable.");
        await model.PreviewAsync(culture: CultureInfo.InvariantCulture);
        Require(model.CanConfirm, "Exact Core reputation preview unavailable.");
        using var cancellation = new CancellationTokenSource();
        int interruptions = 0;
        EventHandler observer = (_, _) =>
        {
            if (cancel && runtime.Presenter.State.IsBusy && interruptions == 0)
            {
                interruptions++;
                cancellation.Cancel();
            }
        };
        runtime.Presenter.StateChanged += observer;
        runtime.Settings.FailSelectedWorkspaceWrite = !cancel;
        try { await model.ConfirmAsync(cancellation.Token); }
        finally
        {
            runtime.Presenter.StateChanged -= observer;
            runtime.Settings.FailSelectedWorkspaceWrite = false;
        }
        Require(cancel ? interruptions == 1 : runtime.Settings.RejectedWrites == 1,
            "The configured fault did not reach actual native reload.");
        Require(model.Status == Sr5CareerReputationPhoneStatus.RefreshRequired && !model.CanFinish
                && model.CanRecover && !model.CanRetry && !model.CanConfirm
                && model.Checkpoint?.Phase == Sr5CareerReputationPhase.Applied,
            "Interrupted refresh lost an already committed reputation outcome: " + model.Status);
        var recoveryView = new Sr5CareerReputationView(model, action => action(), () => Task.CompletedTask);
        Require(ReputationElement<Button>(recoveryView, "recover") is { IsVisible: true, IsEnabled: true }
                && new[] { "reload", "retry", "close-superseded", "done", "preview", "burn" }
                    .All(id => !ReputationElement<Button>(recoveryView, id).IsVisible),
            "Interrupted saved-result refresh lost lookup recovery or exposed an irrelevant action.");
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var committed = store.Get(runtime.Id).Value!;
        Require(committed.SavedRevision == 2 && committed.ContentRevision == 2
                && committed.Document.AuxiliaryState.CharacterCareerReputationReceipts?.Count == 1,
            "Reputation was not durably saved before interrupted reload.");
        Guid operation = model.OperationId;
        string digest = model.Checkpoint!.CommandDigest;
        await model.RecoverAsync();
        recoveryView.Refresh();
        Require(model.CanFinish && model.Status == Sr5CareerReputationPhoneStatus.Recorded
                && model.OperationId == operation && model.Checkpoint?.CommandDigest == digest
                && runtime.Presenter.State.SavedRevision == 2 && runtime.Presenter.State.Error is null
                && runtime.Shell.State.ActiveWorkspaceId == runtime.Id
                && ReputationElement<Button>(recoveryView, "done") is { IsVisible: true, IsEnabled: true }
                && !ReputationElement<Button>(recoveryView, "recover").IsVisible,
            "Lookup plus actual native reload did not recover exactly the original reputation save: " + model.Status);
        RequireSameRewardDocument(committed, store.Get(runtime.Id).Value!);
        Console.WriteLine($"PASS actual reputation save/refresh {(cancel ? "cancellation" : "preference failure")} and lookup-only recovery");
    }

    private static Button ReputationButton(Sr5CareerReputationWizardPage page, string id)
        => ReputationElement<Button>(ReputationField<Sr5CareerReputationView>(page, "_view"), id);

    private static T ReputationElement<T>(Element root, string id) where T : View
        => LogicalElements(root).OfType<T>().Single(control => control.AutomationId == "sr5-reputation-" + id);

    private static IEnumerable<Element> LogicalElements(Element root)
    {
        yield return root;
        if (root is IElementController element)
            foreach (var child in element.LogicalChildren)
                foreach (var nested in LogicalElements(child)) yield return nested;
    }

    private static async Task NativeReputationOverlappingAppearancesAsync(string contentRoot)
    {
        BlockingNativeReputationRead? gate = null;
        await using var runtime = new NativeRewardRuntime(contentRoot, reputation: true,
            reputationDecorator: service => gate = new(service));
        await runtime.LoadRunnerAsync();
        var model = runtime.Coordinator.CreateCareerReputationModel();
        var page = new Sr5CareerReputationWizardPage(runtime.Coordinator, model);
        using var firstLifetime = InstallManagedReputationLifetime(page);
        Task first = InvokeTokenPageActionAsync(page, "PrepareForAppearanceRefreshAsync", firstLifetime.Token);
        Task? second = null;
        try
        {
            await gate!.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            typeof(Sr5CareerReputationWizardPage).GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(page, null);
            using var secondLifetime = InstallManagedReputationLifetime(page);
            second = InvokeTokenPageActionAsync(page, "PrepareForAppearanceRefreshAsync", secondLifetime.Token);
            Require(!second.IsCompleted && !ReputationButton(page, "preview").IsEnabled,
                "New appearance completed while an older canceled observation still owned the model.");
            gate.Release.Set();
            await ExpectConsequencesRejectedAsync(() => first, canceled: true);
            await second;
            Require(!model.IsBusy && model.CanEdit && ReputationButton(page, "preview").IsEnabled,
                "Rapid leave/return stranded the actual native page on a stale busy render.");
            Require(gate.Reads == 2, "The new appearance reused the prior canceled source observation.");
            var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
            Require(saved.ContentRevision == 1 && saved.SavedRevision == 1
                    && (saved.Document.AuxiliaryState.CharacterCareerReputationReceipts?.Count ?? 0) == 0,
                "Appearance recovery wrote the character.");
        }
        finally
        {
            gate?.Release.Set();
            try { await first; } catch (OperationCanceledException) { }
            if (second is not null) try { await second; } catch (OperationCanceledException) { }
            gate?.Release.Dispose();
        }
        Console.WriteLine("PASS overlapping native reputation appearances drain old read and freshly enable the returning page");
    }

    private sealed class BlockingNativeReputationRead(ICharacterCareerReputationService inner) : ICharacterCareerReputationService
    {
        public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ManualResetEventSlim Release = new(false);
        public int Reads;
        public CharacterCareerReputationReadResult Read(CharacterWorkspaceId id)
        {
            if (Interlocked.Increment(ref Reads) == 1)
            {
                Entered.SetResult();
                if (!Release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException("Controlled read gate was not released.");
            }
            return inner.Read(id);
        }
        public CharacterCareerReputationPreviewResult Preview(CharacterCareerReputationRequest request) => inner.Preview(request);
        public CharacterCareerReputationResult Commit(CharacterCareerReputationCommand command, CancellationToken token = default)
            => inner.Commit(command, token);
        public CharacterCareerReputationResult Lookup(CharacterWorkspaceId id, Guid operation, string digest)
            => inner.Lookup(id, operation, digest);
    }

    // Exercise actual page preparation/departure with a controlled managed
    // appearance lifetime. This is not handler attachment or OS lifecycle proof.
    private static CancellationTokenSource InstallManagedReputationLifetime(Sr5CareerReputationWizardPage page)
    {
        var lifetime = new CancellationTokenSource();
        typeof(Sr5CareerReputationWizardPage).GetField("_lifetime", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(page, lifetime);
        return lifetime;
    }
}
