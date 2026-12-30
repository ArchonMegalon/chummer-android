// Real coordinator/presenter recovery regression with explicitly synthetic transactions.
// Reuses its real coordinator/presenter and existing explicit transaction double.
// Proves adapter call discipline if executed; not canonical receipt persistence/process death.
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;

internal static partial class AfterRunAuthorityHarness
{
    // A synthetic publisher bypasses the account Changed event. Await the same
    // owner bootstrap as the coordinator, without a startup restore observer.
    private static Task<bool> InitializeFreshWorkspaceOwnerAsync(RunnerSessionCoordinator coordinator)
        => (Task<bool>)typeof(RunnerSessionCoordinator)
            .GetMethod("InitializeWorkspaceOwnerAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(coordinator, new object?[] { CancellationToken.None, null })!;

    internal static async Task RunCareerJournal729RecoveryCasesAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (bool initiation in new[] { false, true })
            {
                var owners = new ControlledLinkedOwner();
                var issuedOwner = owners.Capture();
                Require(issuedOwner.Owner.IsLocalSingleUser, "729 lost the trusted-local fixture.");
                await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                await runtime.LoadRunnerAsync();
                var inner = new MagicInteractionTransactions(runtime, owners,
                    initiation ? "unknown-initiation" : "unknown");
                var tx = new TrackingMagic729(inner, owners);
                string directory = Path.Combine(runtime.StateDirectory, "journal-729-recovery");
                var journal = new CareerMagicPendingStore(directory);
                SetMagicDependency(runtime.Coordinator, "_careerMagicTransactions", tx);
                SetMagicDependency(runtime.Coordinator, "_careerMagicPendingStore", journal);
                var selection = await runtime.Coordinator.LoadCareerMagicAsync(() => true, default);
                Require(selection?.Catalog is not null, "729 selection setup failed.");
                CareerMagicReview? review;
                if (initiation)
                {
                    var empty = await runtime.Coordinator.QuoteCareerInitiationAsync(selection!,
                        new(Guid.Empty), () => true, default);
                    var choice = new CharacterCareerInitiationSelection(empty!.Benefits.Single().SourceId,
                        AcceptObligations: true);
                    var quote = await runtime.Coordinator.QuoteCareerInitiationAsync(selection!, choice, () => true, default);
                    review = await runtime.Coordinator.ReviewCareerInitiationAsync(selection!, quote!, () => true, default);
                }
                else review = await runtime.Coordinator.ReviewCareerPowerAsync(selection!,
                    selection!.Catalog!.Choices[0].Targets[0], () => true, default);
                Require(review is not null, "729 review setup failed.");
                var unknown = await runtime.Coordinator.ConfirmCareerMagicAsync(review!, () => true, default);
                Require(unknown?.Status == CareerMagicStatus.Unknown && tx.Commits == 1,
                    "729 lost response did not retain one uncertain commit.");
                var pending = journal.Read(issuedOwner, runtime.Id)!;
                Require(pending.Operation == inner.Operation, "729 operation changed at durable write.");
                tx.ExpectedPlan = JsonSerializer.Serialize<object>(initiation ? pending.Initiation! : pending.Power!);
                string path = JournalPath729(directory, issuedOwner, runtime.Id);
                byte[] bytes = File.ReadAllBytes(path);
                int catalogReads = tx.Reads, reviews = tx.Reviews, quotes = tx.Quotes;

                // Uncertainty survives repeated store/screen reopen. Every attempt must lookup
                // the exact old operation and full plan, never quote, review, or commit again.
                foreach (string failure in new[] { "Unavailable", "Missing", "Conflict", "IdempotencyConflict",
                    "Corrupt", "throw", "applied-without-receipt", "mismatched-receipt" })
                {
                    journal = new CareerMagicPendingStore(directory);
                    SetMagicDependency(runtime.Coordinator, "_careerMagicPendingStore", journal);
                    var reopened = await runtime.Coordinator.LoadCareerMagicAsync(() => true, default);
                    Require(reopened?.Pending is not null && reopened.Catalog is null,
                        "729 reopen required source availability or dropped pending.");
                    tx.Failure = failure;
                    var resolution = await runtime.Coordinator.RecoverCareerMagicAsync(reopened!,
                        pending, () => true, default);
                    Require(resolution?.Status == CareerMagicStatus.Unknown, "729 resolved " + failure);
                    Require(!await runtime.Coordinator.FinishCareerMagicAsync(reopened!, resolution!,
                        () => true, default), "729 finished uncertain " + failure);
                    Require(File.ReadAllBytes(path).SequenceEqual(bytes), "729 uncertainty rewrote/dropped intent.");
                    Require(tx.Commits == 1 && tx.Reads == catalogReads && tx.Reviews == reviews
                        && tx.Quotes == quotes && owners.ActiveLeases == 0, "729 recovery redispatched or requoted.");
                    Require(tx.Violations.Count == 0, string.Join("; ", tx.Violations));
                }

                var beforeAba = await runtime.Coordinator.LoadCareerMagicAsync(() => true, default);
                int lookups = tx.LookupOwners.Count;
                CareerMagicPending[] alterations = initiation
                    ? [pending with { Initiation = pending.Initiation! with { TransactionId = Guid.NewGuid() } },
                        pending with { Initiation = pending.Initiation! with
                        { Quote = pending.Initiation.Quote with { KarmaCost = pending.Initiation.Quote.KarmaCost + 1 } } }]
                    : [pending with { Power = pending.Power! with { ResultCharacterDigest = new string('b', 64) } },
                        pending with { Power = pending.Power! with
                        { Command = pending.Power.Command with { TransactionId = Guid.NewGuid() } } }];
                foreach (var altered in alterations)
                    Require(await runtime.Coordinator.RecoverCareerMagicAsync(beforeAba!, altered,
                        () => true, default) is null && tx.LookupOwners.Count == lookups,
                        "729 admitted an in-memory plan different from the retained bytes.");

                owners.Set(new OwnerScope("other-owner-729"));
                Require(await runtime.Coordinator.RecoverCareerMagicAsync(beforeAba!, pending,
                    () => true, default) is null && tx.LookupOwners.Count == lookups,
                    "729 wrong current owner reached lookup.");
                owners.Set(OwnerScope.LocalSingleUser);
                Require(owners.Capture() != issuedOwner, "729 ABA fixture did not advance revision.");
                Require(await runtime.Coordinator.RecoverCareerMagicAsync(beforeAba!, pending,
                    () => true, default) is null && tx.LookupOwners.Count == lookups,
                    "729 retained pre-ABA screen reached lookup.");

                // Re-enter through the real owner initialization: loading a workspace alone
                // intentionally cannot replace the session's retired owner stamp.
                // Reflection invokes existing coordinator paths; no display state is overwritten.
                Require(await InitializeFreshWorkspaceOwnerAsync(runtime.Coordinator),
                    "729 fresh owner initialization failed.");
                await ((IOwnerBoundWorkspaceRefreshPresenter)runtime.Presenter)
                    .LoadAsync(owners.Capture(), runtime.Id, default);
                await (Task)typeof(RunnerSessionCoordinator).GetMethod("SyncShellAsync",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(runtime.Coordinator,
                        new object[] { CancellationToken.None })!;
                var fresh = await runtime.Coordinator.LoadCareerMagicAsync(() => true, default);
                Require(fresh?.Pending is not null && fresh.Display.DisplayOwnerContext == owners.Capture(),
                    "729 fresh ABA display setup failed.");
                inner.FailLookup = false;
                tx.Failure = null;
                var saved = await runtime.Coordinator.RecoverCareerMagicAsync(fresh!, pending, () => true, default);
                Require(saved?.Status == CareerMagicStatus.Saved && tx.Commits == 1
                    && tx.LookupOwners.Last() == owners.Capture()
                    && tx.LookupOwners.Last() != issuedOwner, "729 recovery reused disk/old authority or redispatched.");
                Require(File.ReadAllBytes(path).SequenceEqual(bytes), "729 lookup alone cleared intent.");
                Require(await runtime.Coordinator.FinishCareerMagicAsync(fresh!, saved!, () => true, default),
                    "729 exact receipt + fresh presenter did not finish.");
                Require(journal.Read(owners.Capture(), runtime.Id) is null && tx.Commits == 1
                    && tx.Operations.All(x => x == pending.Operation) && owners.ActiveLeases == 0
                    && tx.Violations.Count == 0,
                    "729 finish changed operation, repeated commit, or leaked lease.");
            }
        });
    }

    private sealed class TrackingMagic729(ICareerMagicTransactions inner, ControlledLinkedOwner owners)
        : ICareerMagicTransactions
    {
        public int Commits, Reads, Reviews, Quotes;
        public string? Failure, ExpectedPlan;
        public readonly List<OwnerContextStamp> LookupOwners = [];
        public readonly List<Guid> Operations = [];
        public readonly List<string> Violations = [];
        public CharacterCareerMagicRead? Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
        { Reads++; return inner.Read(owner, workspace); }
        public CharacterCareerPowerReview ReviewPower(OwnerContextStamp owner, CharacterWorkspaceId workspace,
            CharacterCareerPowerCommand command)
        { Reviews++; return inner.ReviewPower(owner, workspace, command); }
        public CharacterCareerInitiationQuote? QuoteInitiation(OwnerContextStamp owner, CharacterWorkspaceId workspace,
            CharacterCareerInitiationSelection selection)
        { Quotes++; return inner.QuoteInitiation(owner, workspace, selection); }
        public CharacterCareerPowerResult CommitPower(OwnerContextStamp owner, CharacterCareerPowerPlan plan)
        { Commits++; return inner.CommitPower(owner, plan); }
        public CharacterCareerInitiationResult CommitInitiation(OwnerContextStamp owner, CharacterCareerInitiationPlan plan)
        { Commits++; return inner.CommitInitiation(owner, plan); }
        private void Observe(OwnerContextStamp owner, Guid operation, object plan)
        {
            LookupOwners.Add(owner);
            Operations.Add(operation);
            // The coordinator intentionally catches lookup exceptions as Unknown. Record
            // invariant violations for assertions OUTSIDE that catch boundary.
            if (owner != owners.Capture()) Violations.Add("729 lookup did not receive fresh live owner.");
            if (ExpectedPlan is not null && JsonSerializer.Serialize(plan) != ExpectedPlan)
                Violations.Add("729 lookup changed complete plan identity.");
            if (Failure == "throw") throw new IOException("729 controlled lookup failure.");
        }
        public CharacterCareerPowerResult LookupPower(OwnerContextStamp owner, CharacterCareerPowerPlan plan)
        {
            Observe(owner, plan.Command.TransactionId, plan);
            if (Failure == "applied-without-receipt") return new(CharacterCareerPowerOutcome.Applied);
            if (Failure == "mismatched-receipt")
                return new(CharacterCareerPowerOutcome.Replayed,
                    new(plan with { ResultCharacterDigest = new string('b', 64) }, [], new('a', 64), new('a', 64)));
            return Failure is not null ? new(Enum.Parse<CharacterCareerPowerOutcome>(Failure))
                : inner.LookupPower(owner, plan);
        }
        public CharacterCareerInitiationResult LookupInitiation(OwnerContextStamp owner, CharacterCareerInitiationPlan plan)
        {
            Observe(owner, plan.TransactionId, plan);
            if (Failure == "applied-without-receipt") return new(CharacterCareerInitiationOutcome.Applied);
            if (Failure == "mismatched-receipt")
                return new(CharacterCareerInitiationOutcome.Replayed, new(
                    plan with { Quote = plan.Quote with { KarmaCost = plan.Quote.KarmaCost + 1 } },
                    Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, new('a', 64), new('a', 64), new('a', 64)));
            return Failure is not null ? new(Enum.Parse<CharacterCareerInitiationOutcome>(Failure))
                : inner.LookupInitiation(owner, plan);
        }
    }
}
