using System.Globalization;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCareerFocusWaitFeedbackAsync(string contentRoot)
    {
        var priorCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            using var ui = new IssuedPageUiContext();
            await ui.RunAsync(async () =>
            {
                foreach (bool cancel in new[] { false, true })
                {
                    using var release = new ManualResetEventSlim();
                    using var listRelease = new ManualResetEventSlim();
                    var service = new WaitingFocusService(release) { ListRelease = listRelease };
                    await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true, focusBonding: service);
                    await runtime.Coordinator.InitializeAsync();
                    await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                    await runtime.LoadRunnerAsync("""
                        <character><name>Focus feedback fixture</name><gameedition>SR5</gameedition>
                        <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings>
                        <metatype>Human</metatype><buildmethod>Priority</buildmethod>
                        <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                        <created>True</created><karma>100</karma><nuyen>1000</nuyen>
                        <attributes><attribute><name>EDG</name><base>4</base><karma>0</karma><totalvalue>4</totalvalue></attribute></attributes>
                        <newskills><skills/></newskills><contacts/><expenses/><improvements/>
                        <notes>Retain unrelated data</notes></character>
                        """);
                    await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                    var entry = runtime.Coordinator.CaptureCareerSocialEntry()
                        ?? throw new InvalidOperationException("SETUP: saved Career runner was not admitted.");
                    var page = new CareerFocusBondingPage(runtime.Coordinator, entry);
                    var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
                    void RequireLoading()
                    {
                        Require(body.Children.Count == 3
                            && body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-focus-bonding-loading"
                                && x.IsVisible && x.Text == Sr5CareerFlowStrings.Text("Loading…"))
                            && body.Children.OfType<ActivityIndicator>().SingleOrDefault() is { IsVisible: true, IsRunning: true }
                            && !body.Children.Any(x => x is Button or Picker),
                            "Focus catalog loading must show localized feedback and activity without old content or actions.");
                    }
                    RequireLoading();
                    var root = new ContentPage();
                    var navigation = new NavigationPage(root);
                    await navigation.PushAsync(page, false);
                    var window = new Window(navigation);
                    Task? waiting = null;
                    Task? loading = null;
                    const string stopId = "sr5-career-focus-bonding-stop";
                    Button? FindStop() => body.Children.OfType<Button>().SingleOrDefault(x => x.AutomationId == stopId);
                    try
                    {
                        loading = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                        await service.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        Require(!loading.IsCompleted, "The initial focus catalog read was not held.");
                        RequireLoading();
                        listRelease.Set();
                        await JoinIssuedPageAsync(loading);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(!body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-focus-bonding-loading")
                            && !body.Children.OfType<ActivityIndicator>().Any(x => x.IsVisible && x.IsRunning),
                            "Focus loading feedback remained after the initial catalog read.");
                        var oldPickers = body.Children.OfType<Picker>().ToArray();
                        foreach (var picker in oldPickers.Where(x => x.IsEnabled)) picker.SelectedIndex = 0;
                        var oldAction = body.Children.OfType<Button>()
                            .Single(x => x.AutomationId == "focus-bonding-review-" + service.Focus.ToString("N"));
                        IssuedPageLifecycle(page, "OnDisappearing");
                        listRelease.Reset();
                        service.ListEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                        loading = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                        RequireLoading();
                        await service.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        ((IButtonController)oldAction).SendClicked();
                        Require(service.PreviewCalls == 0 && oldPickers.All(x => !body.Children.Contains(x)),
                            "Focus re-entry retained old choices or admitted an old review callback.");
                        RequireLoading();
                        if (cancel)
                        {
                            IssuedPageLifecycle(page, "OnDisappearing");
                            var departedBody = body.Children.ToArray();
                            listRelease.Set();
                            await JoinIssuedPageAsync(loading);
                            await ui.DrainDispatchedAsyncVoidAsync();
                            Require(body.Children.SequenceEqual(departedBody), "A departed focus catalog read rendered its stale return.");
                            listRelease.Reset();
                            service.ListEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                            loading = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                            await service.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                            RequireLoading();
                        }
                        listRelease.Set();
                        await JoinIssuedPageAsync(loading);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(!body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-focus-bonding-loading")
                            && !body.Children.OfType<ActivityIndicator>().Any(x => x.IsVisible && x.IsRunning),
                            "Focus re-entry did not replace loading feedback with the current catalog.");
                        var pickers = body.Children.OfType<Picker>().ToArray();
                        var editable = pickers.Where(x => x.IsEnabled).ToArray();
                        Require(editable.Length == 3 && pickers.Length == 4, "Expected weapon, spirit and power choices plus a fixed weapon.");
                        var fixedWeapon = pickers.Single(x => !x.IsEnabled);
                        foreach (var picker in editable) picker.SelectedIndex = 0;
                        var actions = body.Children.OfType<Button>()
                            .Where(x => x.AutomationId?.StartsWith("focus-bonding-review-", StringComparison.Ordinal) == true).ToArray();
                        var button = actions.Single(x => x.AutomationId == "focus-bonding-review-" + service.Focus.ToString("N"));
                        var close = body.Children.OfType<Button>().Single(x => x.AutomationId == "sr5-career-focus-bonding-close");
                        var label = button.Text;
                        Require(FindStop() is not { IsVisible: true }, "Idle focus page offered Stop waiting.");
                        waiting = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                        var request = await service.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        Require(request.GearId == service.Focus && request.PowerId == service.Power.PowerId, "The selected Qi power did not reach preview.");
                        var stop = FindStop() ?? throw new InvalidOperationException("No stop action during preview.");
                        Require(stop.IsVisible && stop.IsEnabled && body.Children.IndexOf(stop) == body.Children.IndexOf(button) + 1
                            && button.Text == Sr5CareerFlowStrings.Text("Checking eligibility and Karma cost…"),
                            "Progress or Stop waiting moved away from the reviewed focus.");
                        Require(close.IsEnabled && actions.All(x => !x.IsEnabled) && pickers.All(x => !x.IsEnabled),
                            "A focus choice could change during review or Close became inaccessible.");
                        ((IButtonController)button).SendClicked();
                        if (cancel) ((IButtonController)stop).SendClicked();
                        release.Set();
                        await JoinIssuedPageAsync(waiting);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(service.PreviewCalls == 1 && service.OtherCalls == 0, "Review admitted a duplicate request or a write.");
                        Require(!stop.IsVisible && button.Text == label && actions.All(x => x.IsEnabled)
                            && editable.All(x => x.IsEnabled) && !fixedWeapon.IsEnabled,
                            "The original enabled states or label were lost after waiting.");
                        Require(FindStop() is not { IsVisible: true } && body.Children.OfType<Picker>().Count(x => x.IsEnabled) == 3,
                            "The refreshed page did not return to idle.");
                        bool refused = body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-focus-bonding-notice");
                        Require(refused == !cancel, "A canceled preview must not be reported as a refusal.");
                    }
                    finally
                    {
                        listRelease.Set();
                        release.Set();
                        if (loading is not null) await JoinIssuedPageAsync(loading);
                        if (waiting is not null) await JoinIssuedPageAsync(waiting);
                        IssuedPageLifecycle(page, "OnDisappearing");
                        window.Page = null;
                    }
                }
                await CareerFocusFullJournalDoesNotStartAsync(contentRoot);
            });
            Console.WriteLine("PASS Focus bonding catalog loading, re-entry, stale returns, fixed pickers, preview and cancellation.");
        }
        finally { CultureInfo.CurrentUICulture = priorCulture; }
    }

    private static async Task CareerFocusFullJournalDoesNotStartAsync(string contentRoot)
    {
        var service = new FullJournalFocusService();
        await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true, focusBonding: service);
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        await runtime.LoadRunnerAsync();
        await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
        var entry = runtime.Coordinator.CaptureCareerSocialEntry()
            ?? throw new InvalidOperationException("SETUP: saved Career runner was not admitted.");
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var original = store.Get(runtime.Id).Value!;
        service.Binding = new(entry.Owner.Owner.NormalizedValue, entry.Owner.Owner.IsLocalSingleUser,
            entry.Owner.AuthorityInstanceId, entry.Owner.TransitionRevision, runtime.Id, original.SavedRevision,
            original.LocalHistory!.IncarnationId, CharacterCareerFocusBondingTransaction.SourceDigest(original.Document),
            original.Document.AuxiliaryStateDigest, CharacterCareerFocusBondingTransaction.Hash("full-journal-rules"),
            CharacterCareerFocusBondingTransaction.Hash("full-journal-runtime"));
        var screen = await runtime.Coordinator.LoadCareerFocusBondingAsync(entry, () => true, CancellationToken.None)
            ?? throw new InvalidOperationException("SETUP: focus screen was not issued.");
        var preview = await runtime.Coordinator.PreviewCareerFocusBondingAsync(screen, screen.Foci!.Single(),
            () => true, CancellationToken.None);
        Require(preview?.Outcome == CharacterCareerFocusBondingOutcome.Available && service.PreviewCalls == 1,
            "SETUP: a valid focus preview was not admitted.");
        var review = preview?.Review ?? throw new InvalidOperationException("SETUP: focus review was not issued.");

        // Fill the real journal only after the coordinator has issued the review.
        string directory = Path.Combine(runtime.StateDirectory, "career-focus-bonding");
        Directory.CreateDirectory(directory);
        var unrelated = Enumerable.Range(0, 128).ToDictionary(
            index => Path.Combine(directory, $"unrelated-{index:D3}.tmp"), index => $"Retain unrelated entry {index}.");
        foreach (var file in unrelated) await File.WriteAllTextAsync(file.Key, file.Value);
        Require(Directory.EnumerateFileSystemEntries(directory).Count() == 128,
            "SETUP: the real focus journal did not reach its entry limit.");

        var result = await runtime.Coordinator.ConfirmCareerFocusBondingAsync(review, () => true, CancellationToken.None);
        Require(result is { Status: CareerFocusBondingStatus.NotStarted, Pending: null, Receipt: null },
            "A verified journal-create failure before dispatch must report not started without pending or a receipt.");
        var reloaded = await runtime.Coordinator.LoadCareerFocusBondingAsync(entry, () => true, CancellationToken.None);
        Require(reloaded is { Pending: null, Blocker: null } && reloaded.Foci?.Single().GearId == service.Focus.GearId,
            "Reload invented a pending operation after bonding could not start.");
        Require(new CareerFocusBondingJournal(directory).Read(entry.Owner, runtime.Id) is null,
            "A failed journal create left a pending focus record.");
        Require(service.CommitCalls == 0 && service.LookupCalls == 0 && service.FinalizeDispatchCalls == 0,
            "A focus change that never started dispatched or attempted receipt recovery.");
        Require(Directory.EnumerateFileSystemEntries(directory).Count() == unrelated.Count
            && unrelated.All(file => File.ReadAllText(file.Key) == file.Value),
            "A full-journal failure changed unrelated recovery entries.");
        var saved = store.Get(runtime.Id).Value!;
        Require(saved.ContentRevision == original.ContentRevision && saved.SavedRevision == original.SavedRevision
            && saved.Document.Content == original.Document.Content
            && saved.Document.AuxiliaryStateDigest == original.Document.AuxiliaryStateDigest,
            "A focus change that never started changed the saved runner or its receipts.");
        Console.WriteLine("PASS Focus bonding storage full: no dispatch, pending operation or data changes.");

        // A different operation appearing between preview and confirmation must remain recoverable.
        var next = await runtime.Coordinator.PreviewCareerFocusBondingAsync(reloaded!, reloaded!.Foci!.Single(),
            () => true, CancellationToken.None);
        var nextReview = next?.Review ?? throw new InvalidOperationException("SETUP: second focus review missing.");
        var command = review.Preview.Command with { ExplicitlyConfirmed = true };
        var retained = new CareerFocusBondingPending(command, CharacterCareerFocusBondingTransaction.CommandDigest(command),
            entry.Owner.Owner.IsLocalSingleUser);
        File.Delete(unrelated.Keys.First());
        var journal = new CareerFocusBondingJournal(directory);
        journal.Create(retained);
        var conflict = await runtime.Coordinator.ConfirmCareerFocusBondingAsync(nextReview, () => true, CancellationToken.None);
        Require(conflict is { Status: CareerFocusBondingStatus.Pending, Receipt: null }
            && journal.Read(entry.Owner, runtime.Id) == retained && service.CommitCalls == 0
            && service.LookupCalls == 0 && service.FinalizeDispatchCalls == 0,
            "An existing pending change must stay intact without sending the new focus change.");
        Console.WriteLine("PASS Focus bonding retains a different pending operation on storage failure.");
    }

    private sealed class FullJournalFocusService : ICharacterCareerFocusBondingService
    {
        internal readonly CharacterCareerFocusBondingEntry Focus = new(Guid.NewGuid(), "Power Focus", 1, false);
        internal CharacterCareerFocusBondingBinding Binding = null!;
        internal int PreviewCalls;
        internal int CommitCalls;
        internal int LookupCalls;
        internal int FinalizeDispatchCalls;

        public CharacterCareerFocusBondingListResult List(OwnerContextStamp owner, CharacterWorkspaceId workspaceId, long expectedRevision)
            => new(CharacterCareerFocusBondingOutcome.Available, [Focus], expectedRevision);

        public CharacterCareerFocusBondingPreviewResult Preview(OwnerContextStamp owner, CharacterCareerFocusBondingRequest request)
        {
            Interlocked.Increment(ref PreviewCalls);
            var state = new CharacterCareerFocusBondingState(Focus.GearId, Guid.NewGuid(), null,
                Focus.Name, Focus.Name, Focus.Force, false, false, 0, 0, 6, null, false);
            var quote = new CharacterCareerFocusBondingQuote(state, "karmapowerfocus", 6, 6m, 0m, 6, 6, 30, 24, true,
                CharacterCareerFocusBondingTransaction.Hash("full-journal-source"),
                CharacterCareerFocusBondingTransaction.Hash("full-journal-effects"));
            var preview = CharacterCareerFocusBondingTransaction.CreatePreview(new(request, Binding), quote);
            Require(CharacterCareerFocusBondingTransaction.IsValidQuote(request, quote)
                && CharacterCareerFocusBondingTransaction.OwnerMatches(owner, preview.Command with { ExplicitlyConfirmed = true }),
                "SETUP: the service double did not create a valid bound focus preview.");
            return new(CharacterCareerFocusBondingOutcome.Available, preview, Binding.WorkspaceRevision);
        }

        public CharacterCareerFocusBondingResult Commit(OwnerContextStamp owner, CharacterCareerFocusBondingCommand command,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref CommitCalls);
            throw new InvalidOperationException("A full focus journal must prevent Commit.");
        }

        public CharacterCareerFocusBondingResult Lookup(OwnerContextStamp owner, CharacterWorkspaceId workspaceId,
            Guid originalOperationId, string originalCommandDigest)
        {
            Interlocked.Increment(ref LookupCalls);
            throw new InvalidOperationException("An unstarted focus change must not look up a receipt.");
        }

        public CharacterCareerFocusBondingResult FinalizeDispatch(OwnerContextStamp owner, CharacterCareerFocusBondingCommand originalCommand,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref FinalizeDispatchCalls);
            throw new InvalidOperationException("An unstarted focus change must not finalize dispatch.");
        }
    }

    private sealed class WaitingFocusService(ManualResetEventSlim release) : ICharacterCareerFocusBondingService
    {
        internal TaskCompletionSource ListEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal ManualResetEventSlim ListRelease = null!;
        internal readonly TaskCompletionSource<CharacterCareerFocusBondingRequest> Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly Guid Focus = Guid.NewGuid();
        internal readonly CharacterCareerFocusBondingPower Power = new(Guid.NewGuid(), "Improved Reflexes", "");
        internal int PreviewCalls;
        internal int OtherCalls;

        public CharacterCareerFocusBondingListResult List(OwnerContextStamp owner, CharacterWorkspaceId workspaceId, long expectedRevision)
        {
            ListEntered.TrySetResult();
            if (!ListRelease.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("Focus catalog read was not released.");
            var weapon = new CharacterCareerFocusBondingWeapon(Guid.NewGuid(), "Sword");
            return new(CharacterCareerFocusBondingOutcome.Available, [
                new(Guid.NewGuid(), "Weapon Focus", 1, true) { Weapons = [weapon], WeaponId = weapon.WeaponId },
                new(Guid.NewGuid(), "Weapon Focus", 1, false) { Weapons = [weapon] },
                new(Guid.NewGuid(), "Summoning Focus", 1, false),
                new(Focus, "Qi Focus", 1, false) { Powers = [Power] }
            ], expectedRevision);
        }

        public CharacterCareerFocusBondingPreviewResult Preview(OwnerContextStamp owner, CharacterCareerFocusBondingRequest request)
        {
            Interlocked.Increment(ref PreviewCalls);
            Entered.TrySetResult(request);
            if (!release.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("Focus preview was not released.");
            return new(CharacterCareerFocusBondingOutcome.Unavailable);
        }

        private CharacterCareerFocusBondingResult Unexpected()
        {
            Interlocked.Increment(ref OtherCalls);
            throw new InvalidOperationException("Preview must not dispatch or recover a change.");
        }

        public CharacterCareerFocusBondingResult Commit(OwnerContextStamp owner, CharacterCareerFocusBondingCommand command,
            CancellationToken cancellationToken = default) => Unexpected();
        public CharacterCareerFocusBondingResult Lookup(OwnerContextStamp owner, CharacterWorkspaceId workspaceId,
            Guid originalOperationId, string originalCommandDigest) => Unexpected();
        public CharacterCareerFocusBondingResult FinalizeDispatch(OwnerContextStamp owner, CharacterCareerFocusBondingCommand originalCommand,
            CancellationToken cancellationToken = default) => Unexpected();
    }
}
