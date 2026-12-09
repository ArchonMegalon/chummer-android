using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Presentation.Creation;
using Chummer.Run.Contracts.Completion;

internal static partial class AfterRunAuthorityHarness
{
    // Real production journal/contract types, synthetic admitted-response inputs.
    // These cases prove local custody only, not provider authentication or Core Apply.
    public static void RunCompletionRoundRetirementCases()
    {
        foreach (var disposition in Enum.GetValues<CompletionRoundDisposition>())
            RoundRetirementAllowsIntentionalSuccessor(disposition);
        RoundRetirementRejectsUnsettledAndForeignResults();
        RoundRetirementChecksOwnerAndExactDispatch();
        RoundRetirementChecksDigestFamilies();
        RoundRetirementRejectsAdvancingHistory();
        RoundRetirementRetainsHistoryAtCapacity();
        RoundRetirementPreservesFenceOnWriteFailure();
        RoundRetirementRejectsCorruptHistory();
        RunCompletionQualityCustodyCases();
    }

    private static readonly OwnerContextStamp RoundOwner =
        new(new OwnerScope("completion-retirement-test"), "process-one", 4);

    private static CompletionRoundCustody RoundCustody()
    {
        var open = new CompletionRoundRequest("chummer.completion-round/v1", "test-installation",
            Guid.NewGuid().ToString("N"), new(
                new("test-runner", 7, new string('b', 64), new string('a', 64)), "complete",
                new("street-samurai", "Synthetic journal test", null, null, 0, 0m, 0m, 0),
                new(4, 3, 120)));
        return new(RoundOwner.Owner.Value, RoundOwner.AuthorityInstanceId, RoundOwner.TransitionRevision,
            "test-runner", 7, 7, CharacterCreationFinalizationDigest.Compute("inputs"),
            CharacterCreationFinalizationDigest.Compute("scope"), open, open);
    }

    private static CompletionRoundCustody RoundDispatch(CreationCompletionCustodyJournal journal,
        CompletionRoundCustody row)
        {
            var candidate = journal.AdvanceRound(row, row.Original with { Open = null, Round = 1, ExpectedVersion = 1 });
            return journal.AdvanceRound(candidate, row.Original with { Open = null, Round = 2, ExpectedVersion = 3 });
        }

    private static AndroidCompletionRoundResult RoundSettled(CompletionRoundCustody row)
        => new(AndroidCompletionRoundOutcome.Response,
            new(row.Original.Schema, row.Original.OpenId, 5, nameof(CompletionOodaOutcome.ReadyForReview),
                2, null, false, false, "review-ready-or-closed", "not-queued", 0,
                DateTimeOffset.UtcNow.AddMinutes(2), row.Original.Open!.Limits,
                [new("candidate", "accepted", [], new string('c', 64))],
                new("candidate", "{\"candidateId\":\"candidate\"}")) { PaidStatus = "Completed" });

