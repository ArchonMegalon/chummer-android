using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Presentation.Overview;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunSr5KnowledgeRecoveryPageAsync()
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (var phase in new[] { Sr5CareerCheckpointPhase.Applying, Sr5CareerCheckpointPhase.Applied })
            foreach (string category in new[] { "Academic", "Interest", "Professional", "Street", "Language" })
            foreach (bool sourceBacked in new[] { false, true })
                await KnowledgeRecoveryKeepsOriginalAsync(ui, phase, category, sourceBacked);
            foreach (var phase in new[] { Sr5CareerCheckpointPhase.Applying, Sr5CareerCheckpointPhase.Applied })
                await KnowledgeRecoveryKeepsOriginalAsync(ui, phase, "Language", false, noFreshChoices: true);
            foreach (string change in new[] { "owner", "runner", "revision", "departed", "returned", "covered", "checkpoint", "reload" })
            foreach (var phase in new[] { Sr5CareerCheckpointPhase.Applying, Sr5CareerCheckpointPhase.Applied })
                await KnowledgeRecoveryRejectsLateResultAsync(phase, change);
            await KnowledgeRecoveryReturnsWithPendingLookupAsync(ui);
            await KnowledgeRecoveryBlocksLoadingAsync(ui);
            await KnowledgeRecoveryBlocksBadJournalAsync(ui);
            await KnowledgeRecoveryReviewedActionsAsync();
            await KnowledgeRetainedCancelAsync(ui);
            await KnowledgeReviewModalDismissalAsync(ui);
            await KnowledgeRetainedChooserCancelAsync(ui);
            await KnowledgeRetainedConfirmAsync(ui);
            await KnowledgeRetainedReceiptContinueAsync(ui);
            await KnowledgeRecoveryNotAppliedAsync();
            foreach (string category in new[] { "Academic", "Language" })
            foreach (bool empty in new[] { false, true })
                await KnowledgeSupersededReviewDiscardAsync(ui, category, empty);
            await KnowledgeSupersededDiscardGuardsAsync();
            await KnowledgeSupersededDiscardConfirmationAsync();
            foreach (string culture in new[] { "en-GB", "de-AT", "es-MX" })
            foreach (string key in new[] { "Check saved result", "Checking saved actions…", "Checking saved advancement…",
                "Reviewed {0} {1} → {2}\nCost {3} Karma · Expected balance {4} Karma",
                "The runner changed since this Knowledge/Language review. Discard it to choose again." })
                Require(!string.IsNullOrWhiteSpace(Sr5CareerFlowStrings.Text(key, CultureInfo.GetCultureInfo(culture)))
                    && (culture == "en-GB" || Sr5CareerFlowStrings.Text(key, CultureInfo.GetCultureInfo(culture)) != key),
                    $"Missing recovery localization: {culture}/{key}");
            Console.WriteLine("PASS SR5 Knowledge/Language recovery page, original review, stale results and no replay");
        });
    }

    private static async Task KnowledgeRecoveryKeepsOriginalAsync(IssuedPageUiContext ui,
        Sr5CareerCheckpointPhase phase, string category, bool sourceBacked, bool noFreshChoices = false)
    {
        using var f = new KnowledgeRecoveryFixture(phase, category, sourceBacked, noFreshChoices: noFreshChoices);
        f.RequireNoNewChoice(); // Construction must not flash the new quote before the journal loads.
        await f.LoadAsync();
        f.RequireOriginal();
        string journal = f.Journal.Payload;
        await f.TryNamedAndReviewAsync(ui);
        Require(f.Journal.Payload == journal && f.Presenter.Dispatches == 0, "A pending recovery created a named review.");
        await f.CallAsync("ResolveCheckpointAsync"); // Unavailable projection: keep the original lock.
        Require(f.Journal.Payload == journal && f.Presenter.Lookups == 1 && f.Resolve.IsEnabled,
            "An uncertain check changed the journal or stranded read-only recovery.");
        f.RequireOriginal();
        f.Presenter.Load = () => Task.FromResult<CareerKnowledgeSkillAdvanceEditorState?>(f.SavedEditor);
        await f.CallAsync("ResolveCheckpointAsync");
        Require(f.Navigation.NavigationStack.Last() is Sr5CareerKnowledgeSkillReceiptPage,
            "Verified recovery did not open the original receipt.");
        Require(f.Store.TryRead(out var saved, out _) && saved.Phase == Sr5CareerCheckpointPhase.Applied
            && saved.MatchesActionDraft(f.Draft) && f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 2,
            "Recovery replayed advancement, changed its identity or acknowledged its receipt automatically.");
        string resolvedJournal = f.Journal.Payload;
        var receipt = f.SavedEditor.RecoverableReceipts.Single();
        Require(receipt.TransactionId == f.Draft.Plan.ExpenseId, "Recovery displayed a different transaction.");
        RequireCareerDetailsModes(() => new Sr5CareerKnowledgeSkillReceiptPage(f.Coordinator,
                receipt, saved, f.Store, f.Authority),
            "sr5-career-knowledge-skill-receipt-details", "sr5-career-knowledge-skill-receipt-acknowledge",
            receipt.TransactionId.ToString("D"));
        Require(f.Journal.Payload == resolvedJournal && f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 2,
            "Receipt disclosure changed the saved action or replayed recovery.");
        if (phase == Sr5CareerCheckpointPhase.Applied)
            Require(f.Journal.Payload == journal, "Read-only receipt lookup rewrote an Applied journal.");
    }

    private static async Task KnowledgeRecoveryRejectsLateResultAsync(Sr5CareerCheckpointPhase phase, string change)
    {
        using var f = new KnowledgeRecoveryFixture(phase);
        await f.LoadAsync();
        var response = new TaskCompletionSource<CareerKnowledgeSkillAdvanceEditorState?>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Presenter.Load = () => response.Task;
        Task pending = f.CallAsync("ResolveCheckpointAsync");
        Require(f.Presenter.Lookups == 1 && !f.Resolve.IsEnabled, "Recovery did not disable overlapping checks.");
        await f.CallAsync("ResolveCheckpointAsync");
        Require(f.Presenter.Lookups == 1, "A second callback started overlapping lookup.");
        if (change == "checkpoint")
            f.Journal.Payload = JsonSerializer.Serialize(f.Checkpoint with { Version = f.Checkpoint.Version + 1 });
        else if (change == "reload")
            await f.LoadAsync();
        else
            f.Change(change);
        string journal = f.Journal.Payload;
        response.SetResult(f.SavedEditor);
        await pending;
        Require(!f.Navigation.NavigationStack.OfType<Sr5CareerKnowledgeSkillReceiptPage>().Any()
            && f.Journal.Payload == journal && f.Presenter.Dispatches == 0,
            $"Late {phase}/{change} lookup changed the journal or displayed a stale receipt.");
        f.Refresh();
        f.RequireNoNewChoice();
        if (change is "owner" or "runner" or "revision")
            Require(!f.Element<Label>("pending").IsVisible && !f.Resolve.IsEnabled,
                "A changed owner or runner retained another context's summary or check action.");
    }

    private static async Task KnowledgeRecoveryReturnsWithPendingLookupAsync(IssuedPageUiContext ui)
    {
        foreach (var phase in new[] { Sr5CareerCheckpointPhase.Applying, Sr5CareerCheckpointPhase.Applied })
        foreach (bool reselect in new[] { false, true })
        foreach (bool failure in new[] { false, true })
        {
            using var f = new KnowledgeRecoveryFixture(phase);
            await f.LoadAsync();
            var originalPage = f.Page;
            var response = new TaskCompletionSource<CareerKnowledgeSkillAdvanceEditorState?>(TaskCreationOptions.RunContinuationsAsynchronously);
            f.Presenter.Load = () => response.Task;
            Task pending = f.CallAsync("ResolveCheckpointAsync");
            Require(f.Presenter.Lookups == 1 && !f.Resolve.IsEnabled, "The pending lookup did not disable overlapping checks.");
            if (reselect)
            {
                ReselectCareerRunner(f.Coordinator);
                f.Reopen();
            }
            else f.Change("returned");
            await f.LoadAsync();
            f.RequireNoNewChoice();
            Require(f.Resolve.IsVisible && f.Resolve.IsEnabled == reselect,
                "Re-entry lost the retained checkpoint or inherited another page's pending lookup.");
            string journal = f.Journal.Payload;
            string character = f.CharacterState;
            if (failure) response.SetException(new IOException("Synthetic interrupted lookup"));
            else response.SetResult(f.SavedEditor);
            await pending;
            // Do not manually refresh: releasing the old lookup must render the
            // returned chooser without admitting its stale result or retrying it.
            f.RequireOriginal();
            Require(f.Journal.Payload == journal && f.CharacterState == character
                && f.Navigation.Stack.Count == 1 && f.Presenter.Lookups == 1 && f.Presenter.Dispatches == 0,
                "A late lookup changed the retained checkpoint, navigated or replayed recovery.");
            if (reselect)
            {
                // Exercise the obsolete callback even if MAUI suppresses its disabled button.
                await ((Task)typeof(Sr5CareerKnowledgeSkillWizardPage)
                    .GetMethod("ResolveCheckpointAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(originalPage, null)!).WaitAsync(TimeSpan.FromSeconds(10));
                Require(f.Presenter.Lookups == 1 && f.Journal.Payload == journal
                    && f.CharacterState == character && f.Navigation.Stack.Count == 1,
                    "An obsolete chooser acted on the new runner selection.");
                f.RequireOriginal();
            }
            f.Presenter.Load = () => Task.FromResult<CareerKnowledgeSkillAdvanceEditorState?>(null);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)f.Resolve).SendClicked()));
            f.RequireOriginal();
            Require(f.Presenter.Lookups == 2 && f.Presenter.Dispatches == 0
                && f.Journal.Payload == journal && f.CharacterState == character && f.Navigation.Stack.Count == 1,
                "The returned chooser could not perform one explicit read-only retry without changing the saved action.");
        }
    }

    private static async Task KnowledgeRecoveryBlocksLoadingAsync(IssuedPageUiContext ui)
    {
        foreach (string change in new[] { "none", "owner", "runner", "revision", "returned" })
        {
            using var f = new KnowledgeRecoveryFixture(Sr5CareerCheckpointPhase.Applying);
            using var release = new ManualResetEventSlim();
            var read = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            f.Journal.OnRead = () =>
            {
                read.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Test journal was not released.");
            };
            Task loading = f.LoadAsync();
            try
            {
                await read.Task.WaitAsync(TimeSpan.FromSeconds(10));
                f.RequireNoNewChoice();
                await f.TryNamedAndReviewAsync(ui);
                if (change != "none") f.Change(change);
            }
            finally { f.Journal.OnRead = null; release.Set(); }
            await loading;
            f.RequireNoNewChoice();
            if (change == "none") f.RequireOriginal();
            else Require(!f.Element<Label>("pending").IsVisible && !f.Resolve.IsEnabled,
                $"Late {change} journal load disclosed a saved review.");
            Require(f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0, "Loading dispatched an operation.");
        }
    }

    private static async Task KnowledgeRecoveryBlocksBadJournalAsync(IssuedPageUiContext ui)
    {
        foreach (string failure in new[] { "malformed", "unreadable", "foreign" })
        {
            using var f = new KnowledgeRecoveryFixture(Sr5CareerCheckpointPhase.Reviewed);
            if (failure == "malformed") f.Journal.Payload = "{invalid";
            if (failure == "unreadable") f.Journal.OnRead = () => throw new IOException("Synthetic unreadable journal");
            if (failure == "foreign")
            {
                var foreign = Sr5CareerKnowledgeSkillCheckpoint.FromDraft(f.Draft with { OwnerId = Guid.NewGuid() });
                f.Journal.Payload = JsonSerializer.Serialize(foreign);
            }
            string journal = f.Journal.Payload;
            await f.LoadAsync();
            await f.TryNamedAndReviewAsync(ui);
            f.RequireNoNewChoice();
            Require(f.Journal.Payload == journal && !f.Element<Label>("pending").IsVisible && !f.Resolve.IsEnabled,
                $"An {failure} journal was treated as an empty journal.");
        }
    }

    private static async Task KnowledgeRecoveryReviewedActionsAsync()
    {
        foreach (string category in new[] { "Academic", "Language" })
        {
            using var f = new KnowledgeRecoveryFixture(Sr5CareerCheckpointPhase.Reviewed, category, sourceBacked: false);
            await f.LoadAsync();
            Require(f.Element<Button>("resume").IsEnabled && f.Element<Button>("abandon-reviewed").IsEnabled,
                "Owned custom/language review cannot resume or abandon.");
            string journal = f.Journal.Payload;
            await f.CallAsync("ResumeReviewAsync");
            Require(f.Navigation.NavigationStack.Last() is Sr5CareerKnowledgeSkillReviewPage && f.Journal.Payload == journal,
                "Resume replaced the original review or failed to navigate.");
            RequireCareerDetailsModes(() => new Sr5CareerKnowledgeSkillReviewPage(f.Coordinator,
                    f.Draft, f.Checkpoint, new(f.Presenter, f.Authority), f.Store, f.Authority),
                "sr5-career-knowledge-skill-review-details", "sr5-career-knowledge-skill-apply",
                f.Draft.Plan.ExpenseId.ToString("D"));
            Require(f.Journal.Payload == journal && f.Presenter.Dispatches == 0,
                "Review disclosure changed the saved action or dispatched advancement.");
            f.Navigation.Stack.RemoveAt(f.Navigation.Stack.Count - 1);
            var window = new Window(f.Page);
            // Attaching the window installs its own navigation proxy.
            // Keep the fixture stack in place for the next review.
            ((NavigationProxy)f.Page.Navigation).Inner = f.Navigation;
            using var alerts = new IssuedPageAlerts(f.Page, window, confirm: args => args.SetResult(true));
            await alerts.PreflightAsync();
            await f.CallAsync("AbandonReviewedAsync");
            Require(string.IsNullOrWhiteSpace(f.Journal.Payload) && f.Element<VerticalStackLayout>("selection").IsVisible
                && f.Element<Button>("review").IsEnabled && f.Presenter.Dispatches == 0,
                "Abandon did not restore fresh choices without advancing the runner.");
            await f.CallAsync("OpenReviewAsync");
            Require(f.Navigation.NavigationStack.Last() is Sr5CareerKnowledgeSkillReviewPage
                && f.Store.TryRead(out var newReview, out _) && newReview.Phase == Sr5CareerCheckpointPhase.Reviewed
                && newReview.Draft.Plan.ExpenseId != f.Draft.Plan.ExpenseId && f.Presenter.Dispatches == 0,
                "The cleared journal did not permit a new, distinct review without applying it.");
        }
    }

    private static async Task KnowledgeRetainedCancelAsync(IssuedPageUiContext ui)
    {
        foreach (string category in new[] { "Academic", "Language" })
        foreach (bool sourceBacked in new[] { false, true })
        foreach (string change in new[] { "departed", "covered", "modal", "owner", "runner", "revision", "account", "reselect" })
        {
            using var f = new KnowledgeRecoveryFixture(Sr5CareerCheckpointPhase.Reviewed, category, sourceBacked);
            await f.LoadAsync();
            await f.CallAsync("ResumeReviewAsync");
            var review = (Sr5CareerKnowledgeSkillReviewPage)f.Navigation.NavigationStack.Last();
            f.ConnectCancelNavigation(review);
            f.Depart();
            f.Admit(review);
            var cancel = IssuedElements(review).OfType<Button>()
                .Single(button => button.AutomationId == "sr5-career-knowledge-skill-review-cancel");
            Require(cancel.IsVisible && cancel.IsEnabled, "The visible knowledge Cancel was not admitted.");
            string journal = f.Journal.Payload;
            int reads = 0, removals = 0;
            f.Journal.OnRead = () => reads++;
            f.Journal.BeforeRemove = () => removals++;
            switch (change)
            {
                case "departed": f.Depart(review); break;
                case "modal": f.CoverWithModal(review); break;
                case "reselect": ReselectCareerRunner(f.Coordinator); break;
                default: f.Change(change); break;
            }
            string character = f.CharacterState;
            var stack = f.Navigation.Stack.ToArray();
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)cancel).SendClicked()));
            Require(reads == 0 && removals == 0 && f.Journal.Payload == journal
                && f.CharacterState == character && f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0
                && f.Navigation.Stack.SequenceEqual(stack)
                && (int)typeof(Sr5CareerKnowledgeSkillReviewPage)
                    .GetField("_attempted", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(review)! == 0,
                $"Retained {category}/{sourceBacked}/{change} Cancel accessed storage, changed the action or runner, or navigated.");
            f.Journal.OnRead = null;
            f.Journal.BeforeRemove = null;
            if (change is not ("departed" or "covered" or "modal"))
            {
                f.Depart(review);
                continue;
            }

            if (change == "covered") f.Navigation.Stack.RemoveAt(f.Navigation.Stack.Count - 1);
            f.Depart(review);
            f.Navigation.Stack.RemoveAt(f.Navigation.Stack.Count - 1);
            f.Admit();
            await f.LoadAsync();
            Require(f.Element<Button>("resume").IsEnabled && f.Journal.Payload == journal,
                "A hidden Cancel stranded the original review instead of retaining Resume.");
            await f.CallAsync("ResumeReviewAsync");
            var resumed = (Sr5CareerKnowledgeSkillReviewPage)f.Navigation.Stack.Last();
            var resumedDraft = (Sr5CareerKnowledgeSkillDraft)typeof(Sr5CareerKnowledgeSkillReviewPage)
                .GetField("_draft", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(resumed)!;
            Require(f.Store.TryRead(out var saved, out _) && saved.MatchesActionDraft(f.Draft)
                && saved.MatchesActionDraft(resumedDraft) && saved.IdempotencyKey == f.Checkpoint.IdempotencyKey
                && resumedDraft.Plan.ExpenseId == f.Draft.Plan.ExpenseId && f.Journal.Payload == journal,
                "Resume replaced the retained identity or reviewed action after a hidden Cancel.");
            f.ConnectCancelNavigation(resumed);
            f.Depart();
            f.Admit(resumed);
            var liveCancel = IssuedElements(resumed).OfType<Button>()
                .Single(button => button.AutomationId == "sr5-career-knowledge-skill-review-cancel");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)liveCancel).SendClicked()));
            Require(string.IsNullOrWhiteSpace(f.Journal.Payload) && f.Navigation.Stack.Count == 1
                && f.CharacterState == character && f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0,
                "The live knowledge Cancel did not remove only its owned review and return to the chooser.");
            f.Depart(resumed);
        }
    }

    private static async Task KnowledgeReviewModalDismissalAsync(IssuedPageUiContext ui)
    {
        foreach (bool confirmAction in new[] { false, true })
        {
            using var f = new KnowledgeRecoveryFixture(Sr5CareerCheckpointPhase.Reviewed);
            await f.LoadAsync();
            await f.CallAsync("ResumeReviewAsync");
            var review = (Sr5CareerKnowledgeSkillReviewPage)f.Navigation.Stack.Last();
            f.ConnectCancelNavigation(review);
            f.Depart();
            f.Admit(review);
            var cancel = IssuedElements(review).OfType<Button>()
                .Single(button => button.AutomationId == "sr5-career-knowledge-skill-review-cancel");
            var confirm = IssuedElements(review).OfType<Button>()
                .Single(button => button.AutomationId == "sr5-career-knowledge-skill-apply");
            string journal = f.Journal.Payload;
            string character = f.CharacterState;
            int reads = 0, removals = 0;
            f.Journal.OnRead = () => reads++;
            f.Journal.BeforeRemove = () => removals++;
            f.CoverWithModal(review);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)cancel).SendClicked()));
            Require(reads == 0 && removals == 0 && f.CancelNavigations == 0
                && f.Journal.Payload == journal && f.CharacterState == character
                && f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0,
                "A modal-covered Cancel changed the original knowledge review.");

            // Dismiss only the modal: keep the original page, controls and appearance.
            f.ConnectCancelNavigation(review);
            Require(f.Navigation.Stack.Count == 2 && ReferenceEquals(f.Navigation.Stack.Last(), review)
                && ReferenceEquals(cancel, IssuedElements(review).OfType<Button>()
                    .Single(button => button.AutomationId == cancel.AutomationId))
                && ReferenceEquals(confirm, IssuedElements(review).OfType<Button>()
                    .Single(button => button.AutomationId == confirm.AutomationId))
                && cancel.IsVisible && cancel.IsEnabled && confirm.IsVisible && confirm.IsEnabled,
                "Modal dismissal stranded Cancel or Confirm on the original knowledge review.");
            if (confirmAction)
            {
                ((NavigationProxy)review.Navigation).Inner = f.Navigation;
                f.AllowSuccessfulApply();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked()));
                Require(f.Presenter.Dispatches == 1 && f.Presenter.Lookups == 1 && removals == 0
                    && f.Store.TryRead(out var applied, out _) && applied.Phase == Sr5CareerCheckpointPhase.Applied
                    && applied.MatchesActionDraft(f.Draft)
                    && f.Navigation.Stack.Last() is Sr5CareerKnowledgeSkillReceiptPage,
                    "The original Confirm could not apply once after modal dismissal.");
            }
            else
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)cancel).SendClicked()));
                Require(removals == 1 && f.CancelNavigations == 1 && string.IsNullOrWhiteSpace(f.Journal.Payload)
                    && f.Navigation.Stack.Count == 1 && ReferenceEquals(f.Navigation.Stack.Last(), f.Page)
                    && f.CharacterState == character && f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0,
                    "The original live Cancel did not delete and return to the chooser exactly once.");
                // A retained callback after the pop must not delete or navigate again.
                int cancelReads = reads;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)cancel).SendClicked()));
                Require(reads == cancelReads && removals == 1 && f.CancelNavigations == 1
                    && string.IsNullOrWhiteSpace(f.Journal.Payload) && f.Navigation.Stack.Count == 1
                    && ReferenceEquals(f.Navigation.Stack.Last(), f.Page) && f.CharacterState == character
                    && f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0,
                    "A retained Cancel repeated storage access or navigation after the live Cancel returned.");
            }
            f.Depart(review);
        }
    }

    private static async Task KnowledgeRetainedChooserCancelAsync(IssuedPageUiContext ui)
    {
        foreach (string mode in new[] { "empty", "reviewed", "superseded" })
        foreach (string action in mode == "empty" ? new[] { "cancel" } : new[] { "cancel", "abandon-reviewed" })
        foreach (string change in new[] { "departed", "covered", "modal", "reselect" })
        {
            using var f = new KnowledgeRecoveryFixture(Sr5CareerCheckpointPhase.Reviewed, bindReview: true);
            if (mode == "empty") f.Journal.Payload = string.Empty;
            if (mode == "superseded") f.ReopenAfterUnrelatedSave();
            await f.LoadAsync();
            var window = new Window(f.Page);
            f.ConnectCancelNavigation(f.Page);
            int confirmations = 0, reads = 0, removals = 0;
            using var alerts = new IssuedPageAlerts(f.Page, window, confirm: args =>
            {
                confirmations++;
                args.SetResult(true);
            });
            await alerts.PreflightAsync();
            confirmations = 0;
            var actionButton = f.Element<Button>(action);
            string journal = f.Journal.Payload;
            f.Journal.OnRead = () => reads++;
            f.Journal.BeforeRemove = () => removals++;
            if (change == "modal") f.CoverWithModal(f.Page);
            else if (change == "reselect") ReselectCareerRunner(f.Coordinator);
            else f.Change(change);
            string character = f.CharacterState;
            var stack = f.Navigation.Stack.ToArray();
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)actionButton).SendClicked()));
            Require(confirmations == 0 && reads == 0 && removals == 0 && f.Journal.Payload == journal
                && f.CharacterState == character && f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0
                && f.Navigation.Stack.SequenceEqual(stack) && f.Accounts.ActiveLeases == 0,
                $"Retained {mode}/{action}/{change} chooser callback prompted, accessed storage, mutated or navigated.");
            if (change != "modal") continue;

            f.ConnectCancelNavigation(f.Page);
            f.Refresh();
            Require(ReferenceEquals(actionButton, f.Element<Button>(action))
                && actionButton.IsVisible && actionButton.IsEnabled && f.Navigation.Stack.SequenceEqual(stack)
                && f.Journal.Payload == journal && reads == 0 && removals == 0 && confirmations == 0,
                $"Modal dismissal stranded the original {mode}/{action} chooser control.");
            var resume = f.Element<Button>("resume");
            var abandon = f.Element<Button>("abandon-reviewed");
            Require(f.Element<VerticalStackLayout>("selection").IsVisible == (mode == "empty")
                && f.Element<Button>("review").IsVisible == (mode == "empty")
                && f.Element<Button>("review").IsEnabled == (mode == "empty")
                && resume.IsVisible == (mode == "reviewed") && resume.IsEnabled == (mode == "reviewed")
                && abandon.IsVisible == (mode != "empty") && abandon.IsEnabled == (mode != "empty"),
                $"Modal dismissal restored incorrect choices for a {mode} review; superseded reviews allow discard only.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)actionButton).SendClicked()));
            Require(string.IsNullOrWhiteSpace(f.Journal.Payload)
                && confirmations == (mode == "empty" ? 0 : 1) && removals == (mode == "empty" ? 0 : 1)
                && f.CancelNavigations == (mode == "empty" ? 1 : 0)
                && (mode == "empty" ? f.Navigation.Stack.Count == 0 : f.Navigation.Stack.SequenceEqual(stack))
                && f.CharacterState == character && f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0
                && f.Accounts.ActiveLeases == 0,
                $"The original {mode}/{action} chooser control was unusable after modal dismissal.");
        }
    }

    private static async Task KnowledgeRetainedConfirmAsync(IssuedPageUiContext ui)
    {
        foreach (string category in new[] { "Academic", "Language" })
        {
            using var f = new KnowledgeRecoveryFixture(Sr5CareerCheckpointPhase.Reviewed, category);
            await f.LoadAsync();
            await f.CallAsync("ResumeReviewAsync");
            var review = (Sr5CareerKnowledgeSkillReviewPage)f.Navigation.NavigationStack.Last();
            ((NavigationProxy)review.Navigation).Inner = f.Navigation;
            f.Depart();
            f.Admit(review); // The stack-only navigation fixture does not issue appearance callbacks.
            var confirm = IssuedElements(review).OfType<Button>()
                .Single(button => button.AutomationId == "sr5-career-knowledge-skill-apply");
            Require(confirm.IsVisible && confirm.IsEnabled, "The visible knowledge confirmation was not admitted.");
            string journal = f.Journal.Payload;
            string character = f.CharacterState;
            f.Depart(review);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked()));
            Require(f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0
                && f.Journal.Payload == journal && f.CharacterState == character
                && f.Navigation.Stack.Count == 2
                && (int)typeof(Sr5CareerKnowledgeSkillReviewPage)
                    .GetField("_attempted", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(review)! == 0,
                "A retained hidden confirmation attempted or dispatched advancement, or changed its checkpoint.");

            f.AllowSuccessfulApply();
            f.Admit(review);
            Require(confirm.IsEnabled, "A hidden callback consumed the confirmation before return.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked()));
            Require(f.Presenter.Dispatches == 1 && f.Presenter.Lookups == 1
                && f.Store.TryRead(out var applied, out _) && applied.Phase == Sr5CareerCheckpointPhase.Applied
                && applied.MatchesActionDraft(f.Draft)
                && f.Navigation.Stack.Last() is Sr5CareerKnowledgeSkillReceiptPage,
                "The returned visible confirmation did not apply once and open its saved receipt.");
            f.Depart(review);
        }
    }

    private static async Task KnowledgeRetainedReceiptContinueAsync(IssuedPageUiContext ui)
    {
        foreach (string category in new[] { "Academic", "Language" })
        foreach (bool changeOwner in new[] { false, true })
        {
            string directory = Path.Combine(Path.GetTempPath(), "chummer-knowledge-receipt-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                // Continue opens the local Downtime receipt archive before acknowledging the checkpoint.
                await WithCareerAppDataAsync(directory,
                    () => KnowledgeRetainedReceiptContinueInAppDataAsync(ui, category, directory, changeOwner));
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static async Task KnowledgeRetainedReceiptContinueInAppDataAsync(IssuedPageUiContext ui, string category, string directory, bool changeOwner)
    {
        using var f = new KnowledgeRecoveryFixture(Sr5CareerCheckpointPhase.Applied, category);
        await f.LoadAsync();
        f.Presenter.Load = () => Task.FromResult<CareerKnowledgeSkillAdvanceEditorState?>(f.SavedEditor);
        await f.CallAsync("ResolveCheckpointAsync");
        var receipt = (Sr5CareerKnowledgeSkillReceiptPage)f.Navigation.NavigationStack.Last();
        try
        {
            int pops = 0;
            ((NavigationProxy)receipt.Navigation).Inner = ResourcesDisclosureDependencyProxy.Create<INavigation>((method, _) =>
            {
                if (method == "get_NavigationStack") return f.Navigation.NavigationStack;
                if (method == "get_ModalStack") return Array.Empty<Page>();
                if (method == "PopToRootAsync") { pops++; return Task.CompletedTask; }
                throw new InvalidOperationException("Unexpected knowledge receipt navigation: " + method);
            });
            f.Depart();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            void RefreshReceipt() => typeof(Sr5CareerSkillReceiptPageBase)
                .GetMethod("Refresh", flags)!.Invoke(receipt, null);
            async Task AdmitReceiptAsync()
            {
                f.Admit(receipt);
                await (Task)typeof(Sr5CareerSkillReceiptPageBase)
                    .GetMethod("PrepareForAppearanceRefreshAsync", flags)!
                    .Invoke(receipt, new object[] { CancellationToken.None })!;
                RefreshReceipt();
            }
            await AdmitReceiptAsync();
            var body = (VerticalStackLayout)((ScrollView)receipt.Content!).Content!;
            var summary = body.Children.OfType<View>().Single(x =>
                x.AutomationId == "sr5-career-knowledge-skill-receipt-summary");
            Require(summary.IsVisible, "The original account could not see the saved knowledge receipt.");
            var acknowledge = IssuedElements(receipt).OfType<Button>()
                .Single(button => button.AutomationId == "sr5-career-knowledge-skill-receipt-acknowledge");
            Require(acknowledge.IsVisible && acknowledge.IsEnabled, "The visible knowledge receipt was not admitted.");
            string journal = f.Journal.Payload;
            string character = f.CharacterState;
            if (changeOwner)
            {
                f.Accounts.Set(new OwnerScope("another-knowledge-owner"));
                RefreshReceipt();
            }
            else f.Depart(receipt);
            Require(!summary.IsVisible && !acknowledge.IsEnabled
                && !body.Children.OfType<View>().Any(x =>
                    x.AutomationId == "sr5-career-knowledge-skill-receipt-details" && x.IsVisible),
                "A departed or unowned knowledge receipt still exposed its saved values.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)acknowledge).SendClicked()));
            Require(f.Presenter.Dispatches == 0 && f.Journal.Payload == journal
                && f.CharacterState == character && pops == 0,
                "A retained hidden Continue acknowledged its checkpoint, dispatched advancement or navigated.");
            Require(!Directory.EnumerateFileSystemEntries(directory).Any(),
                "A retained hidden Continue created local receipt archive files.");

            if (changeOwner) return;
            await AdmitReceiptAsync();
            Require(summary.IsVisible && acknowledge.IsVisible && acknowledge.IsEnabled,
                "A hidden Continue callback stranded the returned visible receipt.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)acknowledge).SendClicked()));
            Require(string.IsNullOrWhiteSpace(f.Journal.Payload) && pops == 1
                && f.Presenter.Dispatches == 0 && f.CharacterState == character,
                "The returned visible Continue did not acknowledge the saved receipt exactly once.");
        }
        finally
        {
            f.Depart(receipt);
        }
    }

    private static async Task KnowledgeRecoveryNotAppliedAsync()
    {
        foreach (bool bound in new[] { false, true })
        {
            using var f = new KnowledgeRecoveryFixture(Sr5CareerCheckpointPhase.Applying, originalRevision: true, bindReview: bound);
            await f.LoadAsync();
            f.Presenter.Load = () => Task.FromResult<CareerKnowledgeSkillAdvanceEditorState?>(f.Editor);
            await f.CallAsync("ResolveCheckpointAsync");
            Require(f.Store.TryRead(out var reviewed, out _) && reviewed.Phase == Sr5CareerCheckpointPhase.Reviewed
                && reviewed.Version == 3 && reviewed.MatchesActionDraft(f.Draft) && f.Element<Button>("resume").IsEnabled
                && f.Element<Button>("abandon-reviewed").IsEnabled && f.Presenter.Dispatches == 0,
                "Verified not-applied recovery lost owned resume/abandon or repeated the advance.");
            string journal = f.Journal.Payload;
            f.ReopenAfterUnrelatedSave();
            await f.LoadAsync();
            Require(!f.Element<Button>("abandon-reviewed").IsVisible
                && !f.Store.TryDiscardSuperseded(reviewed, out _) && f.Journal.Payload == journal,
                "A recovered Reviewed checkpoint gained the untouched-review discard permission.");
        }
    }

    private static async Task KnowledgeSupersededReviewDiscardAsync(IssuedPageUiContext ui, string category, bool empty)
    {
        using var f = new KnowledgeRecoveryFixture(Sr5CareerCheckpointPhase.Reviewed, category);
        f.Journal.Payload = string.Empty; // Start the actual chooser without a pending fixture journal.
        await f.LoadAsync();
        await f.CallAsync("OpenReviewAsync");
        Require(f.Navigation.NavigationStack.Last() is Sr5CareerKnowledgeSkillReviewPage
            && f.Store.TryRead(out _, out _), "The actual chooser did not issue the original review.");
        Require(f.Store.TryRead(out var review, out _) && review.StandaloneReviewOwner is not null,
            "The actual chooser did not persist the original account binding.");
        f.Navigation.Stack.RemoveAt(f.Navigation.Stack.Count - 1);
        await f.LoadAsync();
        Require(f.Element<Button>("resume").IsEnabled, "The original review must be resumable before the unrelated save.");
        string original = f.Journal.Payload;
        f.ReopenAfterUnrelatedSave(empty);
        string character = f.CharacterState;
        await f.LoadAsync();
        RequireDiscardOnly();
        Require(f.Journal.Payload == original && !review.TryResume(f.Editor, out _, out _)
            && !f.Store.TryBeginApply(Sr5CareerKnowledgeSkillCheckpointCas.From(review), out _, out _)
            && !f.Store.TryDeleteReviewed(Sr5CareerKnowledgeSkillCheckpointCas.From(review), out _),
            "An unrelated save rewrote the review or relaxed resume/apply/exact-revision deletion.");

        foreach (bool confirm in new[] { false, true })
        {
            var window = new Window(f.Page);
            ((NavigationProxy)f.Page.Navigation).Inner = f.Navigation;
            using (var alerts = new IssuedPageAlerts(f.Page, window, confirm: args => args.SetResult(confirm)))
            {
                await alerts.PreflightAsync();
                f.Journal.BeforeRemove = () => Require(f.Accounts.ActiveLeases == 1,
                    "Discard must retain the exact account lease through durable removal.");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() =>
                    ((IButtonController)f.Element<Button>("abandon-reviewed")).SendClicked()));
            }
            Require(f.CharacterState == character && f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0
                && f.Accounts.ActiveLeases == 0, "Discard changed character data, dispatched recovery or leaked its lease.");
            if (!confirm)
            {
                Require(f.Journal.Payload == original, "Keep deleted or rebound the original review.");
                // A fresh authority/page must recognize the persisted original binding.
                f.RestartAccountAuthority();
                await f.LoadAsync();
                RequireDiscardOnly();
            }
        }
        Require(string.IsNullOrEmpty(f.Journal.Payload) && f.Element<VerticalStackLayout>("selection").IsVisible
            && !f.Element<Button>("resume").IsVisible && !f.Element<Button>("abandon-reviewed").IsVisible
            && f.Element<Button>("review").IsEnabled == !empty,
            "Explicit discard did not restore only the current editor's available choices.");
        await f.CallAsync("OpenReviewAsync");
        if (empty)
            Require(f.Journal.Payload.Length == 0 && f.Navigation.Stack.Count == 1,
                "An empty current editor reused the old reviewed choice.");
        else
            Require(f.Store.TryRead(out var next, out _) && next.StandaloneReviewOwner is not null
                && next.Draft.ExpectedContentRevision == f.Editor.ContentRevision
                && next.Draft.Plan.ExpenseId != review.Draft.Plan.ExpenseId
                && f.Navigation.NavigationStack.Last() is Sr5CareerKnowledgeSkillReviewPage,
                "The actual chooser did not bind a new distinct review to the current editor and account.");
        Require(f.CharacterState == character && f.Presenter.Dispatches == 0, "Creating a review changed the runner.");

        void RequireDiscardOnly()
        {
            f.RequireNoNewChoice();
            Require(f.Element<Button>("abandon-reviewed").IsVisible && f.Element<Button>("abandon-reviewed").IsEnabled
                && !f.Element<Button>("resume").IsVisible && !f.Resolve.IsVisible
                && f.Element<Label>("pending").Text.Contains(f.Draft.Quote.Name, StringComparison.Ordinal),
                "A superseded unsubmitted review must offer explicit discard without resume or saved-result recovery.");
        }
    }

    private static async Task KnowledgeSupersededDiscardGuardsAsync()
    {
        using var f = new KnowledgeRecoveryFixture(Sr5CareerCheckpointPhase.Reviewed, bindReview: true);
        string beforeReselect = f.Journal.Payload;
        Require(beforeReselect.Length > 0 && f.Authority.OwnsReviewed(f.Checkpoint),
            "The original selection must own the reviewed checkpoint.");
        ReselectCareerRunner(f.Coordinator);
        Require(!f.Authority.OwnsReviewed(f.Checkpoint)
            && !f.Store.TryDeleteReviewed(Sr5CareerKnowledgeSkillCheckpointCas.From(f.Checkpoint), out _)
            && f.Journal.Payload == beforeReselect && f.Accounts.ActiveLeases == 0,
            "An old selection could delete a review at the same saved revision.");
        f.Reopen();
        Require(f.Authority.OwnsReviewed(f.Checkpoint) && f.Journal.Payload == beforeReselect,
            "A new selection must still be able to resume the same review.");

        f.ReopenAfterUnrelatedSave();
        var review = f.Checkpoint;
        string original = f.Journal.Payload;
        Require(!original.Contains(f.Accounts.Current.NormalizedValue, StringComparison.Ordinal),
            "The persisted review must not expose the account identity.");
        foreach (var changed in new[]
        {
            review with { StandaloneReviewOwner = null },
            review with { StandaloneReviewOwner = new string('0', 64) },
            review with { Version = 3 }, // Verified not-applied recovery cannot use later-revision discard.
            review with { Version = 2, Phase = Sr5CareerCheckpointPhase.Applying },
            review with { Version = 3, Phase = Sr5CareerCheckpointPhase.Applied },
            Sr5CareerKnowledgeSkillCheckpoint.FromDraft(f.Draft with { OwnerId = Guid.NewGuid() }),
            Sr5CareerKnowledgeSkillCheckpoint.FromDraft(f.Draft with { WorkspaceId = new("foreign-knowledge-runner") })
        })
        {
            f.Journal.Payload = JsonSerializer.Serialize(changed);
            await f.LoadAsync();
            f.RequireNoNewChoice();
            Require(!f.Element<Button>("abandon-reviewed").IsVisible, "A foreign, unbound or submitted journal exposed discard.");
            Refuse(changed);
            Refuse(review); // Original CAS must also reject the replacement.
        }
        f.Journal.Payload = original.Insert(1, "\"Phase\":1,");
        Refuse(review); // Ambiguous raw JSON cannot pass exact-record deletion.
        f.Journal.Payload = original;
        f.DenyLease = true;
        Refuse(review);
        f.DenyLease = false;
        f.SetMutationOwner(true);
        Refuse(review);
        f.SetMutationOwner(false);
        f.Journal.FailRemove = true;
        Refuse(review);
        f.Journal.FailRemove = false;
        f.Journal.RetainOnRemove = true;
        Refuse(review);
        f.Journal.RetainOnRemove = false;
        var account = f.Accounts.Current;
        var retained = f.Store;
        f.Change("account");
        f.Reopen(); // Same installation/runner, different account after reopening.
        await f.LoadAsync();
        Require(!f.Element<Button>("abandon-reviewed").IsVisible, "Today's account was assigned an existing review.");
        Refuse(review);
        f.Accounts.Set(account);
        Require(!retained.TryDiscardSuperseded(review, out _) && f.Journal.Payload == original,
            "A retained authority survived its account session change.");
        f.RestartAccountAuthority();
        f.Journal.BeforeRemove = () => Require(f.Accounts.ActiveLeases == 1, "The reopened original account lost its lease.");
        Require(f.Store.TryDiscardSuperseded(review, out _) && f.Journal.Payload.Length == 0 && f.Accounts.ActiveLeases == 0,
            "The original account could not discard after restart.");

        void Refuse(Sr5CareerKnowledgeSkillCheckpoint expected)
        {
            string before = f.Journal.Payload;
            Require(!f.Store.TryDiscardSuperseded(expected, out _) && f.Journal.Payload == before
                && before.Length > 0 && f.Accounts.ActiveLeases == 0, "Rejected discard changed the journal or leaked a lease.");
        }
    }

    private static async Task KnowledgeSupersededDiscardConfirmationAsync()
    {
        foreach (string change in new[] { "owner", "runner", "account", "revision", "dirty", "error",
            "reselect", "reselect-on-lease",
            "departed", "returned", "covered", "checkpoint", "binding", "reload", "lease", "mutation", "delete" })
        {
            using var f = new KnowledgeRecoveryFixture(Sr5CareerCheckpointPhase.Reviewed, bindReview: true);
            f.ReopenAfterUnrelatedSave();
            await f.LoadAsync();
            var window = new Window(f.Page);
            ((NavigationProxy)f.Page.Navigation).Inner = f.Navigation;
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var alerts = new IssuedPageAlerts(f.Page, window, confirm: args =>
            {
                opened.TrySetResult();
                _ = AnswerAsync();
                async Task AnswerAsync() => args.SetResult(await answer.Task);
            });
            await alerts.PreflightAsync();
            Task pending = f.CallAsync("AbandonReviewedAsync");
            await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
            switch (change)
            {
                case "checkpoint": f.Journal.Payload = JsonSerializer.Serialize(f.Checkpoint with { Version = 3 }); break;
                case "binding": f.Journal.Payload = JsonSerializer.Serialize(f.Checkpoint with { StandaloneReviewOwner = null }); break;
                case "reselect": ReselectCareerRunner(f.Coordinator); break;
                case "reselect-on-lease": f.BeforeLease = () => ReselectCareerRunner(f.Coordinator); break;
                case "reload": await f.LoadAsync(); break;
                case "lease": f.DenyLease = true; break;
                case "mutation": f.SetMutationOwner(true); break;
                case "delete": f.Journal.FailRemove = true; break;
                default: f.Change(change); break;
            }
            string journal = f.Journal.Payload;
            string character = f.CharacterState;
            answer.SetResult(true);
            await pending;
            f.Refresh();
            f.RequireNoNewChoice();
            Require(f.Journal.Payload == journal && f.CharacterState == character
                && f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0 && f.Accounts.ActiveLeases == 0,
                $"Confirmation after {change} deleted a changed review, mutated the runner or leaked a lease.");
            if (change is "reselect" or "reselect-on-lease")
            {
                f.BeforeLease = null;
                Require(!f.Store.TryDiscardSuperseded(f.Checkpoint, out _) && f.Journal.Payload == journal,
                    "The obsolete chooser could still discard the original review.");
                f.Reopen();
                await f.LoadAsync();
                Require(f.Store.TryDiscardSuperseded(f.Checkpoint, out _) && f.Journal.Payload.Length == 0
                    && f.Accounts.ActiveLeases == 0 && f.CharacterState == character,
                    "The current chooser could not discard just the original review after reselection.");
            }
            if (change is "owner" or "runner" or "account" or "revision" or "dirty" or "error"
                or "checkpoint" or "binding" or "lease" or "mutation" or "delete")
                Require(!f.Store.TryDiscardSuperseded(f.Checkpoint, out _) && f.Journal.Payload == journal
                    && f.Accounts.ActiveLeases == 0, $"The store accepted {change} after the page refused it.");
        }
    }

    private sealed class KnowledgeRecoveryFixture : IDisposable
    {
        private readonly PageFixture _host = new(staleCatalog: false);
        public readonly KnowledgeRecoveryBackend Journal = new();
        private readonly KnowledgeRecoveryBackend _custody = new();
        public readonly KnowledgeRecoveryOwner Owner = new();
        public ControlledLinkedOwner Accounts { get; private set; } = new();
        public bool DenyLease;
        public readonly Sr5CareerKnowledgeSkillDraft Draft;
        public readonly Sr5CareerKnowledgeSkillCheckpoint Checkpoint;
        public CareerKnowledgeSkillAdvanceEditorState Editor { get; private set; }
        public readonly CareerKnowledgeSkillAdvanceEditorState SavedEditor;
        public Sr5CareerKnowledgeSkillCheckpointStore Store { get; private set; } = null!;
        public Sr5CareerKnowledgeSkillLiveCheckpointAuthority Authority { get; private set; } = null!;
        public readonly KnowledgeRecoveryPresenter Presenter;
        public Sr5CareerKnowledgeSkillWizardPage Page { get; private set; } = null!;
        public ResultCheckNavigation Navigation { get; private set; } = null!;
        public int CancelNavigations { get; private set; }
        public RunnerSessionCoordinator Coordinator => _host.Coordinator;
        public Action? BeforeLease { get; set; }
        public string CharacterState => JsonSerializer.Serialize(_host.State);
        public Button Resolve => Element<Button>("resolve-outcome");

        public KnowledgeRecoveryFixture(Sr5CareerCheckpointPhase phase, string category = "Academic",
            bool sourceBacked = false, bool originalRevision = false, bool noFreshChoices = false,
            bool bindReview = false)
        {
            Accounts.Set(new OwnerScope("knowledge-review-owner"));
            var original = KnowledgeRecoveryQuote(category, sourceBacked, "Reviewed skill", 50);
            CareerKnowledgeSkillAdvanceEditorState originalEditor = new(WorkspaceId, 41, [original], 0, [], 0);
            Require(Sr5CareerKnowledgeSkillDraft.TryCreate(originalEditor, original, Owner.CurrentOwnerId,
                Guid.NewGuid(), new DateTime(2080, 5, 17, 20, 30, 0), out Draft, out var blocker), blocker);
            Require(CharacterCareerKnowledgeSkillAdvanceRules.TryCreateReceipt(Draft.Plan.ExpenseId, original, Draft.Plan,
                Draft.Plan.SavedSkillKarmaPoints, Draft.Plan.SavedCharacterKarma, true, out var receipt), "Receipt fixture rejected.");
            var fresh = KnowledgeRecoveryQuote("Language", true, "Newly loaded different skill", 19);
            SavedEditor = new(WorkspaceId, 42, noFreshChoices ? [] : [fresh], 0, [receipt], 0);
            var seedAuthority = CreateAuthority(originalEditor);
            var seed = new Sr5CareerKnowledgeSkillCheckpointStore(Journal, seedAuthority, new Sr5CareerMutationOwnerStore(_custody));
            var candidate = Sr5CareerKnowledgeSkillCheckpoint.FromDraft(Draft);
            if (bindReview) candidate = seedAuthority.BindStandaloneReview(candidate);
            Require(seed.TryCreate(candidate, out var checkpoint, out blocker), blocker);
            if (phase != Sr5CareerCheckpointPhase.Reviewed)
                Require(seed.TryBeginApply(Sr5CareerKnowledgeSkillCheckpointCas.From(checkpoint), out checkpoint, out blocker), blocker);
            if (phase == Sr5CareerCheckpointPhase.Applied)
            {
                SetRevision(42);
                var resolution = Sr5CareerKnowledgeSkillCoordinator.Resolve(checkpoint, Binding(), SavedEditor);
                Require(seed.TryRecordAuthoritativeResolution(Sr5CareerKnowledgeSkillCheckpointCas.From(checkpoint),
                    resolution, out checkpoint, out blocker), blocker);
            }
            Checkpoint = checkpoint;
            Editor = phase == Sr5CareerCheckpointPhase.Reviewed || originalRevision ? originalEditor : SavedEditor;
            SetRevision(Editor.ContentRevision);
            Presenter = new(Binding);
            OpenPage();
        }

        private Sr5CareerKnowledgeSkillLiveCheckpointAuthority CreateAuthority(CareerKnowledgeSkillAdvanceEditorState editor)
        {
            var account = Accounts.Capture();
            return new(Owner, editor, Binding, account: account,
                acquireOwner: () =>
                {
                    BeforeLease?.Invoke();
                    return !DenyLease && Accounts.TryAcquire(account, out var lease) ? lease : null;
                },
                isAccountCurrent: () => Accounts.Capture() == account,
                selectionGeneration: () => Coordinator.RunnerSelectionGeneration);
        }

        private void OpenPage()
        {
            Authority = CreateAuthority(Editor);
            Store = new(Journal, Authority, new Sr5CareerMutationOwnerStore(_custody));
            Page = new(_host.Coordinator, Editor, new(Presenter, Authority), Store, Authority);
            Navigation = new(Page);
            ((NavigationProxy)Page.Navigation).Inner = Navigation;
            Admit();
        }

        public void ReopenAfterUnrelatedSave(bool empty = false)
        {
            Depart();
            // Advance the saved runner without a knowledge receipt or purchase.
            // The current projection can legitimately contain no available rows.
            Editor = new(WorkspaceId, 43, empty ? [] : [Draft.Quote], 0, [], 0);
            SetRevision(Editor.ContentRevision);
            OpenPage();
        }

        public void Reopen()
        {
            Depart();
            OpenPage();
        }

        public void RestartAccountAuthority()
        {
            var account = Accounts.Current;
            Accounts = new();
            Accounts.Set(account);
            Reopen();
        }

        public void SetMutationOwner(bool owned)
            => _custody.Payload = owned ? JsonSerializer.Serialize(new Sr5CareerMutationOwner(
                Sr5CareerMutationOwner.CurrentSchemaVersion, Sr5CareerMutationDomains.KnowledgeSkillAdvance,
                Draft.WorkspaceId.Value, Draft.OwnerId, Guid.NewGuid(), 2,
                Draft.ExpectedContentRevision, Draft.ActionPlan.IdempotencyKey)) : string.Empty;

        private Sr5CareerRunnerBinding Binding() => new RunnerSessionSr5CareerKnowledgeSkillPresenter(_host.Coordinator).Binding;
        private void SetRevision(long revision)
        {
            var saved = _host.State.ActiveWorkspace! with { ContentRevision = revision, SavedRevision = revision };
            _host.State = _host.State with { OpenWorkspaces = [saved], Session = new(WorkspaceId, [saved], [WorkspaceId]) };
        }
        public T Element<T>(string suffix) where T : Element => IssuedElements(Page).OfType<T>()
            .Single(row => row.AutomationId == "sr5-career-knowledge-skill-" + suffix);
        public Task LoadAsync() => CallAsync("LoadRecoveryCheckpointAsync", CancellationToken.None);
        public Task CallAsync(string method, params object[] args) => ((Task)typeof(Sr5CareerKnowledgeSkillWizardPage)
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Page, args)!).WaitAsync(TimeSpan.FromSeconds(10));
        public void Refresh() => typeof(Sr5CareerKnowledgeSkillWizardPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Page, null);
        public void RequireNoNewChoice()
        {
            Require(!Element<VerticalStackLayout>("selection").IsVisible && !Element<Button>("review").IsEnabled
                && !Element<Button>("review").IsVisible && !Element<Picker>("picker").IsEnabled
                && string.IsNullOrEmpty(Element<Label>("rating").Text) && string.IsNullOrEmpty(Element<Label>("cost").Text),
                "Recovery exposed a newly loaded rating, price or review action.");
        }
        public void RequireOriginal()
        {
            RequireNoNewChoice();
            var quote = Draft.Quote;
            string expected = Sr5CareerFlowStrings.Format("Reviewed {0} {1} → {2}\nCost {3} Karma · Expected balance {4} Karma",
                string.Join(" · ", new[] { quote.Name, quote.SkillType, quote.SkillCategory }.Distinct()),
                quote.TotalBaseRating, quote.TotalBaseRating + 1, quote.KarmaCost, Draft.Plan.SavedCharacterKarma);
            Require(Element<Label>("pending").IsVisible && Element<Label>("pending").Text == expected
                && (Editor.Skills.Count == 0 ? !Element<Label>("live-balance").IsVisible
                    : Element<Label>("live-balance").Text == Sr5CareerFlowStrings.Format("{0} Karma available", 19))
                && !expected.Contains("Newly loaded", StringComparison.Ordinal) && Resolve.IsEnabled,
                "Recovery mixed the reviewed skill/price with fresh choices or live balance.");
        }
        public async Task TryNamedAndReviewAsync(IssuedPageUiContext ui)
        {
            var controls = IssuedElements(Page).ToArray();
            controls.OfType<Picker>().Single(row => row.AutomationId == "sr5-career-knowledge-skill-mode").SelectedIndex = 3;
            controls.OfType<Entry>().Single(row => row.AutomationId == "sr5-career-knowledge-custom-name").Text = "Another named choice";
            var category = controls.OfType<Picker>().Single(row => row.AutomationId == "sr5-career-knowledge-custom-category");
            category.ItemsSource = new[] { "Academic", "Language" };
            category.SelectedIndex = 1;
            var quote = controls.OfType<Button>().Single(row => row.AutomationId == "sr5-career-knowledge-custom-quote");
            Require(!quote.IsEnabled, "Pending recovery enabled named quote creation.");
            // MAUI can suppress a disabled click before it reaches the async handler.
            // Drain any work it did admit, then exercise the review guard directly.
            ((IButtonController)quote).SendClicked();
            await ui.DrainDispatchedAsyncVoidAsync();
            await CallAsync("OpenReviewAsync");
            Require(typeof(Sr5CareerKnowledgeSkillWizardPage).GetField("_selected", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(Page) is null && Navigation.Stack.Count == 1,
                "A stale selection callback installed a named quote or opened a new review.");
        }
        public void Change(string change)
        {
            switch (change)
            {
                case "owner": Owner.CurrentOwnerId = Guid.NewGuid(); break;
                case "runner": _host.State = _host.State with { WorkspaceId = new("another-runner") }; break;
                case "revision": SetRevision(44); break;
                case "account": Accounts.Set(new OwnerScope("another-knowledge-owner")); break;
                case "dirty":
                    var dirty = _host.State.ActiveWorkspace! with { ContentRevision = 44, SavedRevision = 43 };
                    _host.State = _host.State with { OpenWorkspaces = [dirty], Session = new(WorkspaceId, [dirty], [WorkspaceId]) };
                    break;
                case "error": _host.State = _host.State with { Error = "Synthetic save failure" }; break;
                case "departed": Depart(); break;
                case "returned": Depart(); Admit(); break;
                case "covered": Navigation.Stack.Add(new ContentPage()); break;
                default: throw new InvalidOperationException(change);
            }
        }
        public void AllowSuccessfulApply()
        {
            Presenter.Apply = () =>
            {
                SetRevision(SavedEditor.ContentRevision);
                Presenter.Load = () => Task.FromResult<CareerKnowledgeSkillAdvanceEditorState?>(SavedEditor);
                return Task.FromResult(true);
            };
        }
        public void CoverWithModal(NativePageBase page) => ConnectCancelNavigation(page, coveredByModal: true);
        public void ConnectCancelNavigation(NativePageBase page, bool coveredByModal = false)
        {
            ((NavigationProxy)page.Navigation).Inner = ResourcesDisclosureDependencyProxy.Create<INavigation>((method, _) =>
            {
                if (method == "get_NavigationStack") return Navigation.NavigationStack;
                if (method == "get_ModalStack") return coveredByModal ? new Page[] { new ContentPage() } : Array.Empty<Page>();
                if (method == "PopAsync")
                {
                    CancelNavigations++;
                    var popped = Navigation.Stack.Last();
                    Navigation.Stack.RemoveAt(Navigation.Stack.Count - 1);
                    return Task.FromResult(popped);
                }
                throw new InvalidOperationException("Unexpected knowledge Cancel navigation: " + method);
            });
        }
        public void Admit(NativePageBase? page = null)
        {
            page ??= Page;
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var generation = typeof(NativePageBase).GetField("_appearanceGeneration", flags)!;
            generation.SetValue(page, (long)generation.GetValue(page)! + 1);
            typeof(NativePageBase).GetField("_subscribed", flags)!.SetValue(page, 1);
        }
        public void Depart(NativePageBase? page = null) => typeof(NativePageBase).GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page ?? Page, null);
        public void Dispose() { Depart(); _host.Dispose(); }
    }

    private static CharacterCareerKnowledgeSkillAdvanceQuote KnowledgeRecoveryQuote(string category, bool sourceBacked, string name, int karma)
    {
        CharacterCareerKnowledgeSkillAdvanceInput input = new(
            new CharacterCareerKnowledgeSkillIdentity(Guid.NewGuid(), sourceBacked ? Guid.NewGuid() : null),
            true, CharacterCareerKnowledgeSkillAdvanceRules.RulesetId, true, true, false,
            name, category, category, name, 1, 2, 3, 12, karma,
            new CharacterCareerKnowledgeSkillAdvanceSettings(2, 1), [], "runner-before", "skill-source", "sr5-knowledge-settings");
        Require(CharacterCareerKnowledgeSkillAdvanceRules.TryCreateQuote(input, out var quote), "Knowledge quote fixture rejected.");
        return quote;
    }

    private sealed class KnowledgeRecoveryOwner : ISr5CareerCheckpointOwnerAuthority
    {
        public Guid CurrentOwnerId { get; set; } = OwnerId;
    }
    private sealed class KnowledgeRecoveryBackend : ISr5CareerCheckpointBackend
    {
        public string Payload = string.Empty;
        public Action? OnRead;
        public Action? BeforeRemove;
        public bool FailRemove;
        public bool RetainOnRemove;
        public string Read() { OnRead?.Invoke(); return Payload; }
        public void Write(string payload) => Payload = payload;
        public void Remove()
        {
            BeforeRemove?.Invoke();
            if (FailRemove) throw new IOException("Synthetic deletion failure");
            if (!RetainOnRemove) Payload = string.Empty;
        }
    }
    private sealed class KnowledgeRecoveryPresenter(Func<Sr5CareerRunnerBinding> binding) : ISr5CareerKnowledgeSkillPresenter
    {
        public int Dispatches;
        public int Lookups;
        public Func<Task<bool>>? Apply;
        public Func<Task<CareerKnowledgeSkillAdvanceEditorState?>> Load = () => Task.FromResult<CareerKnowledgeSkillAdvanceEditorState?>(null);
        public Sr5CareerRunnerBinding Binding => binding();
        public Task<CareerKnowledgeSkillAdvanceEditorState?> LoadKnowledgeSkillsAsync(CancellationToken token) { Lookups++; return Load(); }
        public Task<bool> ApplyAndSaveAsync(CareerKnowledgeSkillAdvanceRequest request, CancellationToken token)
        { Dispatches++; return Apply?.Invoke() ?? throw new InvalidOperationException("Recovery must never dispatch advancement."); }
    }
}
