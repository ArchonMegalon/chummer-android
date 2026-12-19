using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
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
            await KnowledgeRecoveryBlocksLoadingAsync(ui);
            await KnowledgeRecoveryBlocksBadJournalAsync(ui);
            await KnowledgeRecoveryReviewedActionsAsync();
            await KnowledgeRecoveryNotAppliedAsync();
            foreach (string culture in new[] { "en-GB", "de-AT", "es-MX" })
            foreach (string key in new[] { "Check saved result", "Checking saved actions…", "Checking saved advancement…",
                "Reviewed {0} {1} → {2}\nCost {3} Karma · Expected balance {4} Karma" })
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

    private static async Task KnowledgeRecoveryNotAppliedAsync()
    {
        using var f = new KnowledgeRecoveryFixture(Sr5CareerCheckpointPhase.Applying, originalRevision: true);
        await f.LoadAsync();
        f.Presenter.Load = () => Task.FromResult<CareerKnowledgeSkillAdvanceEditorState?>(f.Editor);
        await f.CallAsync("ResolveCheckpointAsync");
        Require(f.Store.TryRead(out var reviewed, out _) && reviewed.Phase == Sr5CareerCheckpointPhase.Reviewed
            && reviewed.MatchesActionDraft(f.Draft) && f.Element<Button>("resume").IsEnabled
            && f.Element<Button>("abandon-reviewed").IsEnabled && f.Presenter.Dispatches == 0,
            "Verified not-applied recovery lost owned resume/abandon or repeated the advance.");
    }

    private sealed class KnowledgeRecoveryFixture : IDisposable
    {
        private readonly PageFixture _host = new(staleCatalog: false);
        public readonly KnowledgeRecoveryBackend Journal = new();
        private readonly KnowledgeRecoveryBackend _custody = new();
        public readonly KnowledgeRecoveryOwner Owner = new();
        public readonly Sr5CareerKnowledgeSkillDraft Draft;
        public readonly Sr5CareerKnowledgeSkillCheckpoint Checkpoint;
        public readonly CareerKnowledgeSkillAdvanceEditorState Editor;
        public readonly CareerKnowledgeSkillAdvanceEditorState SavedEditor;
        public readonly Sr5CareerKnowledgeSkillCheckpointStore Store;
        public readonly KnowledgeRecoveryPresenter Presenter;
        public readonly Sr5CareerKnowledgeSkillWizardPage Page;
        public readonly ResultCheckNavigation Navigation;
        public Button Resolve => Element<Button>("resolve-outcome");

        public KnowledgeRecoveryFixture(Sr5CareerCheckpointPhase phase, string category = "Academic",
            bool sourceBacked = false, bool originalRevision = false, bool noFreshChoices = false)
        {
            var original = KnowledgeRecoveryQuote(category, sourceBacked, "Reviewed skill", 50);
            CareerKnowledgeSkillAdvanceEditorState originalEditor = new(WorkspaceId, 41, [original], 0, [], 0);
            Require(Sr5CareerKnowledgeSkillDraft.TryCreate(originalEditor, original, Owner.CurrentOwnerId,
                Guid.NewGuid(), new DateTime(2080, 5, 17, 20, 30, 0), out Draft, out var blocker), blocker);
            Require(CharacterCareerKnowledgeSkillAdvanceRules.TryCreateReceipt(Draft.Plan.ExpenseId, original, Draft.Plan,
                Draft.Plan.SavedSkillKarmaPoints, Draft.Plan.SavedCharacterKarma, true, out var receipt), "Receipt fixture rejected.");
            var fresh = KnowledgeRecoveryQuote("Language", true, "Newly loaded different skill", 19);
            SavedEditor = new(WorkspaceId, 42, noFreshChoices ? [] : [fresh], 0, [receipt], 0);
            var seedAuthority = new Sr5CareerKnowledgeSkillLiveCheckpointAuthority(Owner, originalEditor, Binding);
            var seed = new Sr5CareerKnowledgeSkillCheckpointStore(Journal, seedAuthority, new Sr5CareerMutationOwnerStore(_custody));
            Require(seed.TryCreate(Sr5CareerKnowledgeSkillCheckpoint.FromDraft(Draft), out var checkpoint, out blocker), blocker);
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
            var authority = new Sr5CareerKnowledgeSkillLiveCheckpointAuthority(Owner, Editor, Binding);
            Store = new(Journal, authority, new Sr5CareerMutationOwnerStore(_custody));
            Page = new(_host.Coordinator, Editor, new(Presenter, Owner), Store, authority);
            Navigation = new(Page);
            ((NavigationProxy)Page.Navigation).Inner = Navigation;
            Admit();
        }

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
                case "departed": Depart(); break;
                case "returned": Depart(); Admit(); break;
                case "covered": Navigation.Stack.Add(new ContentPage()); break;
                default: throw new InvalidOperationException(change);
            }
        }
        private void Admit()
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var generation = typeof(NativePageBase).GetField("_appearanceGeneration", flags)!;
            generation.SetValue(Page, (long)generation.GetValue(Page)! + 1);
            typeof(NativePageBase).GetField("_subscribed", flags)!.SetValue(Page, 1);
        }
        private void Depart() => typeof(NativePageBase).GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Page, null);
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
        public string Read() { OnRead?.Invoke(); return Payload; }
        public void Write(string payload) => Payload = payload;
        public void Remove() => Payload = string.Empty;
    }
    private sealed class KnowledgeRecoveryPresenter(Func<Sr5CareerRunnerBinding> binding) : ISr5CareerKnowledgeSkillPresenter
    {
        public int Dispatches;
        public int Lookups;
        public Func<Task<CareerKnowledgeSkillAdvanceEditorState?>> Load = () => Task.FromResult<CareerKnowledgeSkillAdvanceEditorState?>(null);
        public Sr5CareerRunnerBinding Binding => binding();
        public Task<CareerKnowledgeSkillAdvanceEditorState?> LoadKnowledgeSkillsAsync(CancellationToken token) { Lookups++; return Load(); }
        public Task<bool> ApplyAndSaveAsync(CareerKnowledgeSkillAdvanceRequest request, CancellationToken token)
        { Dispatches++; throw new InvalidOperationException("Recovery must never dispatch advancement."); }
    }
}
