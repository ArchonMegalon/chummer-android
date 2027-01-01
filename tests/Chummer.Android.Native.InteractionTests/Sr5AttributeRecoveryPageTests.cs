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
    public static async Task RunSr5AttributeRecoveryPageAsync()
    {
        using var ui = new IssuedPageUiContext();
        bool technical = NativeTheme.TechnicalDetailsEnabled;
        NativeTheme.TechnicalDetailsEnabled = true;
        try
        {
            await ui.RunAsync(async () =>
            {
                foreach (bool edge in new[] { false, true })
                {
                    foreach (bool empty in new[] { false, true })
                        await AttributeSupersededReviewAsync(ui, edge, empty);
                    foreach (bool superseded in new[] { false, true })
                        await AttributeAccountRecoveryAsync(edge, superseded);
                    await AttributeInterruptedAbandonAsync(ui, edge);
                    await AttributeRetainedWizardActionAsync(ui, edge);
                    await AttributeRetainedActionAsync(ui, edge, receipt: false);
                    string directory = Directory.CreateTempSubdirectory("chummer-attribute-receipt-").FullName;
                    try
                    {
                        await WithCareerAppDataAsync(directory,
                            () => AttributeRetainedActionAsync(ui, edge, receipt: true));
                    }
                    finally
                    {
                        Directory.Delete(directory, recursive: true);
                    }
                    await AttributeSavingFeedbackAsync(ui, edge);
                    foreach (var phase in new[] { Sr5CareerCheckpointPhase.Applying, Sr5CareerCheckpointPhase.Applied })
                        await AttributeSubmittedRecoveryAsync(edge, phase);
                    foreach (bool receipt in new[] { false, true })
                    foreach (bool busy in new[] { false, true })
                        await AttributePrivatePageAsync(ui, edge, receipt, busy);
                }
                await AttributeSeparateMagicChoicesAsync();
                await AttributeDiscardGuardsAsync();
                await AttributeDiscardConfirmationAsync();
                await AttributeLateLookupAsync();
                foreach (string culture in new[] { "en-GB", "de-AT", "es-MX" })
                {
                    const string key = "Open the original runner and account to review this advancement. If the runner changed, discard the old review first.";
                    string text = Sr5CareerFlowStrings.Text(key, CultureInfo.GetCultureInfo(culture));
                    Require(!string.IsNullOrWhiteSpace(text) && (culture == "en-GB" || text != key),
                        "The attribute recovery explanation must use the existing translation.");
                }
                Console.WriteLine("PASS SR5 attribute/Burned Edge native recovery, account binding and private pages.");
            });
        }
        finally { NativeTheme.TechnicalDetailsEnabled = technical; }
    }

    private static async Task AttributeSeparateMagicChoicesAsync()
    {
        foreach (var (mystic, split, karma) in new[]
        {
            (false, false, 50), (false, true, 50), (true, false, 50),
            (true, true, 50), (true, true, 0)
        })
        {
            using var f = new AttributeRecoveryFixture();
            var second = AttributeRecoveryQuote(false, karma: karma, magic: (mystic, split));
            bool active = mystic && split;
            Require(second.EffectiveValue == 2 && second.CanAdvance == (active && karma > 0),
                "Separate magic quote does not match the saved profile.");
            // The dormant row precedes the target of an existing review in the saved catalog.
            string original = f.Journal.Payload;
            f.PrependChoice(second);
            await f.LoadAsync();
            var picker = f.Element<Picker>("picker");
            Require(picker.ItemsSource.Count == (active ? 2 : 1)
                && picker.ItemsSource.Cast<string>().Any(label => label.Contains("MAGAdept", StringComparison.Ordinal)) == active,
                "The attribute chooser must show a second Magic rating only for a split Mystic Adept.");
            Require(picker.SelectedIndex == (active ? 1 : 0)
                && ((string)picker.SelectedItem).Contains(f.Draft.Quote.DisplayName, StringComparison.Ordinal)
                && f.Element<Button>("resume").IsEnabled && f.Journal.Payload == original,
                "Filtering a dormant rating must preserve the reviewed target and its checkpoint.");
            Require(f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0 && f.Editor.Attributes.Count == 2,
                "Displaying attributes must leave the saved character and catalog intact.");
        }
    }

    private static async Task AttributeInterruptedAbandonAsync(IssuedPageUiContext ui, bool edge)
    {
        using var f = new AttributeRecoveryFixture(edge);
        f.InterruptReservation();
        string journal = f.Journal.Payload;
        f.Presenter.Load = () => Task.FromResult<CareerAttributeAdvanceEditorState?>(f.Editor);
        foreach (bool confirm in new[] { false, true })
        {
            f.RestartAccountAuthority();
            await f.LoadAsync();
            string runner = f.CharacterState;
            var abandon = f.Element<Button>("abandon-reviewed");
            Require(abandon.IsVisible && abandon.IsEnabled && f.ReservationRetained
                && f.Presenter.Lookups == 0, "Opening must leave the interrupted review alone.");
            var window = new Window(f.Page);
            ((NavigationProxy)f.Page.Navigation).Inner = f.Navigation;
            using var alerts = new IssuedPageAlerts(f.Page, window, confirm: args => args.SetResult(confirm));
            await alerts.PreflightAsync();
            f.Journal.BeforeRemove = () => Require(f.Accounts.ActiveLeases == 1,
                "Abandonment must hold the original account through journal removal.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)abandon).SendClicked()));
            Require(f.CharacterState == runner && f.Accounts.ActiveLeases == 0 && f.Presenter.Dispatches == 0,
                "Abandoning a reservation must not change the runner, leak a lease or dispatch.");
            if (!confirm)
                Require(f.ReservationRetained && f.Journal.Payload == journal && f.Presenter.Lookups == 0,
                    "Keep must preserve the reservation and skip lookup.");
            else
                Require(!f.ReservationRetained && f.Journal.Payload.Length == 0
                    && f.Presenter.Lookups == 1 && f.Element<Button>("review").IsVisible,
                    "An exact clean lookup must return the chooser to fresh choices.");
        }
        Console.WriteLine($"PASS interrupted attribute review Keep and Abandon without dispatch edge={edge}");
    }

    private static async Task AttributeSupersededReviewAsync(IssuedPageUiContext ui, bool edge, bool empty)
    {
        using var f = new AttributeRecoveryFixture(edge);
        f.Journal.Payload = string.Empty;
        await f.LoadAsync();
        await f.CallAsync("OpenReviewAsync");
        Require(f.Navigation.Stack.Last() is Sr5CareerAttributeReviewPage
            && f.Store.TryRead(out _, out _), "The actual chooser did not issue a durable review.");
        Require(f.Store.TryRead(out var review, out _) && review.StandaloneReviewOwner is not null,
            "Issuance must persist the original account binding.");
        f.Navigation.Stack.RemoveAt(f.Navigation.Stack.Count - 1);
        await f.LoadAsync();
        Require(f.Element<Button>("resume").IsEnabled, "The original review cannot resume.");
        string original = f.Journal.Payload;
        f.LaterSave(empty);
        string runner = f.CharacterState;
        await f.LoadAsync();
        f.RequireDiscardOnly(edge);
        Require(!review.TryResume(f.Editor, out _, out _)
            && !f.Store.TryBeginApply(Sr5CareerAttributeCheckpointCas.From(review), out _, out _)
            && !f.Store.TryDeleteReviewed(Sr5CareerAttributeCheckpointCas.From(review), out _)
            && f.Journal.Payload == original, "A later save relaxed the original apply or delete authority.");

        foreach (bool confirm in new[] { false, true })
        {
            var window = new Window(f.Page);
            ((NavigationProxy)f.Page.Navigation).Inner = f.Navigation;
            using (var alerts = new IssuedPageAlerts(f.Page, window, confirm: args => args.SetResult(confirm)))
            {
                await alerts.PreflightAsync();
                f.Journal.BeforeRemove = () => Require(f.Accounts.ActiveLeases == 1,
                    "Discard must hold the original account lease through final CAS and removal.");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() =>
                    ((IButtonController)f.Element<Button>("abandon-reviewed")).SendClicked()));
            }
            Require(f.CharacterState == runner && f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0
                && f.Accounts.ActiveLeases == 0, "Keep/Abandon changed the runner or leaked its lease.");
            if (!confirm)
            {
                Require(f.Journal.Payload == original, "Keep rewrote the original review.");
                f.RestartAccountAuthority();
                await f.LoadAsync();
                f.RequireDiscardOnly(edge);
            }
        }
        Require(f.Journal.Payload.Length == 0 && !f.Element<Button>("resume").IsVisible
            && !f.Element<Button>("abandon-reviewed").IsVisible
            && f.Element<Button>("review").IsEnabled == !empty,
            "Discard did not restore exactly the current choices.");
        await f.CallAsync("OpenReviewAsync");
        if (empty)
            Require(f.Journal.Payload.Length == 0 && f.Navigation.Stack.Count == 1,
                "An empty current editor reused the old reviewed choice.");
        else
            Require(f.Store.TryRead(out var next, out _) && next.StandaloneReviewOwner is not null
                && next.Draft.ExpectedContentRevision == f.Editor.ContentRevision
                && next.Draft.Plan.ExpenseId != review.Draft.Plan.ExpenseId
                && next.IdempotencyKey != review.IdempotencyKey
                && f.Navigation.Stack.Last() is Sr5CareerAttributeReviewPage,
                "The fresh review did not receive a distinct transaction and current revision.");
        Require(f.CharacterState == runner && f.Presenter.Dispatches == 0, "Review creation mutated the runner.");
    }

    private static async Task AttributeAccountRecoveryAsync(bool edge, bool superseded)
    {
        using var f = new AttributeRecoveryFixture(edge);
        if (superseded) f.LaterSave();
        await f.LoadAsync();
        string original = f.Journal.Payload;
        var issuing = f.Authority;
        var retained = f.Store;
        var account = f.Accounts.Current;
        Require(!original.Contains(account.NormalizedValue, StringComparison.Ordinal), "The journal exposes the raw account.");
        f.Change("account");
        f.Refresh();
        f.RequireNoPrivateChoice();
        Require(!issuing.OwnsAccount(f.Checkpoint), "A retained authority adopted account B.");
        f.Reopen(); // Same installation GUID, workspace and revision under B.
        await f.LoadAsync();
        f.RequireNoPrivateChoice();
        Require(!f.Authority.OwnsReviewed(f.Checkpoint) && !f.Authority.OwnsCurrentRunner(f.Checkpoint)
            && !f.Store.TryBeginApply(Sr5CareerAttributeCheckpointCas.From(f.Checkpoint), out _, out _)
            && !f.Store.TryDeleteReviewed(Sr5CareerAttributeCheckpointCas.From(f.Checkpoint), out _)
            && !f.Store.TryDiscardSuperseded(f.Checkpoint, out _), "Reconstruction adopted another account's action.");
        await f.CallAsync("ResumeReviewAsync");
        await f.CallAsync("OpenReviewAsync");
        Require(f.Navigation.Stack.Count == 1 && f.Journal.Payload == original, "A foreign account replaced or opened the review.");
        bool denied = false;
        try { await new Sr5CareerAttributeCoordinator(f.Presenter, f.Authority).ResolveAsync(f.Checkpoint); }
        catch (InvalidOperationException) { denied = true; }
        Require(denied && f.Presenter.Lookups == 0, "A reconstructed foreign authority read the original account's result.");
        f.Accounts.Set(account);
        Require(!issuing.OwnsAccount(f.Checkpoint)
            && !retained.TryDeleteReviewed(Sr5CareerAttributeCheckpointCas.From(f.Checkpoint), out _)
            && !retained.TryDiscardSuperseded(f.Checkpoint, out _), "A retained authority survived A -> B -> A.");
        f.RestartAccountAuthority();
        await f.LoadAsync();
        Require(f.Authority.OwnsAccount(f.Checkpoint) && f.Journal.Payload == original,
            "Stable account identity was lost across restart.");
        if (superseded) f.RequireDiscardOnly(edge);
        else
        {
            Require(f.Element<Button>("resume").IsEnabled, "Account A could not resume after restart.");
            await f.CallAsync("ResumeReviewAsync");
            Require(f.Navigation.Stack.Last() is Sr5CareerAttributeReviewPage, "Account A could not reopen its review.");
        }
    }

    private static async Task AttributeDiscardGuardsAsync()
    {
        using var f = new AttributeRecoveryFixture(edge: true);
        string beforeReselect = f.Journal.Payload;
        Require(beforeReselect.Length > 0 && f.Authority.OwnsReviewed(f.Checkpoint),
            "The original selection must own the reviewed checkpoint.");
        ReselectCareerRunner(f.Coordinator);
        Require(!f.Authority.OwnsReviewed(f.Checkpoint)
            && !f.Store.TryDeleteReviewed(Sr5CareerAttributeCheckpointCas.From(f.Checkpoint), out _)
            && f.Journal.Payload == beforeReselect && f.Accounts.ActiveLeases == 0,
            "An old selection could delete a review at the same saved revision.");
        f.Reopen();
        Require(f.Authority.OwnsReviewed(f.Checkpoint) && f.Journal.Payload == beforeReselect,
            "A new selection must still be able to resume the same review.");

        f.LaterSave();
        var review = f.Checkpoint;
        string original = f.Journal.Payload;
        foreach (var replacement in new[]
        {
            review with { StandaloneReviewOwner = null },
            review with { StandaloneReviewOwner = new string('0', 64) },
            review with { Version = 3 },
            review with { Phase = Sr5CareerCheckpointPhase.Applying, Version = 2 },
            review with { Phase = Sr5CareerCheckpointPhase.Applied, Version = 3 },
            Sr5CareerAttributeCheckpoint.FromDraft(f.Draft with { OwnerId = Guid.NewGuid() }),
            Sr5CareerAttributeCheckpoint.FromDraft(f.Draft with { WorkspaceId = new("foreign-attribute-runner") })
        })
        {
            f.Journal.Payload = JsonSerializer.Serialize(replacement);
            await f.LoadAsync();
            Require(!f.Element<Button>("abandon-reviewed").IsVisible, "A submitted, unbound or foreign record exposed discard.");
            Refuse(replacement);
            Refuse(review);
        }
        f.Journal.Payload = original.Insert(1, "\"Phase\":1,");
        Refuse(review); // Duplicate JSON fields cannot establish exact-record authority.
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
        f.Journal.FailReadAfterRemove = true;
        Refuse(review);
        f.Journal.FailReadAfterRemove = false;
        f.Journal.BeforeRemove = () => Require(f.Accounts.ActiveLeases == 1, "Final removal lost its lease.");
        Require(f.Store.TryDiscardSuperseded(review, out _) && f.Journal.Payload.Length == 0,
            "The valid untouched review could not be discarded after the failures cleared.");

        // Missing proof is a durable lock, including at the original revision.
        using var legacy = new AttributeRecoveryFixture();
        legacy.Journal.Payload = JsonSerializer.Serialize(legacy.Checkpoint with { StandaloneReviewOwner = null });
        string unbound = legacy.Journal.Payload;
        legacy.Reopen();
        await legacy.LoadAsync();
        legacy.RequireNoPrivateChoice();
        Require(legacy.Store.TryRead(out var old, out _) && old.IsStructurallyValid()
            && !legacy.Authority.OwnsReviewed(old) && !legacy.Store.TryDeleteReviewed(Sr5CareerAttributeCheckpointCas.From(old), out _)
            && legacy.Journal.Payload == unbound, "Legacy data was invalidated, adopted or silently discarded.");
        // The separate Training authority remains responsible for its linked unbound records.
        var training = legacy.CreateAuthority(legacy.Editor, standalone: false);
        Require(training.OwnsReviewed(old) && !training.CanDiscardSuperseded(old),
            "Standalone recovery changed Training's existing custody or granted it stale discard.");
        legacy.Journal.Payload = JsonSerializer.Serialize(legacy.Checkpoint);
        legacy.Reopen(missingAccount: true);
        await legacy.LoadAsync();
        legacy.RequireNoPrivateChoice();
        Require(legacy.Authority.CurrentOwnerId == Guid.Empty && !legacy.Authority.OwnsAccount(legacy.Checkpoint),
            "An absent account authority was treated as today's owner.");

        void Refuse(Sr5CareerAttributeCheckpoint expected)
        {
            string before = f.Journal.Payload;
            Require(!f.Store.TryDiscardSuperseded(expected, out _) && f.Journal.Payload == before
                && f.Accounts.ActiveLeases == 0, "Denied discard changed the journal or leaked its lease.");
        }
    }

    private static async Task AttributeDiscardConfirmationAsync()
    {
        foreach (string change in new[] { "owner", "runner", "account", "aba", "revision", "dirty", "error",
            "reselect", "reselect-on-lease",
            "departed", "returned", "covered", "checkpoint", "binding", "reload", "lease", "mutation", "delete" })
        {
            using var f = new AttributeRecoveryFixture(edge: true);
            f.LaterSave();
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
            string runner = f.CharacterState;
            answer.SetResult(true);
            await pending;
            Require(f.Journal.Payload == journal && f.CharacterState == runner
                && f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0 && f.Accounts.ActiveLeases == 0,
                $"Confirmation after {change} deleted a changed review or mutated the runner.");
            if (change is "reselect" or "reselect-on-lease")
            {
                f.BeforeLease = null;
                Require(!f.Store.TryDiscardSuperseded(f.Checkpoint, out _) && f.Journal.Payload == journal,
                    "The obsolete chooser could still discard the original review.");
                f.Reopen();
                await f.LoadAsync();
                Require(f.Store.TryDiscardSuperseded(f.Checkpoint, out _) && f.Journal.Payload.Length == 0
                    && f.Accounts.ActiveLeases == 0 && f.CharacterState == runner,
                    "The current chooser could not discard just the original review after reselection.");
            }
        }
    }

    private static async Task AttributeSubmittedRecoveryAsync(bool edge, Sr5CareerCheckpointPhase phase)
    {
        using var f = new AttributeRecoveryFixture(edge, phase);
        f.LaterSave(saved: true);
        string retained = f.Journal.Payload;
        f.Change("account");
        f.Reopen();
        await f.LoadAsync();
        f.RequireNoPrivateChoice();
        await f.CallAsync("ResolveCheckpointAsync");
        Require(f.Presenter.Lookups == 0 && f.Journal.Payload == retained,
            "A reconstructed foreign authority adopted a submitted operation.");
        f.Change("return-account");
        f.RestartAccountAuthority();
        await f.LoadAsync();
        string original = f.Journal.Payload;
        Require(f.Element<Button>("resolve-outcome").IsEnabled && !f.Element<Button>("abandon-reviewed").IsVisible
            && !f.Store.TryDiscardSuperseded(f.Checkpoint, out _), "A submitted advancement exposed discard.");
        await f.CallAsync("ResolveCheckpointAsync"); // Unavailable lookup keeps the original transaction locked.
        Require(f.Journal.Payload == original && f.Presenter.Dispatches == 0,
            "An uncertain outcome was discarded or resubmitted.");
        f.Presenter.Load = () => Task.FromResult<CareerAttributeAdvanceEditorState?>(f.Editor);
        await f.CallAsync("ResolveCheckpointAsync");
        Require(f.Navigation.Stack.Last() is Sr5CareerAttributeReceiptPage
            && f.Store.TryRead(out var applied, out _) && applied.Phase == Sr5CareerCheckpointPhase.Applied
            && applied.MatchesActionDraft(f.Draft) && applied.StandaloneReviewOwner == f.Checkpoint.StandaloneReviewOwner
            && f.Presenter.Dispatches == 0, "Later-save recovery lost the original saved result or replayed it.");
        if (phase == Sr5CareerCheckpointPhase.Applied)
            Require(f.Journal.Payload == original, "Opening an Applied receipt rewrote its journal.");

        using var unsaved = new AttributeRecoveryFixture(edge, Sr5CareerCheckpointPhase.Applying, originalRevision: true);
        await unsaved.LoadAsync();
        unsaved.Presenter.Load = () => Task.FromResult<CareerAttributeAdvanceEditorState?>(unsaved.Editor);
        await unsaved.CallAsync("ResolveCheckpointAsync");
        Require(unsaved.Store.TryRead(out var reviewed, out _) && reviewed.Version == 3
            && reviewed.Phase == Sr5CareerCheckpointPhase.Reviewed && unsaved.Element<Button>("resume").IsEnabled,
            "Exact not-applied recovery stopped being resumable.");
        string journal = unsaved.Journal.Payload;
        unsaved.LaterSave();
        await unsaved.LoadAsync();
        Require(!unsaved.Element<Button>("abandon-reviewed").IsVisible
            && !unsaved.Store.TryDiscardSuperseded(reviewed, out _) && unsaved.Journal.Payload == journal,
            "Verified not-applied recovery gained the untouched-review discard permission.");
    }

    private static async Task AttributeLateLookupAsync()
    {
        foreach (string change in new[] { "account", "aba", "departed", "returned", "reload" })
        {
            using var f = new AttributeRecoveryFixture(edge: true, Sr5CareerCheckpointPhase.Applying);
            f.LaterSave(saved: true);
            await f.LoadAsync();
            var response = new TaskCompletionSource<CareerAttributeAdvanceEditorState?>(TaskCreationOptions.RunContinuationsAsynchronously);
            f.Presenter.Load = () => response.Task;
            Task pending = f.CallAsync("ResolveCheckpointAsync");
            if (change == "reload") await f.LoadAsync(); else f.Change(change);
            string journal = f.Journal.Payload;
            response.SetResult(f.Editor);
            await pending;
            Require(f.Navigation.Stack.Count == 1 && f.Journal.Payload == journal && f.Presenter.Dispatches == 0,
                $"A late {change} lookup disclosed or rewrote the original action.");
        }
    }

    private static async Task AttributeRetainedWizardActionAsync(IssuedPageUiContext ui, bool edge)
    {
        foreach (string actionId in new[] { "review", "resume", "resolve-outcome" })
        {
            using var f = new AttributeRecoveryFixture(edge,
                actionId == "resolve-outcome" ? Sr5CareerCheckpointPhase.Applying : Sr5CareerCheckpointPhase.Reviewed);
            if (actionId == "review") f.Journal.Payload = string.Empty;
            f.Presenter.Load = () => Task.FromResult<CareerAttributeAdvanceEditorState?>(f.Editor);
            List<Page> stack = [f.Page];
            List<Page> modals = [];
            int pushes = 0;
            ((NavigationProxy)f.Page.Navigation).Inner = ResourcesDisclosureDependencyProxy.Create<INavigation>((method, args) =>
            {
                if (method == "get_NavigationStack") return stack;
                if (method == "get_ModalStack") return modals;
                if (method == "PushAsync")
                {
                    pushes++;
                    stack.Add((Page)args![0]!);
                    return Task.CompletedTask;
                }
                throw new InvalidOperationException("Unexpected attribute wizard navigation: " + method);
            });
            await f.LoadAsync();
            var action = f.Element<Button>(actionId);
            string journal = f.Journal.Payload;
            string runner = f.CharacterState;
            foreach (string hidden in new[] { "departed", "covered", "modal" })
            {
                Require(action.IsVisible && action.IsEnabled, "The active attribute wizard action must be usable.");
                if (hidden == "departed") AttributeRecoveryFixture.Depart(f.Page);
                else if (hidden == "covered") stack.Add(new ContentPage());
                else modals.Add(new ContentPage());
                int depth = stack.Count;
                // Retain the same runner, page and callback while another surface owns input.
                action.IsEnabled = true;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)action).SendClicked()));
                Require(f.Presenter.Lookups == 0 && f.Presenter.Dispatches == 0
                    && f.Journal.Payload == journal && f.CharacterState == runner
                    && pushes == 0 && stack.Count == depth,
                    $"A retained wizard {actionId} changed the checkpoint, runner or navigation while {hidden} (edge={edge}).");
                if (hidden == "departed") AttributeRecoveryFixture.Admit(f.Page);
                else if (hidden == "covered") stack.RemoveAt(stack.Count - 1);
                else modals.Clear();
                await f.LoadAsync();
                Require(action.IsVisible && action.IsEnabled, "A hidden callback consumed the returned wizard action.");
            }
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)action).SendClicked()));
            Require(pushes == 1 && stack.Count == 2 && f.CharacterState == runner && f.Presenter.Dispatches == 0,
                "The returned attribute wizard action must still navigate without dispatching advancement.");
            if (actionId == "resolve-outcome")
                Require(f.Presenter.Lookups == 1 && stack.Last() is Sr5CareerAttributeReceiptPage
                    && f.Store.TryRead(out var applied, out _) && applied.Phase == Sr5CareerCheckpointPhase.Applied,
                    "The returned result check must still recover the saved receipt.");
            else
                Require(f.Presenter.Lookups == 0 && stack.Last() is Sr5CareerAttributeReviewPage
                    && f.Store.TryRead(out var reviewed, out _) && reviewed.Phase == Sr5CareerCheckpointPhase.Reviewed
                    && (actionId != "resume" || f.Journal.Payload == journal),
                    "The returned chooser must still create or resume its reviewed checkpoint.");
        }
    }

    private static async Task AttributeRetainedActionAsync(IssuedPageUiContext ui, bool edge, bool receipt)
    {
        using var f = new AttributeRecoveryFixture(edge,
            receipt ? Sr5CareerCheckpointPhase.Applied : Sr5CareerCheckpointPhase.Reviewed);
        NativePageBase page = receipt
            ? new Sr5CareerAttributeReceiptPage(f.Coordinator, f.Receipt, f.Checkpoint, f.Store, f.Authority)
            : new Sr5CareerAttributeReviewPage(f.Coordinator, f.Draft, f.Checkpoint,
                new(f.Presenter, f.Authority), f.Store, f.Authority);
        List<Page> stack = [page];
        List<Page> modals = [];
        int rootPops = 0;
        ((NavigationProxy)page.Navigation).Inner = ResourcesDisclosureDependencyProxy.Create<INavigation>((method, _) =>
        {
            if (method == "get_NavigationStack") return stack;
            if (method == "get_ModalStack") return modals;
            if (method == "PopToRootAsync") { rootPops++; return Task.CompletedTask; }
            throw new InvalidOperationException("Unexpected attribute action navigation: " + method);
        });
        AttributeRecoveryFixture.Admit(page);
        await AttributePageCallAsync(page, "PrepareForAppearanceRefreshAsync", CancellationToken.None);
        var action = AttributePageElement<Button>(page, receipt ? "receipt-acknowledge" : "apply");
        string journal = f.Journal.Payload;
        string runner = f.CharacterState;
        foreach (string hidden in new[] { "departed", "covered", "modal" })
        {
            Require(action.IsEnabled, "The active attribute action must be usable before departure.");
            if (hidden == "departed") AttributeRecoveryFixture.Depart(page);
            else if (hidden == "covered") stack.Add(new ContentPage());
            else modals.Add(new ContentPage());
            // Exercise a retained callback even when departure disabled its control.
            action.IsEnabled = true;
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)action).SendClicked()));
            Require(f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0
                && f.Journal.Payload == journal && f.CharacterState == runner && rootPops == 0,
                $"A retained attribute action changed the checkpoint or runner while {hidden} (edge={edge}, receipt={receipt}).");
            if (!receipt)
                Require((int)typeof(Sr5CareerAttributeReviewPage)
                    .GetField("_attempted", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)! == 0,
                    "A hidden Confirm consumed the attribute attempt before action admission.");
            if (hidden == "departed") AttributeRecoveryFixture.Admit(page);
            else if (hidden == "covered") stack.RemoveAt(stack.Count - 1);
            else modals.Clear();
            await AttributePageCallAsync(page, "PrepareForAppearanceRefreshAsync", CancellationToken.None);
            Require(action.IsEnabled, "A hidden callback consumed the active attribute action.");
        }
        try
        {
            if (receipt)
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)action).SendClicked()));
                Require(f.Journal.Payload.Length == 0 && rootPops == 1
                    && f.Presenter.Dispatches == 0 && f.CharacterState == runner,
                    "The active Continue must clear the exact receipt without dispatching advancement.");
            }
            else
            {
                var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                f.Presenter.HeldSave = () => { entered.TrySetResult(); return release.Task; };
                Task click = ui.BeginAsyncVoid(() => ((IButtonController)action).SendClicked());
                try
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    Require(f.Presenter.Dispatches == 1, "The active Confirm must still admit its save.");
                }
                finally
                {
                    AttributeRecoveryFixture.Depart(page);
                    release.TrySetResult(false);
                    await JoinIssuedPageAsync(click);
                }
                Require(f.Presenter.Dispatches == 1 && f.Journal.Payload.Length != 0,
                    "An admitted save must finish after departure and retain its unresolved checkpoint.");
            }
        }
        finally { AttributeRecoveryFixture.Depart(page); }
    }

    private static async Task AttributeSavingFeedbackAsync(IssuedPageUiContext ui, bool edge)
    {
        using var f = new AttributeRecoveryFixture(edge);
        var page = new Sr5CareerAttributeReviewPage(f.Coordinator, f.Draft, f.Checkpoint,
            new(f.Presenter, f.Authority), f.Store, f.Authority);
        ((NavigationProxy)page.Navigation).Inner = new ResultCheckNavigation(page);
        AttributeRecoveryFixture.Admit(page);
        await AttributePageCallAsync(page, "PrepareForAppearanceRefreshAsync", CancellationToken.None);
        var action = AttributePageElement<Button>(page, "apply");
        var status = AttributePageElement<Label>(page, "apply-status");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Presenter.HeldSave = () => { entered.TrySetResult(); return release.Task; };
        Require(action.IsEnabled, "The original reviewed advancement is unavailable.");
        Task click = ui.BeginAsyncVoid(() => ((IButtonController)action).SendClicked());
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Require(!action.IsEnabled && status.Text == Sr5CareerFlowStrings.Text(
                    "Saving attribute advancement and Karma expense. Please wait for the saved result."),
                "An admitted attribute save displayed a stale preview warning.");
            ((IButtonController)action).SendClicked();
            Require(f.Presenter.Dispatches == 1, "Tapping confirm twice repeated an attribute save.");
        }
        finally
        {
            AttributeRecoveryFixture.Depart(page);
            release.TrySetResult(false);
            await JoinIssuedPageAsync(click);
        }
        Require(f.Presenter.Dispatches == 1 && f.Journal.Payload.Length != 0,
            "An uncertain attribute save was replayed or forgotten on departure.");
    }

    private static async Task AttributePrivatePageAsync(IssuedPageUiContext ui, bool edge, bool receipt, bool busy)
    {
        using var f = new AttributeRecoveryFixture(edge,
            receipt ? Sr5CareerCheckpointPhase.Applied : Sr5CareerCheckpointPhase.Reviewed);
        string kind = receipt ? "receipt" : "review";
        string actionId = receipt ? "receipt-acknowledge" : "apply";
        NativePageBase CreatePage()
        {
            NativePageBase created = receipt
                ? new Sr5CareerAttributeReceiptPage(f.Coordinator, f.Receipt, f.Checkpoint, f.Store, f.Authority)
                : new Sr5CareerAttributeReviewPage(f.Coordinator, f.Draft, f.Checkpoint, new(f.Presenter, f.Authority), f.Store, f.Authority);
            Require(AttributePageElement<View>(created, kind + "-summary").IsVisible,
                "Technical details mode removed the attribute summary or its automation identity.");
            return created;
        }
        if (!busy)
        {
            string retainedJournal = f.Journal.Payload;
            string retainedRunner = f.CharacterState;
            string[] expectedValues =
            [
                receipt ? f.Receipt.Identity.Abbreviation : f.Draft.Quote.DisplayName,
                $"{f.Draft.Quote.EffectiveValue} → {f.Draft.Quote.TargetValue}",
                receipt ? $"{f.Receipt.CharacterKarmaBefore} → {f.Receipt.CharacterKarmaAfter}"
                    : $"{f.Draft.Quote.AvailableKarma} → {f.Draft.Plan.SavedCharacterKarma}",
                (receipt ? f.Receipt.ExpenseAmount : f.Draft.Quote.KarmaCost).ToString(CultureInfo.InvariantCulture)
            ];
            if (edge)
                expectedValues = [.. expectedValues, $"{f.Draft.Quote.BurnedEdgePoints} → {f.Draft.Plan.SavedBurnedEdgePoints}"];
            // This helper also enumerates hidden elements, rejecting the former empty details wrapper.
            RequireCareerDetailsModes(CreatePage, "sr5-career-attribute-" + kind + "-details",
                "sr5-career-attribute-" + actionId,
                (receipt ? f.Receipt.TransactionId : f.Draft.Plan.ExpenseId).ToString("D"), expectedValues);
            Require(f.Journal.Payload == retainedJournal && f.CharacterState == retainedRunner
                && f.Presenter.Dispatches == 0 && f.Presenter.Lookups == 0,
                "Attribute disclosure changed the runner or checkpoint, dispatched advancement or looked up recovery.");
        }
        NativePageBase page = CreatePage();
        var navigation = new ResultCheckNavigation(page);
        ((NavigationProxy)page.Navigation).Inner = navigation;
        AttributeRecoveryFixture.Admit(page);
        await AttributePageCallAsync(page, "PrepareForAppearanceRefreshAsync", CancellationToken.None);
        var summary = AttributePageElement<View>(page, kind + "-summary");
        var details = AttributePageElement<View>(page, kind + "-details");
        var action = AttributePageElement<Button>(page, actionId);
        Require(summary.IsVisible && details.IsVisible && action.IsEnabled, "The issuing account cannot see its private page.");
        ((IButtonController)AttributePageElement<Button>(page, kind + "-details-toggle")).SendClicked();
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task work = busy
            ? (Task)typeof(NativePageBase).GetMethod("RunAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(page, [new Func<Task>(() => hold.Task)])!
            : Task.CompletedTask;
        string journal = f.Journal.Payload;
        f.Change("account");
        f.NotifyChanged(); // Must bypass the base page's pending-action refresh guard.
        await ui.DrainDispatchedAsyncVoidAsync();
        Require(!summary.IsVisible && !details.IsVisible && !action.IsEnabled,
            $"A retained {kind} page disclosed Karma/Burned Edge details after switching accounts (busy={busy}).");
        hold.TrySetResult();
        await work.WaitAsync(TimeSpan.FromSeconds(10));
        f.Change("return-account");
        f.NotifyChanged();
        await ui.DrainDispatchedAsyncVoidAsync();
        Require(!summary.IsVisible && !details.IsVisible && !action.IsEnabled && f.Journal.Payload == journal
            && f.Presenter.Dispatches == 0, "A retained private page revived after A -> B -> A.");
        AttributeRecoveryFixture.Depart(page);
    }

    private static T AttributePageElement<T>(Element page, string suffix) where T : Element
        => IssuedElements(page).OfType<T>().Single(row => row.AutomationId == "sr5-career-attribute-" + suffix);

    private static Task AttributePageCallAsync(NativePageBase page, string method, params object[] args)
        => ((Task)page.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(page, args)!).WaitAsync(TimeSpan.FromSeconds(10));

    private sealed class AttributeRecoveryFixture : IDisposable
    {
        private readonly PageFixture _host = new(staleCatalog: false, withShellState: true);
        public readonly AttributeRecoveryBackend Journal = new();
        private readonly AttributeRecoveryBackend _custody = new();
        private readonly AttributeRecoveryOwner _owner = new();
        private static readonly OwnerScope OriginalAccount = new("attribute-review-owner");
        public ControlledLinkedOwner Accounts { get; private set; } = new();
        public bool DenyLease;
        public readonly Sr5CareerAttributeDraft Draft;
        public readonly Sr5CareerAttributeCheckpoint Checkpoint;
        public readonly CharacterCareerAttributeAdvanceReceipt Receipt;
        public CareerAttributeAdvanceEditorState Editor { get; private set; }
        public Sr5CareerAttributeCheckpointStore Store { get; private set; } = null!;
        public Sr5CareerAttributeLiveCheckpointAuthority Authority { get; private set; } = null!;
        public readonly AttributeRecoveryPresenter Presenter;
        public Sr5CareerAttributeWizardPage Page { get; private set; } = null!;
        public ResultCheckNavigation Navigation { get; private set; } = null!;
        public RunnerSessionCoordinator Coordinator => _host.Coordinator;
        public Action? BeforeLease { get; set; }
        public string CharacterState => JsonSerializer.Serialize(_host.State);

        public AttributeRecoveryFixture(bool edge = false, Sr5CareerCheckpointPhase phase = Sr5CareerCheckpointPhase.Reviewed,
            bool originalRevision = false)
        {
            Accounts.Set(OriginalAccount);
            var quote = AttributeRecoveryQuote(edge);
            CareerAttributeAdvanceEditorState original = new(WorkspaceId, 41, [quote], 0, [], 0);
            Require(Sr5CareerAttributeDraft.TryCreate(original, quote, _owner.CurrentOwnerId, Guid.NewGuid(),
                new DateTime(2080, 5, 17, 20, 30, 0), out Draft, out var blocker), blocker);
            Require(!edge || Draft.Quote.RepairsBurnedEdge, "The fixture must exercise actual Burned Edge repair.");
            Require(CharacterCareerAttributeAdvanceRules.TryCreateReceipt(Draft.Plan.ExpenseId, quote, Draft.Plan,
                Draft.Plan.SavedAttributeKarmaPoints, Draft.Plan.SavedCharacterKarma, Draft.Plan.SavedBurnedEdgePoints,
                true, out Receipt), "Attribute receipt fixture rejected.");
            var issuing = CreateAuthority(original);
            var seed = new Sr5CareerAttributeCheckpointStore(Journal, issuing, new Sr5CareerMutationOwnerStore(_custody));
            Require(seed.TryCreate(issuing.BindStandaloneReview(Sr5CareerAttributeCheckpoint.FromDraft(Draft)),
                out var checkpoint, out blocker), blocker);
            if (phase != Sr5CareerCheckpointPhase.Reviewed)
                Require(seed.TryBeginApply(Sr5CareerAttributeCheckpointCas.From(checkpoint), out checkpoint, out blocker), blocker);
            Editor = phase == Sr5CareerCheckpointPhase.Reviewed || originalRevision ? original : SavedEditor(42);
            SetRevision(Editor.ContentRevision);
            if (phase == Sr5CareerCheckpointPhase.Applied)
            {
                var resolution = Sr5CareerAttributeCoordinator.Resolve(checkpoint, Binding(), Editor);
                Require(seed.TryRecordAuthoritativeResolution(Sr5CareerAttributeCheckpointCas.From(checkpoint),
                    resolution, out checkpoint, out blocker), blocker);
            }
            Checkpoint = checkpoint;
            Presenter = new(Binding);
            OpenPage();
        }

        public Sr5CareerAttributeLiveCheckpointAuthority CreateAuthority(CareerAttributeAdvanceEditorState editor,
            bool standalone = true, bool missingAccount = false)
        {
            OwnerContextStamp? account = missingAccount ? null : Accounts.Capture();
            return new(_owner, editor, Binding, account: account,
                acquireOwner: () =>
                {
                    BeforeLease?.Invoke();
                    return !DenyLease && account is { } stamp && Accounts.TryAcquire(stamp, out var lease) ? lease : null;
                },
                isAccountCurrent: () => account is not null && Accounts.Capture() == account, standaloneReview: standalone,
                selectionGeneration: () => Coordinator.RunnerSelectionGeneration);
        }

        private void OpenPage(bool missingAccount = false)
        {
            Authority = CreateAuthority(Editor, missingAccount: missingAccount);
            Store = new(Journal, Authority, new Sr5CareerMutationOwnerStore(_custody));
            Page = new(Coordinator, Editor, new(Presenter, Authority), Store, Authority);
            Navigation = new(Page);
            ((NavigationProxy)Page.Navigation).Inner = Navigation;
            Admit(Page);
        }

        public void Reopen(bool missingAccount = false) { Depart(Page); OpenPage(missingAccount); }
        public void RestartAccountAuthority()
        {
            var account = Accounts.Current;
            Accounts = new();
            Accounts.Set(account);
            Reopen();
        }
        public void PrependChoice(CharacterCareerAttributeAdvanceQuote quote)
        {
            Editor = Editor with { Attributes = [quote, .. Editor.Attributes] };
            Reopen();
        }
        public void LaterSave(bool empty = false, bool saved = false)
        {
            Depart(Page);
            Editor = saved ? SavedEditor(43) : new(WorkspaceId, 43, empty ? [] : [Draft.Quote], 0, [], 0);
            SetRevision(43);
            OpenPage();
        }
        private CareerAttributeAdvanceEditorState SavedEditor(long revision)
            => new(WorkspaceId, revision, [AttributeRecoveryQuote(Draft.Quote.RepairsBurnedEdge, Draft,
                revision == 42 ? Draft.Plan.SavedCharacterKarma : 19)], 0, [Receipt], 0);
        private Sr5CareerRunnerBinding Binding() => new RunnerSessionSr5CareerAttributePresenter(Coordinator).Binding;
        private void SetRevision(long revision)
        {
            var saved = _host.State.ActiveWorkspace! with { ContentRevision = revision, SavedRevision = revision };
            _host.State = _host.State with { OpenWorkspaces = [saved], Session = new(WorkspaceId, [saved], [WorkspaceId]) };
        }
        public T Element<T>(string suffix) where T : Element => AttributePageElement<T>(Page, suffix);
        public Task LoadAsync() => CallAsync("LoadRecoveryCheckpointAsync", CancellationToken.None);
        public Task CallAsync(string method, params object[] args) => AttributePageCallAsync(Page, method, args);
        public void Refresh() => Page.GetType().GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Page, null);
        public void NotifyChanged() => typeof(RunnerSessionCoordinator).GetMethod("NotifyChanged",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Coordinator, null);
        public void RequireNoPrivateChoice()
        {
            Require(!Element<Button>("review").IsVisible && !Element<Button>("resume").IsVisible
                && !Element<Button>("abandon-reviewed").IsVisible && !Element<Button>("resolve-outcome").IsVisible
                && string.IsNullOrEmpty(Element<Label>("pending-summary").Text)
                && string.IsNullOrEmpty(Element<Label>("pending-burned-edge").Text)
                && string.IsNullOrEmpty(Element<Label>("rating").Text) && string.IsNullOrEmpty(Element<Label>("cost").Text),
                "A foreign or unbound review exposed private details or an action.");
        }
        public void RequireDiscardOnly(bool edge)
        {
            Require(Element<Button>("abandon-reviewed").IsVisible && Element<Button>("abandon-reviewed").IsEnabled
                && !Element<Button>("resume").IsVisible && !Element<Button>("review").IsVisible
                && !Element<Button>("resolve-outcome").IsVisible
                && Element<Label>("pending-summary").Text.Contains(Draft.Quote.DisplayName, StringComparison.Ordinal)
                && Element<Label>("pending-burned-edge").IsVisible == edge
                && !Element<Label>("live-balance").IsVisible,
                "A superseded unsubmitted review must offer only explicit discard and its original summary.");
        }
        public bool ReservationRetained => _custody.Payload.Length > 0;
        public void InterruptReservation()
        {
            var owner = new Sr5CareerMutationOwner(Sr5CareerMutationOwner.CurrentSchemaVersion,
                Sr5CareerMutationDomains.AttributeAdvance, Draft.WorkspaceId.Value, Draft.OwnerId,
                Draft.Plan.ExpenseId, Checkpoint.Version + 1, Draft.ExpectedContentRevision, Checkpoint.IdempotencyKey);
            Require(!new Sr5CareerMutationOwnerStore(_custody).TryBegin(owner,
                () => throw new IOException("Simulate interruption before Applying"), out _) && ReservationRetained,
                "Expected an interrupted reservation.");
        }

        public void SetMutationOwner(bool owned)
            => _custody.Payload = owned ? JsonSerializer.Serialize(new Sr5CareerMutationOwner(
                Sr5CareerMutationOwner.CurrentSchemaVersion, Sr5CareerMutationDomains.AttributeAdvance,
                Draft.WorkspaceId.Value, Draft.OwnerId, Guid.NewGuid(), 2,
                Draft.ExpectedContentRevision, Draft.ActionPlan.IdempotencyKey)) : string.Empty;
        public void Change(string change)
        {
            switch (change)
            {
                case "owner": _owner.CurrentOwnerId = Guid.NewGuid(); break;
                case "runner": _host.State = _host.State with { WorkspaceId = new("other-attribute-runner") }; break;
                case "revision": SetRevision(44); break;
                case "account": Accounts.Set(new OwnerScope("other-attribute-owner")); break;
                case "return-account": Accounts.Set(OriginalAccount); break;
                case "aba": Accounts.Set(new OwnerScope("other-attribute-owner")); Accounts.Set(OriginalAccount); break;
                case "dirty":
                    var dirty = _host.State.ActiveWorkspace! with { ContentRevision = 44, SavedRevision = 43 };
                    _host.State = _host.State with { OpenWorkspaces = [dirty], Session = new(WorkspaceId, [dirty], [WorkspaceId]) };
                    break;
                case "error": _host.State = _host.State with { Error = "Synthetic save failure" }; break;
                case "departed": Depart(Page); break;
                case "returned": Depart(Page); Admit(Page); break;
                case "covered": Navigation.Stack.Add(new ContentPage()); break;
                default: throw new InvalidOperationException(change);
            }
        }
        public static void Admit(NativePageBase page)
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var generation = typeof(NativePageBase).GetField("_appearanceGeneration", flags)!;
            generation.SetValue(page, (long)generation.GetValue(page)! + 1);
            typeof(NativePageBase).GetField("_subscribed", flags)!.SetValue(page, 1);
        }
        public static void Depart(NativePageBase page)
            => page.GetType().GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
        public void Dispose() { Depart(Page); _host.Dispose(); }
    }

    private static CharacterCareerAttributeAdvanceQuote AttributeRecoveryQuote(bool edge, Sr5CareerAttributeDraft? saved = null,
        int karma = 50, (bool Mystic, bool Split)? magic = null)
    {
        CharacterCareerAttributeAdvanceInput input = new(
            new CharacterCareerAttributeIdentity(edge ? "EDG" : "BOD",
                edge ? CharacterCareerAttributeKind.Edge : CharacterCareerAttributeKind.Normal),
            Created: true, RulesetId: CharacterCareerAttributeAdvanceRules.RulesetId, DisplayName: edge ? "Edge" : "Body",
            BasePoints: 1, KarmaPoints: saved?.Plan.SavedAttributeKarmaPoints ?? (edge ? 2 : 1),
            EffectiveValue: saved?.Quote.TargetValue ?? 2, NaturalMaximum: 6, MetatypeMinimum: 1,
            AvailableKarma: karma, MagicEnabled: true, MysticAdept: false, MysticAdeptSecondMagicAttributeEnabled: false,
            ResonanceEnabled: true, BurnedEdgePoints: saved?.Plan.SavedBurnedEdgePoints ?? (edge ? 1 : 0),
            Settings: new CharacterCareerAttributeAdvanceSettings(5, AlternateMetatypeAttributeKarma: false), Modifiers: [],
            RawSourceState: saved is null ? "attribute-before" : "attribute-after", RawRuleState: "sr5-attribute-settings")
        { BurnedEdgeRepairValue = edge && saved is null ? 3 : null };
        if (magic is { } talent)
            input = input with
            {
                Identity = new("MAGAdept", CharacterCareerAttributeKind.Magic),
                DisplayName = "MAGAdept",
                MysticAdept = talent.Mystic,
                MysticAdeptSecondMagicAttributeEnabled = talent.Split
            };
        Require(CharacterCareerAttributeAdvanceRules.TryCreateQuote(input, out var quote), "Attribute quote fixture rejected.");
        return quote;
    }

    private sealed class AttributeRecoveryOwner : ISr5CareerCheckpointOwnerAuthority
    {
        public Guid CurrentOwnerId { get; set; } = OwnerId;
    }
    private sealed class AttributeRecoveryBackend : ISr5CareerCheckpointBackend
    {
        public string Payload = string.Empty;
        public Action? BeforeRemove;
        public bool FailRemove;
        public bool RetainOnRemove;
        public bool FailReadAfterRemove;
        private bool _removed;
        public string Read()
        {
            bool removed = _removed;
            _removed = false;
            if (removed && FailReadAfterRemove) throw new IOException("Synthetic readback failure");
            return Payload;
        }
        public void Write(string payload) { Payload = payload; _removed = false; }
        public void Remove()
        {
            BeforeRemove?.Invoke();
            if (FailRemove) throw new IOException("Synthetic deletion failure");
            if (!RetainOnRemove) Payload = string.Empty;
            _removed = true;
        }
    }
    private sealed class AttributeRecoveryPresenter(Func<Sr5CareerRunnerBinding> binding) : ISr5CareerAttributePresenter
    {
        public int Dispatches;
        public Func<Task<bool>>? HeldSave;
        public int Lookups;
        public Func<Task<CareerAttributeAdvanceEditorState?>> Load = () => Task.FromResult<CareerAttributeAdvanceEditorState?>(null);
        public Sr5CareerRunnerBinding Binding => binding();
        public Task<CareerAttributeAdvanceEditorState?> LoadAttributesAsync(CancellationToken token) { Lookups++; return Load(); }
        public Task<bool> ApplyAndSaveAsync(CareerAttributeAdvanceRequest request, CancellationToken token)
        {
            Dispatches++;
            return HeldSave?.Invoke() ?? throw new InvalidOperationException("Recovery must never dispatch advancement.");
        }
    }
}