    private static void WithRoundJournal(Action<string, CreationCompletionCustodyJournal> action,
        Action<string>? sync = null)
    {
        string root = Directory.CreateTempSubdirectory("chummer-round-retirement-").FullName;
        try
        {
            string path = Path.Combine(root, "private");
            var journal = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path, sync);
            RoundAssert(journal.IsAvailable, "Private fixture failed to initialize.");
            action(path, journal);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static void RoundRetirementAllowsIntentionalSuccessor(CompletionRoundDisposition disposition)
        => WithRoundJournal((path, journal) =>
        {
            var original = RoundCustody();
            RoundAssert(journal.BeginRound(original), "First operation admission failed.");
            byte[] legacy = File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName));
            RoundAssert(!System.Text.Encoding.UTF8.GetString(legacy).Contains("Retirement"),
                "Nullable disposition changed pre-retirement canonical bytes.");
            var row = RoundDispatch(journal, original);
            var response = RoundSettled(row);
            var witnessed = CompletionRoundSettlement.Observe(row, RoundOwner, response);
            RoundAssert(witnessed is not null, "Settled result was not observed.");
            RoundAssert(journal.ReadActiveRounds().Single() == row && !journal.BeginRound(RoundCustody()),
                "Merely observing settlement authorized another paid request.");
            RoundAssert(journal.RetireRound(witnessed!, RoundOwner, disposition),
                "Explicit settled disposition failed.");
            var retired = journal.ReadRounds().Single();
            RoundAssert(retired.Original == original.Original && retired.LastCommand == row.LastCommand
                && retired.Retirement?.Disposition == disposition && journal.ReadActiveRounds().Length == 0,
                "Disposition erased or changed the original paid fence.");
            byte[] beforeRetry = File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName));
            RoundAssert(journal.RetireRound(witnessed!, RoundOwner, disposition)
                && beforeRetry.SequenceEqual(File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName))),
                "Same explicit disposition was not byte-stable.");
            var opposite = disposition == CompletionRoundDisposition.Discarded
                ? CompletionRoundDisposition.AppliedDraft : CompletionRoundDisposition.Discarded;
            RoundAssert(!journal.RetireRound(witnessed!, RoundOwner, opposite), "Disposition could be rewritten.");
            var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            RoundAssert(cold.ReadRounds().Single() == retired && !cold.BeginRound(original),
                "Restart forgot history or reused an old OpenId.");
            var next = RoundCustody();
            RoundAssert(cold.BeginRound(next) && cold.ReadActiveRounds().Single() == next
                && cold.ReadRounds().Length == 2, "Explicit successor was not independently retained.");
            RoundAssert(!cold.BeginRound(RoundCustody()), "An active successor admitted a competing job.");
            Console.WriteLine("PASS settled " + disposition + ", history retention, explicit successor and restart");
        });

    private static void RoundRetirementRejectsUnsettledAndForeignResults()
        => WithRoundJournal((path, journal) =>
        {
            var original = RoundCustody();
            RoundAssert(journal.BeginRound(original), "SETUP admission failed.");
            var row = RoundDispatch(journal, original);
            var valid = RoundSettled(row);
            var response = valid.Response!;
            AndroidCompletionRoundResult[] rejected =
            [
                valid with { Outcome = AndroidCompletionRoundOutcome.Uncertain },
                valid with { Outcome = AndroidCompletionRoundOutcome.Canceled },
                valid with { Outcome = AndroidCompletionRoundOutcome.InvalidResponse },
                valid with { Error = AndroidCompletionRoundError.VersionConflict },
                valid with { RequiresStatusReconciliation = true },
                valid with { Response = null },
                valid with { Response = response with { State = "not-found", CandidateAdvice = null } },
                valid with { Response = response with { State = "deadline", CandidateAdvice = null } },
                valid with { Response = response with { CancellationRequested = true } },
                valid with { Response = response with { PendingRound = 1 } },
                valid with { Response = response with { CanDispatch = true } },
                valid with { Response = response with { CandidateAdvice = null } },
                valid with { Response = response with { PaidStatus = "execution-unknown" } },
                valid with { Response = response with { Version = 2 } },
                valid with { Response = response with { NextRound = 3 } },
                valid with { Response = response with { NextRound = 1 } },
                valid with { Response = response with { OpenId = Guid.NewGuid().ToString("N") } },
                valid with { Response = response with { Schema = "chummer.completion-round/v2" } },
                valid with { Response = response with { Limits = new(3, 2, 120) } }
            ];
            byte[] before = File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName));
            foreach (var bad in rejected)
                RoundAssert(CompletionRoundSettlement.Observe(row, RoundOwner, bad) is null,
                    "Uncertain, canceled or mismatched result became settlement.");
            RoundAssert(CompletionRoundSettlement.Observe(original, RoundOwner, valid) is null,
                "An undispatched Open became a settled round.");
            RoundAssert(CompletionRoundSettlement.Observe(row, RoundOwner,
                valid with { Response = response with { PaidStatus = null } }) is not null,
                "Legitimate cold settled status was rejected solely for omitted PaidStatus.");
            RoundAssert(before.SequenceEqual(File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName)))
                && journal.ReadActiveRounds().Single() == row, "Readback changed the paid fence.");
            Console.WriteLine("PASS " + rejected.Length + " unsettled/foreign refusal cases; readback never retires");
        });

    private static void RoundRetirementChecksOwnerAndExactDispatch()
        => WithRoundJournal((path, journal) =>
        {
            var original = RoundCustody();
            RoundAssert(journal.BeginRound(original), "SETUP admission failed.");
            var row = RoundDispatch(journal, original);
            var response = RoundSettled(row);
            var aba = new OwnerContextStamp(RoundOwner.Owner, RoundOwner.AuthorityInstanceId, 6);
            var foreign = new OwnerContextStamp(new OwnerScope("someone-else"), "process-two", 0);
            RoundAssert(CompletionRoundSettlement.Observe(row, aba, response) is null
                && CompletionRoundSettlement.Observe(row, foreign, response) is null, "Owner ABA/isolation failed.");
            var witness = CompletionRoundSettlement.Observe(row, RoundOwner, response)!;
            RoundAssert(!journal.RetireRound(witness, aba, CompletionRoundDisposition.Discarded)
                && !journal.RetireRound(witness, foreign, CompletionRoundDisposition.Discarded),
                "A witness survived a changed current owner.");
            var coldOwner = new OwnerContextStamp(RoundOwner.Owner, "new-process-authority", 0);
            RoundAssert(!journal.RetireRound(witness, coldOwner, CompletionRoundDisposition.Discarded),
                "An old in-memory witness was accepted by a new process.");
            var coldWitness = CompletionRoundSettlement.Observe(row, coldOwner, response);
            RoundAssert(coldWitness is not null, "Same-account cold readback could not be freshly witnessed.");
            var advanced = journal.AdvanceRound(row, row.Original with { Open = null, Round = 3, ExpectedVersion = 5 });
            RoundAssert(!journal.RetireRound(witness, RoundOwner, CompletionRoundDisposition.Discarded)
                && !journal.RetireRound(coldWitness!, coldOwner, CompletionRoundDisposition.Discarded)
                && journal.ReadActiveRounds().Single() == advanced, "A stale settled round retired a later dispatch.");
            Console.WriteLine("PASS owner ABA, cold authority and exact last-dispatch binding");
        });

    private static void RoundRetirementRetainsHistoryAtCapacity()
        => WithRoundJournal((path, journal) =>
        {
            for (int i = 0; i < RunnerSessionCoordinator.PendingCreationCompletionCapacity; i++)
            {
                var next = RoundCustody();
                RoundAssert(journal.BeginRound(next), "SETUP capacity admission failed.");
                var row = RoundDispatch(journal, next);
                RoundAssert(journal.RetireRound(CompletionRoundSettlement.Observe(row, RoundOwner, RoundSettled(row))!,
                    RoundOwner, CompletionRoundDisposition.Discarded), "SETUP capacity retirement failed.");
            }
            byte[] before = File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName));
            RoundAssert(!journal.BeginRound(RoundCustody()) && journal.IsAvailable
                && journal.ReadRounds().Length == RunnerSessionCoordinator.PendingCreationCompletionCapacity
                && before.SequenceEqual(File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName))),
                "Saturation silently evicted historical paid fences.");
            Console.WriteLine("PASS bounded saturation preserves all historical operations");
        });

    private static void RoundRetirementChecksDigestFamilies()
    {
        Func<CompletionRoundCustody, CompletionRoundCustody>[] mutations =
        [
            row => row with { InputsDigest = new string('a', 64) },
            row => row with { ScopeDigest = new string('b', 64) },
            row => WrongContinuation(row, "sha256:" + new string('a', 64)),
            row => WrongContinuation(row, new string('A', 64)),
            row => WrongContinuation(row, new string('a', 63))
        ];
        foreach (var mutate in mutations)
            WithRoundJournal((path, journal) =>
            {
                bool threw = false;
                try { journal.BeginRound(mutate(RoundCustody())); }
                catch (IOException) { threw = true; }
                RoundAssert(threw && !journal.IsAvailable, "Wrong digest family was admitted.");
            });
        Console.WriteLine("PASS distinct Core authority / continuation wire digest families");

        static CompletionRoundCustody WrongContinuation(CompletionRoundCustody row, string digest)
        {
            var request = row.Original with
            {
                Open = row.Original.Open! with
                {
                    Selection = row.Original.Open!.Selection with { ContinuationDigest = digest }
                }
            };
            return row with { Original = request, LastCommand = request };
        }
    }

    private static void RoundRetirementRejectsAdvancingHistory()
        => WithRoundJournal((path, journal) =>
        {
            var original = RoundCustody();
            RoundAssert(journal.BeginRound(original), "SETUP admission failed.");
            var row = RoundDispatch(journal, original);
            RoundAssert(journal.RetireRound(CompletionRoundSettlement.Observe(row, RoundOwner, RoundSettled(row))!,
                RoundOwner, CompletionRoundDisposition.Discarded), "SETUP retirement failed.");
            var retired = journal.ReadRounds().Single();
            RoundAssert(CompletionRoundSettlement.Observe(retired, RoundOwner, RoundSettled(row)) is null,
                "Retired operation became another fresh settlement.");
            byte[] before = File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName));
            bool threw = false;
            try { journal.AdvanceRound(retired, original.Original with { Open = null, Round = 3, ExpectedVersion = 5 }); }
            catch (IOException) { threw = true; }
            RoundAssert(threw && before.SequenceEqual(File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName))),
                "Historical paid operation could be dispatched again.");
            Console.WriteLine("PASS retired history cannot advance or mint another settlement");
        });

    private static void RoundRetirementPreservesFenceOnWriteFailure()
    {
        bool fail = false;
        WithRoundJournal((path, journal) =>
        {
            var original = RoundCustody();
            RoundAssert(journal.BeginRound(original), "SETUP admission failed.");
            var row = RoundDispatch(journal, original);
            var witness = CompletionRoundSettlement.Observe(row, RoundOwner, RoundSettled(row))!;
            fail = true;
            bool threw = false;
            try { journal.RetireRound(witness, RoundOwner, CompletionRoundDisposition.Discarded); }
            catch (IOException) { threw = true; }
            RoundAssert(threw && !journal.IsAvailable, "Failed disposition write was reported as success.");
            threw = false;
            try { journal.BeginRound(RoundCustody()); }
            catch (IOException) { threw = true; }
            RoundAssert(threw, "An uncertain disposition write admitted new work.");
            Console.WriteLine("PASS failed durable disposition latches unavailable without replay");
        }, _ => { if (fail) throw new IOException("Synthetic directory sync failure."); });
    }

    private static void RoundRetirementRejectsCorruptHistory()
        => WithRoundJournal((path, journal) =>
        {
            var original = RoundCustody();
            RoundAssert(journal.BeginRound(original), "SETUP admission failed.");
            var row = RoundDispatch(journal, original);
            RoundAssert(journal.RetireRound(CompletionRoundSettlement.Observe(row, RoundOwner, RoundSettled(row))!,
                RoundOwner, CompletionRoundDisposition.Discarded), "SETUP retirement failed.");
            string file = Path.Combine(path, CreationCompletionCustodyJournal.FileName);
            File.AppendAllText(file, "corrupt");
            var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            RoundAssert(!cold.IsAvailable, "Corrupt history was discarded or treated as a new journal.");
            Console.WriteLine("PASS corrupted retired history remains fail-closed");
        });

    private static void RoundAssert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
