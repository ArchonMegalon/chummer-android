using System.Reflection;
using System.Runtime.ExceptionServices;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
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
                    foreach (bool restart in new[] { false, true })
                        await CareerLearningRecoveryAsync(contentRoot, complexForm, cancel, restart);
            ui.AssertHealthy();
        });
    }

    private static async Task CareerLearningRecoveryAsync(string contentRoot, bool complexForm, bool cancel, bool restart)
    {
        string directory = Directory.CreateTempSubdirectory("chummer-learning-recovery-").FullName;
        var preferences = new RuntimePreferences();
        try
        {
            // The first managed graph must be disposed before reopening its existing
            // runner and journals. Importing another runner would lose this boundary.
            var retained = await CareerLearningRecoveryInRuntimeAsync(contentRoot, complexForm, cancel, restart, directory, preferences);
            if (retained is not null)
                await CareerLearningReopenAsync(contentRoot, directory, preferences, retained);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private sealed record LearningRecoveryRestart(CareerSocialEntry Entry, WorkspaceStoredDocument Saved,
        CareerSpellLearningPending? Spell = null, CareerComplexFormLearningPending? Form = null);

    private static async Task<LearningRecoveryRestart?> CareerLearningRecoveryInRuntimeAsync(
        string contentRoot, bool complexForm, bool cancel, bool restart, string directory, RuntimePreferences preferences)
    {
        var spellService = DispatchProxy.Create<ICharacterCareerSpellLearningService, LearningRecoveryLookupProbe>();
        var formService = DispatchProxy.Create<ICharacterCareerComplexFormLearningService, LearningRecoveryLookupProbe>();
        var lookup = complexForm ? (LearningRecoveryLookupProbe)(object)formService
            : (LearningRecoveryLookupProbe)(object)spellService;
        var shell = DispatchProxy.Create<IShellPresenter, LearningRecoveryShellProbe>();
        var shellProbe = (LearningRecoveryShellProbe)(object)shell;
        await using var runtime = new NativeRewardRuntime(contentRoot, spellLearning: spellService,
            complexFormLearning: formService, linkedOwners: new ControlledLinkedOwner(),
            retainedStateDirectory: directory, preferenceStore: preferences, coordinatorShell: inner =>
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

        LearningRecoveryRestart RetainForRestart(CareerSocialEntry returned,
            CareerSpellLearningPending? spell = null, CareerComplexFormLearningPending? form = null)
        {
            Require(lookup.Calls == 1 && lookup.MatchingCalls == 1 && shellProbe.SyncCalls == 1
                && shellProbe.Interruptions == 1
                && ((LearningRecoveryLookupProbe)(object)spellService).OtherCalls == 0
                && ((LearningRecoveryLookupProbe)(object)formService).OtherCalls == 0,
                "Interrupted recovery must retain intent without catalog, preview or commit before restart.");
            RequireSameRewardDocument(savedBeforeRecovery, new FileWorkspaceStore(directory).Get(runtime.Id).Value!);
            return new(returned, savedBeforeRecovery, spell, form);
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
                    digest, digest, digest, digest),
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
            if (restart) return RetainForRestart(result.Entry, spell: pending);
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
                    digest, digest, digest, digest),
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
            if (restart) return RetainForRestart(result.Entry, form: pending);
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
        return null;
    }

    private static async Task CareerLearningReopenAsync(
        string contentRoot, string directory, RuntimePreferences preferences, LearningRecoveryRestart retained)
    {
        var spellService = DispatchProxy.Create<ICharacterCareerSpellLearningService, LearningRecoveryLookupProbe>();
        var formService = DispatchProxy.Create<ICharacterCareerComplexFormLearningService, LearningRecoveryLookupProbe>();
        var spellLookup = (LearningRecoveryLookupProbe)(object)spellService;
        var formLookup = (LearningRecoveryLookupProbe)(object)formService;
        var lookup = retained.Form is null ? spellLookup : formLookup;
        var shell = DispatchProxy.Create<IShellPresenter, LearningRecoveryShellProbe>();
        var shellProbe = (LearningRecoveryShellProbe)(object)shell;
        await using var runtime = new NativeRewardRuntime(contentRoot, spellLearning: spellService,
            complexFormLearning: formService, linkedOwners: new ControlledLinkedOwner(),
            retainedStateDirectory: directory, preferenceStore: preferences, coordinatorShell: inner =>
            {
                shellProbe.Inner = inner;
                return shell;
            });
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        runtime.Id = retained.Entry.Runner.WorkspaceId;
        await runtime.Presenter.LoadAsync(runtime.Id, CancellationToken.None);
        await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
        var coordinator = runtime.Coordinator;
        var entry = coordinator.CaptureCareerSocialEntry()
            ?? throw new InvalidOperationException("Restart lost the saved Career learning runner.");
        Require(entry.Owner.Owner == retained.Entry.Owner.Owner
            && entry.Owner.AuthorityInstanceId != retained.Entry.Owner.AuthorityInstanceId
            && entry.Runner.OwnerId == retained.Entry.Runner.OwnerId
            && entry.Runner.WorkspaceId == retained.Entry.Runner.WorkspaceId
            && entry.Runner.SavedRevision == retained.Saved.SavedRevision
            && entry.Runner.ContentRevision == entry.Runner.SavedRevision,
            "Restart must reopen the existing saved runner under fresh authority for the same owner.");
        Func<bool> currentPage = () => true;

        void RequireNoReplay(int lookups)
        {
            Require(lookup.Calls == lookups && lookup.MatchingCalls == lookups
                && (retained.Form is null ? formLookup.Calls : spellLookup.Calls) == 0
                && spellLookup.OtherCalls == 0 && formLookup.OtherCalls == 0,
                "Restart may only look up the retained identity on explicit recovery; never catalog, preview or commit.");
            RequireSameRewardDocument(retained.Saved, new FileWorkspaceStore(directory).Get(runtime.Id).Value!);
        }

        RequireNoReplay(0);
        shellProbe.SyncCalls = 0;
        // These are lookup-only service doubles, not successful Core learning.
        // Conflict stays unresolved; only exact NotFound with a saved revision clears intent.
        if (retained.Spell is { } spell)
        {
            var journal = new CareerSpellLearningJournal(Path.Combine(directory, "career-spell-learning"));
            var pending = journal.Read(entry.Owner, runtime.Id);
            Require(pending == spell && pending!.Matches(entry.Owner, runtime.Id)
                && pending.Command.Request.OperationId == spell.Command.Request.OperationId
                && pending.CommandDigest == spell.CommandDigest,
                "Fresh spell journal lost the retained owner, operation or command digest.");
            lookup.Matches = args => args.Length == 4 && Equals(args[0], entry.Owner.Owner)
                && Equals(args[1], runtime.Id) && Equals(args[2], spell.Command.Request.OperationId)
                && Equals(args[3], spell.CommandDigest);
            lookup.Result = new CharacterCareerSpellLearningResult(CharacterCareerSpellLearningOutcome.Conflict);
            var screen = await coordinator.LoadCareerSpellLearningAsync(entry, currentPage, CancellationToken.None);
            Require(screen is { Catalog: null } && screen.Entry == entry && screen.Pending == spell,
                "Restart must issue the retained spell pending screen without offering new learning.");
            RequireNoReplay(0);
            Require(shellProbe.SyncCalls == 0, "Reading reopened spell intent must not silently recover it.");
            var unresolved = await coordinator.RecoverCareerSpellLearningAsync(screen!, currentPage, CancellationToken.None);
            Require(unresolved is { Status: CareerSpellLearningStatus.Pending, Receipt: null }
                && unresolved.Entry == entry && unresolved.Pending == spell && journal.Read(entry.Owner, runtime.Id) == spell
                && shellProbe.SyncCalls == 0,
                "An unresolved spell lookup after restart must retain intent and never report NotApplied.");
            RequireNoReplay(1);
            lookup.Result = new CharacterCareerSpellLearningResult(CharacterCareerSpellLearningOutcome.NotFound,
                CurrentWorkspaceRevision: retained.Saved.SavedRevision);
            var fresh = await coordinator.LoadCareerSpellLearningAsync(unresolved!.Entry, currentPage, CancellationToken.None);
            Require(fresh is { Catalog: null } && fresh.Pending == spell,
                "Retry after an unresolved spell lookup lost the original operation.");
            RequireNoReplay(1);
            var resolved = await coordinator.RecoverCareerSpellLearningAsync(fresh!, currentPage, CancellationToken.None);
            Require(resolved is { Status: CareerSpellLearningStatus.NotApplied, Pending: null, Receipt: null }
                && resolved.Entry.Owner == entry.Owner && resolved.Entry.Runner.SameSelection(entry.Runner)
                && journal.Read(entry.Owner, runtime.Id) is null && shellProbe.SyncCalls == 1,
                "Only explicit exact NotFound recovery may resolve reopened spell intent without replaying learning.");
        }
        else if (retained.Form is { } form)
        {
            var journal = new CareerComplexFormLearningJournal(Path.Combine(directory, "career-complex-form-learning"));
            var pending = journal.Read(entry.Owner, runtime.Id);
            Require(pending == form && pending!.Matches(entry.Owner, runtime.Id)
                && pending.Command.Request.OperationId == form.Command.Request.OperationId
                && pending.CommandDigest == form.CommandDigest,
                "Fresh complex-form journal lost the retained owner, operation or command digest.");
            lookup.Matches = args => args.Length == 4 && Equals(args[0], entry.Owner.Owner)
                && Equals(args[1], runtime.Id) && Equals(args[2], form.Command.Request.OperationId)
                && Equals(args[3], form.CommandDigest);
            lookup.Result = new CharacterCareerComplexFormLearningResult(CharacterCareerComplexFormLearningOutcome.Conflict);
            var screen = await coordinator.LoadCareerComplexFormLearningAsync(entry, currentPage, CancellationToken.None);
            Require(screen is { Catalog: null } && screen.Entry == entry && screen.Pending == form,
                "Restart must issue the retained complex-form pending screen without offering new learning.");
            RequireNoReplay(0);
            Require(shellProbe.SyncCalls == 0, "Reading reopened complex-form intent must not silently recover it.");
            var unresolved = await coordinator.RecoverCareerComplexFormLearningAsync(screen!, currentPage, CancellationToken.None);
            Require(unresolved is { Status: CareerComplexFormLearningStatus.Pending, Receipt: null }
                && unresolved.Entry == entry && unresolved.Pending == form && journal.Read(entry.Owner, runtime.Id) == form
                && shellProbe.SyncCalls == 0,
                "An unresolved complex-form lookup after restart must retain intent and never report NotApplied.");
            RequireNoReplay(1);
            lookup.Result = new CharacterCareerComplexFormLearningResult(CharacterCareerComplexFormLearningOutcome.NotFound,
                CurrentWorkspaceRevision: retained.Saved.SavedRevision);
            var fresh = await coordinator.LoadCareerComplexFormLearningAsync(unresolved!.Entry, currentPage, CancellationToken.None);
            Require(fresh is { Catalog: null } && fresh.Pending == form,
                "Retry after an unresolved complex-form lookup lost the original operation.");
            RequireNoReplay(1);
            var resolved = await coordinator.RecoverCareerComplexFormLearningAsync(fresh!, currentPage, CancellationToken.None);
            Require(resolved is { Status: CareerComplexFormLearningStatus.NotApplied, Pending: null, Receipt: null }
                && resolved.Entry.Owner == entry.Owner && resolved.Entry.Runner.SameSelection(entry.Runner)
                && journal.Read(entry.Owner, runtime.Id) is null && shellProbe.SyncCalls == 1,
                "Only explicit exact NotFound recovery may resolve reopened complex-form intent without replaying learning.");
        }
        else throw new InvalidOperationException("Restart requires retained learning intent.");
        RequireNoReplay(2);
        Console.WriteLine($"PASS career learning runtime/journal reopen: {(retained.Form is null ? "Spell" : "ComplexForm")}; same owner and operation, explicit lookup, unresolved retained, exact NotFound, unchanged saved runner, no learning or cost replay.");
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
