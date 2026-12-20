using System.Reflection;
using System.Runtime.ExceptionServices;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Shell;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCareerLearningRecoveryAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (bool complexForm in new[] { false, true })
                foreach (bool cancel in new[] { false, true })
                    await CareerLearningRecoveryAsync(contentRoot, complexForm, cancel);
            ui.AssertHealthy();
        });
    }

    private static async Task CareerLearningRecoveryAsync(string contentRoot, bool complexForm, bool cancel)
    {
        var spellService = DispatchProxy.Create<ICharacterCareerSpellLearningService, LearningRecoveryLookupProbe>();
        var formService = DispatchProxy.Create<ICharacterCareerComplexFormLearningService, LearningRecoveryLookupProbe>();
        var lookup = complexForm ? (LearningRecoveryLookupProbe)(object)formService
            : (LearningRecoveryLookupProbe)(object)spellService;
        var shell = DispatchProxy.Create<IShellPresenter, LearningRecoveryShellProbe>();
        var shellProbe = (LearningRecoveryShellProbe)(object)shell;
        await using var runtime = new NativeRewardRuntime(contentRoot, spellLearning: spellService,
            complexFormLearning: formService, coordinatorShell: inner =>
            {
                shellProbe.Inner = inner;
                return shell;
            });
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        await runtime.LoadRunnerAsync("""
            <character><name>Learning recovery fixture</name><gameedition>SR5</gameedition>
            <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings>
            <metatype>Human</metatype><buildmethod>Priority</buildmethod>
            <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
            <created>True</created><karma>100</karma><nuyen>1000</nuyen>
            <attributes><attribute><name>EDG</name><base>4</base><karma>0</karma><totalvalue>4</totalvalue></attribute></attributes>
            <newskills><skills/></newskills><contacts/><expenses/><improvements/>
            <notes>Retain unrelated data</notes></character>
            """);
        await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
        var coordinator = runtime.Coordinator;
        var spellJournal = new CareerSpellLearningJournal(Path.Combine(runtime.StateDirectory, "career-spell-learning"));
        var formJournal = new CareerComplexFormLearningJournal(Path.Combine(runtime.StateDirectory, "career-complex-form-learning"));
        var entry = coordinator.CaptureCareerSocialEntry()
            ?? throw new InvalidOperationException("SETUP: learning recovery requires an admitted saved Career runner.");
        Func<bool> currentPage = () => true; // One appearance/selection throughout recovery and retry.
        using var waiting = new CancellationTokenSource();
        var operation = Guid.NewGuid();
        var source = Guid.NewGuid();
        var expenseDate = new DateTime(2026, 12, 20, 12, 0, 0);
        string digest = CharacterCareerSpellLearningTransaction.Hash("learning-recovery-fixture");
        lookup.Matches = args => args.Length == 4 && Equals(args[0], entry.Owner.Owner)
            && Equals(args[1], runtime.Id) && Equals(args[2], operation) && Equals(args[3], lookup.Digest);
        var savedBeforeRecovery = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;

        async Task SaveLaterRevisionAsync()
        {
            // A real unrelated save leaves the displayed entry at r. Exact NotFound
            // may observe r+1; recovery must reload it before resolving the journal.
            Require((await runtime.Client.UpdateMetadataAsync(runtime.Id, entry.Runner.SavedRevision,
                PersistenceMetadata(), CancellationToken.None)).Success, "SETUP: unrelated metadata update failed.");
            Require((await runtime.Client.SaveAsync(runtime.Id, CancellationToken.None)).Success,
                "SETUP: unrelated save failed.");
            var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
            Require(saved.ContentRevision == entry.Runner.SavedRevision + 1
                && saved.SavedRevision == saved.ContentRevision && coordinator.IsCareerSocialEntryCurrent(entry),
                "SETUP: saved store must advance once while the original display remains current.");
            savedBeforeRecovery = saved;
            shellProbe.SyncCalls = 0;
            shellProbe.BeforeSync = token =>
            {
                var fresh = coordinator.CaptureCareerSocialEntry();
                Require(fresh is not null && fresh.Owner == entry.Owner && fresh.Runner.SameSelection(entry.Runner)
                    && fresh.Runner.SavedRevision == saved.SavedRevision && fresh.Runner.ContentRevision == saved.ContentRevision
                    && token == waiting.Token, "Shell interruption must occur after the verified same-selection refresh.");
                shellProbe.Interruptions++;
                if (cancel)
                {
                    waiting.Cancel(); // The same cancellation boundary as Stop waiting.
                    token.ThrowIfCancellationRequested();
                }
                throw new IOException("Injected learning recovery shell failure.");
            };
        }

        void RequireRefreshedPending(CareerSocialEntry returned)
        {
            Require(shellProbe.Interruptions == 1 && shellProbe.SyncCalls == 1
                && waiting.IsCancellationRequested == cancel && lookup.Calls == 1 && lookup.MatchingCalls == 1,
                "Recovery did not reach exactly one matching Lookup and the armed shell interruption.");
            Require(returned.Owner == entry.Owner && returned.Runner.SameSelection(entry.Runner)
                && returned.Runner.SavedRevision == entry.Runner.SavedRevision + 1
                && returned.Runner.ContentRevision == returned.Runner.SavedRevision
                && coordinator.IsCareerSocialEntryCurrent(returned) && !coordinator.IsCareerSocialEntryCurrent(entry),
                "Pending recovery must return the verified refreshed entry, preserving owner and selection.");
        }

        // Seed an existing durable intent through the production validators/journal.
        // No learning was applied: the service double answers only exact NotFound.
        // No fabricated saved receipt or coordinator/model admission is used.
        if (!complexForm)
        {
            var request = new CharacterCareerSpellLearningRequest(runtime.Id, operation, source,
                CharacterCareerSpellLearningKind.Spell, expenseDate);
            var command = new CharacterCareerSpellLearningCommand(request,
                new(entry.Owner.Owner.NormalizedValue, runtime.Id, entry.Runner.SavedRevision,
                    digest, digest, "223a11ff-80e0-428b-89a9-6ef1c243b8b6", digest),
                ExpectedPreviewDigest: digest, ExplicitlyConfirmed: true);
            var pending = new CareerSpellLearningPending(command,
                CharacterCareerSpellLearningTransaction.CommandDigest(command), entry.Owner.Owner.IsLocalSingleUser);
            Require(pending.IsValid && pending.Matches(entry.Owner, runtime.Id), "SETUP: invalid spell intent.");
            spellJournal.Create(pending);
            lookup.Digest = pending.CommandDigest;
            var screen = await coordinator.LoadCareerSpellLearningAsync(entry, currentPage, CancellationToken.None);
            Require(screen is { Catalog: null } && screen.Pending == pending && lookup.Calls == 0,
                "The actual spell coordinator must issue the durable pending screen without a catalog read.");
            await SaveLaterRevisionAsync();
            lookup.Result = new CharacterCareerSpellLearningResult(CharacterCareerSpellLearningOutcome.NotFound,
                CurrentWorkspaceRevision: entry.Runner.SavedRevision + 1);
            var result = await coordinator.RecoverCareerSpellLearningAsync(screen!, currentPage, waiting.Token);
            Require(result is { Status: CareerSpellLearningStatus.Pending, Receipt: null } && result.Pending == pending,
                "Interrupted spell recovery must retain the exact pending operation.");
            RequireRefreshedPending(result!.Entry);
            Require(new CareerSpellLearningJournal(Path.Combine(runtime.StateDirectory, "career-spell-learning"))
                .Read(entry.Owner, runtime.Id) == pending, "Interrupted spell recovery cleared or replaced durable intent.");
            Require(await coordinator.LoadCareerSpellLearningAsync(entry, currentPage, CancellationToken.None) is null
                && await coordinator.RecoverCareerSpellLearningAsync(screen!, currentPage, CancellationToken.None) is null
                && lookup.Calls == 1 && shellProbe.SyncCalls == 1,
                "A stale spell entry/screen must not read or resolve the pending operation.");
            var fresh = await coordinator.LoadCareerSpellLearningAsync(result.Entry, currentPage, CancellationToken.None);
            Require(fresh is { Catalog: null } && fresh.Entry == result.Entry && fresh.Pending == pending && lookup.Calls == 1,
                "The returned spell entry must admit a fresh pending read on the same page.");
            var resolved = await coordinator.RecoverCareerSpellLearningAsync(fresh!, currentPage, CancellationToken.None);
            Require(resolved is { Status: CareerSpellLearningStatus.NotApplied, Pending: null, Receipt: null }
                && resolved.Entry == result.Entry && spellJournal.Read(entry.Owner, runtime.Id) is null,
                "Spell retry must resolve the original exact NotFound without replaying learning.");
        }
        else
        {
            var request = new CharacterCareerComplexFormLearningRequest(runtime.Id, operation, source, expenseDate);
            var command = new CharacterCareerComplexFormLearningCommand(request,
                new(entry.Owner.Owner.NormalizedValue, runtime.Id, entry.Runner.SavedRevision,
                    digest, digest, "223a11ff-80e0-428b-89a9-6ef1c243b8b6", digest),
                ExpectedPreviewDigest: digest, ExplicitlyConfirmed: true);
            var pending = new CareerComplexFormLearningPending(command,
                CharacterCareerComplexFormLearningTransaction.CommandDigest(command), entry.Owner.Owner.IsLocalSingleUser);
            Require(pending.IsValid && pending.Matches(entry.Owner, runtime.Id), "SETUP: invalid complex-form intent.");
            formJournal.Create(pending);
            lookup.Digest = pending.CommandDigest;
            var screen = await coordinator.LoadCareerComplexFormLearningAsync(entry, currentPage, CancellationToken.None);
            Require(screen is { Catalog: null } && screen.Pending == pending && lookup.Calls == 0,
                "The actual complex-form coordinator must issue the durable pending screen without a catalog read.");
            await SaveLaterRevisionAsync();
            lookup.Result = new CharacterCareerComplexFormLearningResult(CharacterCareerComplexFormLearningOutcome.NotFound,
                CurrentWorkspaceRevision: entry.Runner.SavedRevision + 1);
            var result = await coordinator.RecoverCareerComplexFormLearningAsync(screen!, currentPage, waiting.Token);
            Require(result is { Status: CareerComplexFormLearningStatus.Pending, Receipt: null } && result.Pending == pending,
                "Interrupted complex-form recovery must retain the exact pending operation.");
            RequireRefreshedPending(result!.Entry);
            Require(new CareerComplexFormLearningJournal(Path.Combine(runtime.StateDirectory, "career-complex-form-learning"))
                .Read(entry.Owner, runtime.Id) == pending, "Interrupted complex-form recovery cleared or replaced durable intent.");
            Require(await coordinator.LoadCareerComplexFormLearningAsync(entry, currentPage, CancellationToken.None) is null
                && await coordinator.RecoverCareerComplexFormLearningAsync(screen!, currentPage, CancellationToken.None) is null
                && lookup.Calls == 1 && shellProbe.SyncCalls == 1,
                "A stale complex-form entry/screen must not read or resolve the pending operation.");
            var fresh = await coordinator.LoadCareerComplexFormLearningAsync(result.Entry, currentPage, CancellationToken.None);
            Require(fresh is { Catalog: null } && fresh.Entry == result.Entry && fresh.Pending == pending && lookup.Calls == 1,
                "The returned complex-form entry must admit a fresh pending read on the same page.");
            var resolved = await coordinator.RecoverCareerComplexFormLearningAsync(fresh!, currentPage, CancellationToken.None);
            Require(resolved is { Status: CareerComplexFormLearningStatus.NotApplied, Pending: null, Receipt: null }
                && resolved.Entry == result.Entry && formJournal.Read(entry.Owner, runtime.Id) is null,
                "Complex-form retry must resolve the original exact NotFound without replaying learning.");
        }
        Require(lookup.Calls == 2 && lookup.MatchingCalls == 2 && shellProbe.SyncCalls == 2 && shellProbe.Interruptions == 1
            && ((LearningRecoveryLookupProbe)(object)spellService).OtherCalls == 0
            && ((LearningRecoveryLookupProbe)(object)formService).OtherCalls == 0,
            "Recovery/retry must only look up the same owner, workspace, operation and digest; never catalog, preview or commit.");
        var final = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
        Require(final.SavedRevision == entry.Runner.SavedRevision + 1 && final.ContentRevision == final.SavedRevision,
            "Learning recovery wrote another workspace revision.");
        RequireSameRewardDocument(savedBeforeRecovery, final);
        Console.WriteLine($"PASS career learning recovery: {(complexForm ? "ComplexForm" : "Spell")}/{(cancel ? "stop-waiting" : "shell-failure")}; refreshed pending, stale rejection, same-selection retry, exact lookup, no replay.");
    }

    public class LearningRecoveryLookupProbe : DispatchProxy
    {
        internal Func<object?[], bool> Matches = null!;
        internal string Digest = "";
        internal object Result = null!;
        internal int Calls, MatchingCalls, OtherCalls;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name != "Lookup")
            {
                OtherCalls++;
                throw new InvalidOperationException("Recovery dispatched " + method.Name);
            }
            Calls++;
            Require(args is not null && Matches(args), "Lookup lost the durable operation identity.");
            MatchingCalls++;
            return Result;
        }
    }

    // Public-interface forwarding only; reflection never changes production state
    // or manufactures an issued screen/review.
    public class LearningRecoveryShellProbe : DispatchProxy
    {
        internal IShellPresenter Inner = null!;
        internal Action<CancellationToken>? BeforeSync;
        internal int SyncCalls, Interruptions;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(method);
            if (method.Name == nameof(IShellPresenter.SyncWorkspaceContextAsync))
            {
                SyncCalls++;
                var interrupt = BeforeSync;
                BeforeSync = null;
                interrupt?.Invoke((CancellationToken)args![^1]!);
            }
            try { return method.Invoke(Inner, args); }
            catch (TargetInvocationException error) when (error.InnerException is not null)
            { ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
        }
    }
}
