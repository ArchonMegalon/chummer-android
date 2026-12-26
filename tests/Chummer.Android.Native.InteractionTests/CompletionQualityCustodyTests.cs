using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Run.Contracts.Completion;

internal static partial class AfterRunAuthorityHarness
{
    private static CompletionRoundCustody QualityCustody8534()
    {
        var row = RoundCustody();
        var open = row.Original with { Open = row.Original.Open! with
        {
            QualityReviewSchema = CompletionQualityBundleQuote.SchemaV1,
            Limits = new(4, 3, CompletionRoundLimits.MaximumSupportedSeconds)
        } };
        return row with { Original = open, LastCommand = open, InputsDigest = QualityChoice8532().InputsSnapshotDigest };
    }

    private static AndroidCompletionRoundResult QualityCustodyReply8534(CompletionRoundCustody row,
        long revision, bool confirmed = false, CompletionQualityBundleSelection? selection = null)
    {
        var response = QualityReply8532(row.Original with { Open = null }, selection ?? QualityChoice8532(), revision, confirmed);
        var deadline = row.Quality?.DeadlineUtc ?? DateTimeOffset.UtcNow.AddMinutes(10);
        return new(AndroidCompletionRoundOutcome.Response, response with
        {
            DeadlineUtc = deadline,
            QualityBundle = response.QualityBundle! with { ExpiresUtc = deadline.AddHours(24).AddSeconds(-600) }
        });
    }

    private static CompletionRoundRequest QualityCommand8534(CompletionRoundCustody row, bool confirm = false,
        CompletionQualityBundleSelection? selection = null)
        => row.Original with { Open = null, Quality = new(confirm ? "33333333333333333333333333333333"
            : "22222222222222222222222222222222", row.Quality!.Revision,
            selection ?? row.Quality.Selection, confirm ? row.Quality.ReviewDigest : null, confirm) };

    private static CompletionRoundCustody SeedQuality8534(CreationCompletionCustodyJournal journal,
        CompletionQualityBundleSelection? selection = null)
    {
        var original = QualityCustody8534();
        RoundAssert(journal.BeginRound(original), "Quality Open admission failed.");
        var paid = RoundDispatch(journal, original);
        RoundAssert(journal.ObserveQualityRound(paid, RoundOwner,
            QualityCustodyReply8534(paid, 0, selection: selection), out var seeded), "Initial Quality quote was not retained.");
        RoundAssert(seeded!.LastCommand == paid.LastCommand && seeded.Original == paid.Original,
            "Quality quote replaced the original paid fence.");
        return seeded;
    }

    private static void RunCompletionQualityCustodyCases()
    {
        QualityCustodyRecoversExactCommand8534();
        QualityCustodyRefusesForeignAndUncertain8534();
        QualityCustodyCapacityPreservesRecovery8534();
        QualityCustodyWriteFailurePreservesPending8534();
        QualityCustodyCorruptionIsNotNewWork8534();
        QualityCustodyExpiredConfirmationRestarts8534(pending: false);
        QualityCustodyExpiredConfirmationRestarts8534(pending: true);
        QualityCustodyExpiredUnconfirmedRemainsFenced8534();
    }

    private static CompletionRoundCustody ConfirmQualityCustody8534(CreationCompletionCustodyJournal journal,
        CompletionRoundCustody row, OwnerContextStamp owner, bool pending)
    {
        RoundAssert(journal.BeginQualityCommand(row, owner, QualityCommand8534(row), out var reviewing),
            "SETUP quality review was not retained.");
        RoundAssert(journal.ObserveQualityRound(reviewing!, owner, QualityCustodyReply8534(reviewing!, 1), out var reviewed),
            "SETUP quality review was not acknowledged.");
        RoundAssert(journal.BeginQualityCommand(reviewed!, owner, QualityCommand8534(reviewed!, true), out var confirming),
            "SETUP quality confirmation was not retained.");
        if (pending) return confirming!;
        RoundAssert(journal.ObserveQualityRound(confirming!, owner, QualityCustodyReply8534(confirming!, 2, true), out var confirmed),
            "SETUP quality confirmation was not acknowledged.");
        return confirmed!;
    }

    private static CompletionRoundCustody AgeQualityCustody8534(string path, CompletionRoundCustody row)
    {
        // Arrange an elapsed quote in the synthetic persisted fixture. No live
        // clock sleeps, hosted claims or production repair paths participate.
        var aged = row with { Quality = row.Quality! with
        {
            DeadlineUtc = row.Quality!.DeadlineUtc.AddDays(-2),
            ExpiresUtc = row.Quality.ExpiresUtc.AddDays(-2)
        } };
        File.WriteAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName), RoundHistoricalEnvelope([aged]));
        return aged;
    }

    private static void QualityCustodyExpiredConfirmationRestarts8534(bool pending)
        => WithRoundJournal((path, journal) =>
        {
            var beforeRestart = ConfirmQualityCustody8534(journal, SeedQuality8534(journal), RoundOwner, pending);
            AgeQualityCustody8534(path, beforeRestart);
            var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            var row = cold.ReadActiveRounds().Single();
            var owner = new OwnerContextStamp(RoundOwner.Owner, "expired-quality-restart", 0);
            var good = QualityCustodyReply8534(row, 2, true);
            var response = good.Response!;
            var status = response.QualityBundle!;
            RoundAssert(status.ExpiresUtc < DateTimeOffset.UtcNow, "SETUP quote must have expired before restart.");
            byte[] before = File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName));
            foreach (var bad in new[]
            {
                good with { Outcome = AndroidCompletionRoundOutcome.Uncertain },
                good with { RequiresStatusReconciliation = true },
                good with { Error = AndroidCompletionRoundError.VersionConflict },
                good with { Response = response with { OpenId = Guid.NewGuid().ToString("N") } },
                good with { Response = response with { Version = response.Version + 1 } },
                good with { Response = response with { NextRound = response.NextRound + 1 } },
                good with { Response = response with { PaidStatus = "Pending" } },
                good with { Response = response with { PendingRound = 2 } },
                good with { Response = response with { QualityBundle = status with { Revision = 3 } } },
                good with { Response = response with { QualityBundle = status with
                    { ExpiresUtc = status.ExpiresUtc.AddMinutes(1) } } },
                good with { Response = response with { QualityBundle = status with { LastOperation = status.LastOperation! with
                    { OperationId = "44444444444444444444444444444444" } } } },
                good with { Response = response with { QualityBundle = status with { LastOperation = status.LastOperation! with
                    { CommandDigest = new string('f', 64) } } } },
                good with { Response = response with { QualityBundle = status with { Selection = status.Selection! with
                    { CandidateDigest = CharacterCreationFinalizationDigest.Compute("other-candidate") } } } }
            })
                RoundAssert(!cold.ObserveQualityRound(row, owner, bad, out _)
                    && CompletionRoundSettlement.Observe(row, owner, bad) is null,
                    "Expiry admitted an ambiguous or foreign terminal response.");
            foreach (var foreign in new[]
            {
                new OwnerContextStamp(new OwnerScope("foreign-quality"), "foreign", 0),
                new OwnerContextStamp(RoundOwner.Owner, RoundOwner.AuthorityInstanceId, RoundOwner.TransitionRevision + 1)
            })
                RoundAssert(!cold.ObserveQualityRound(row, foreign, good, out _)
                    && CompletionRoundSettlement.Observe(row, foreign, good) is null,
                    "Expired acknowledgement crossed the owner/ABA boundary.");
            RoundAssert(!cold.BeginQualityCommand(row, owner, QualityCommand8534(row, true), out _)
                && !cold.BeginRound(RoundCustody()) && cold.IsAvailable
                && before.SequenceEqual(File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName))),
                "Expiry, refusal or restart retired/replaced the original fence.");
            RoundAssert(cold.ObserveQualityRound(row, owner, good, out var confirmed)
                && confirmed!.Quality is { Confirmed: true, PendingCommand: null },
                "Exact expired confirmation could not be reconciled after restart.");
            var settled = CompletionRoundSettlement.Observe(confirmed!, owner, good);
            RoundAssert(settled is not null && cold.ReadActiveRounds().Length == 1
                && !cold.BeginRound(RoundCustody()), "Observation alone retired the paid request.");
            RoundAssert(cold.RetireRound(settled!, owner, CompletionRoundDisposition.Discarded),
                "Explicit discard could not retire an authenticated expired confirmation.");
            var again = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            var history = again.ReadRounds().Single();
            RoundAssert(history.Retirement?.ResponseDigest == settled!.ResponseDigest
                && history.LastCommand == beforeRestart.LastCommand && again.ReadActiveRounds().Length == 0
                && !again.BeginRound(beforeRestart with { Quality = null, LastCommand = beforeRestart.Original })
                && again.BeginRound(RoundCustody()), "Retirement lost the original no-replay history.");
            Console.WriteLine("PASS expired exact Quality confirmation restart, explicit discard and ambiguity fences (pending=" + pending + ")");
        });

    private static void QualityCustodyExpiredUnconfirmedRemainsFenced8534()
        => WithRoundJournal((path, journal) =>
        {
            var row = SeedQuality8534(journal);
            AgeQualityCustody8534(path, row);
            var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            row = cold.ReadActiveRounds().Single();
            byte[] before = File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName));
            var owner = new OwnerContextStamp(RoundOwner.Owner, "unconfirmed-expired-restart", 0);
            RoundAssert(!cold.BeginQualityCommand(row, owner, QualityCommand8534(row, true), out _)
                && !cold.ObserveQualityRound(row, owner, QualityCustodyReply8534(row, 0), out _)
                && !cold.ObserveQualityRound(row, owner, QualityCustodyReply8534(row, 2, true), out _)
                && CompletionRoundSettlement.Observe(row, owner, QualityCustodyReply8534(row, 2, true)) is null
                && !cold.BeginRound(RoundCustody())
                && before.SequenceEqual(File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName))),
                "Mere expiry or a foreign confirmation retired unconfirmed custody.");
            Console.WriteLine("PASS expired unconfirmed Quality restart retains the original fence without resubmission");
        });

    private static void QualityCustodyRecoversExactCommand8534()
        => WithRoundJournal((path, journal) =>
        {
            var row = SeedQuality8534(journal);
            var paid = row.LastCommand;
            var ids = new[] { "quality-A" };
            var command = QualityCommand8534(row, selection: QualityChoice8532(ids));
            RoundAssert(journal.BeginQualityCommand(row, RoundOwner, command, out var pending), "Review was not flushed.");
            ids[0] = "mutated-after-capture";
            var coldOwner = new OwnerContextStamp(RoundOwner.Owner, "quality-cold-process", 0);
            var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            row = cold.ReadActiveRounds().Single();
            RoundAssert(row.LastCommand == paid && row.Quality!.PendingCommand!.Quality!.OperationId == command.Quality!.OperationId
                && row.Quality.PendingCommand.Quality.Selection.SelectedOptionIds.Single() == "quality-A",
                "Restart changed the paid selector or captured Quality command.");
            byte[] before = File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName));
            RoundAssert(cold.ObserveQualityRound(row, coldOwner, QualityCustodyReply8534(row, 0), out var stillPending)
                && stillPending!.Quality!.PendingCommand is not null
                && before.SequenceEqual(File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName))),
                "A pre-acknowledgement read cleared or rewrote the pending command.");
            RoundAssert(cold.ObserveQualityRound(row, coldOwner, QualityCustodyReply8534(row, 1), out var reviewed)
                && reviewed!.Quality!.PendingCommand is null && reviewed.Quality.OperationIds.Length == 1,
                "Exact review receipt did not settle its command.");
            row = reviewed!;
            RoundAssert(CompletionRoundSettlement.Observe(row, coldOwner, QualityCustodyReply8534(row, 2, true)) is null,
                "An unpersisted confirmation became disposition authority.");
            RoundAssert(cold.BeginQualityCommand(row, coldOwner, QualityCommand8534(row, true), out pending),
                "Explicit confirmation was not flushed.");
            var restarted = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            row = restarted.ReadActiveRounds().Single();
            var recovered = QualityCustodyReply8534(row, 2, true);
            RoundAssert(restarted.ObserveQualityRound(row, coldOwner, recovered, out var confirmed)
                && confirmed!.Quality is { Confirmed: true, PendingCommand: null }
                && confirmed.LastCommand == paid && confirmed.Quality.OperationIds.Length == 2,
                "Cold acknowledgement did not retain the exact confirmed decision.");
            row = confirmed!;
            before = File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName));
            RoundAssert(restarted.ObserveQualityRound(row, coldOwner, recovered, out _)
                && before.SequenceEqual(File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName))),
                "Repeated acknowledgement changed durable bytes.");
            RoundAssert(!restarted.BeginQualityCommand(row, coldOwner, QualityCommand8534(row), out _),
                "A confirmed bundle reopened for another decision.");
            var settled = CompletionRoundSettlement.Observe(row, coldOwner, recovered);
            RoundAssert(settled is not null && restarted.RetireRound(settled, coldOwner, CompletionRoundDisposition.Discarded),
                "Deserialized selection arrays prevented exact settled disposition.");
            RoundAssert(restarted.RetireRound(settled!, coldOwner, CompletionRoundDisposition.Discarded)
                && !restarted.ObserveQualityRound(row, coldOwner, recovered, out _),
                "Retired Quality history could be reopened.");
            string bytes = File.ReadAllText(Path.Combine(path, CreationCompletionCustodyJournal.FileName));
            RoundAssert(!bytes.Contains("DecisionJson") && !bytes.Contains("CandidateAdvice") && !bytes.Contains("PositiveBudget"),
                "Journal serialized provider output, preview or Core quote.");
            Console.WriteLine("PASS Quality command capture, cold exact acknowledgement, no replay, confirmed settlement and structural retirement");
        });

    private static void QualityCustodyRefusesForeignAndUncertain8534()
        => WithRoundJournal((path, journal) =>
        {
            var row = SeedQuality8534(journal);
            var command = QualityCommand8534(row);
            var foreign = new OwnerContextStamp(new OwnerScope("other-quality-owner"), "other-process", 0);
            var aba = new OwnerContextStamp(RoundOwner.Owner, RoundOwner.AuthorityInstanceId, RoundOwner.TransitionRevision + 1);
            foreach (var owner in new[] { foreign, aba })
                RoundAssert(!journal.BeginQualityCommand(row, owner, command, out _), "Foreign owner/ABA dispatched Quality work.");
            foreach (var bad in new[]
            {
                command with { OpenId = Guid.NewGuid().ToString("N") },
                command with { Round = 2, ExpectedVersion = 3 },
                command with { Quality = command.Quality! with { ExpectedRevision = 1 } },
                command with { Quality = command.Quality! with { Selection = command.Quality!.Selection with
                    { InputsSnapshotDigest = "sha256:" + new string('f', 64) } } },
                command with { Quality = command.Quality! with { Selection = command.Quality!.Selection with
                    { CandidateDigest = "sha256:" + new string('f', 64) } } }
            }) RoundAssert(!journal.BeginQualityCommand(row, RoundOwner, bad, out _), "Mismatched Quality command was retained.");
            RoundAssert(journal.BeginQualityCommand(row, RoundOwner, command, out var pending), "SETUP pending command failed.");
            row = pending!;
            var good = QualityCustodyReply8534(row, 1);
            var response = good.Response!;
            byte[] before = File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName));
            foreach (var bad in new[]
            {
                good with { Outcome = AndroidCompletionRoundOutcome.Uncertain },
                good with { RequiresStatusReconciliation = true },
                good with { Error = AndroidCompletionRoundError.VersionConflict },
                good with { Response = response with { Version = 7 } },
                good with { Response = response with { NextRound = 3 } },
                good with { Response = response with { OpenId = Guid.NewGuid().ToString("N") } },
                good with { Response = response with { DeadlineUtc = response.DeadlineUtc!.Value.AddSeconds(1) } },
                good with { Response = response with { QualityBundle = response.QualityBundle! with
                    { LastOperation = response.QualityBundle.LastOperation! with { OperationId = "44444444444444444444444444444444" } } } },
                good with { Response = response with { QualityBundle = response.QualityBundle! with
                    { LastOperation = response.QualityBundle.LastOperation! with { CommandDigest = new string('f', 64) } } } }
            }) RoundAssert(!journal.ObserveQualityRound(row, RoundOwner, bad, out _), "Foreign/uncertain observation cleared a Quality fence.");
            RoundAssert(!journal.ObserveQualityRound(row, foreign, good, out _)
                && !journal.ObserveQualityRound(row, aba, good, out _)
                && !journal.BeginQualityCommand(row, RoundOwner, command, out _)
                && journal.IsAvailable && before.SequenceEqual(File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName))),
                "Refusal corrupted custody or replaced a pending command.");
            RoundAssert(journal.ObserveQualityRound(row, RoundOwner, good, out var reviewed), "Recovery failed after refused observations.");
            row = reviewed!;
            RoundAssert(!journal.BeginQualityCommand(row, RoundOwner, QualityCommand8534(row), out _),
                "A completed operation ID was reused for another revision.");
            Console.WriteLine("PASS Quality ownership, source, revision, receipt and uncertain-outcome refusals preserve exact pending bytes");
        });

    private static void QualityCustodyCapacityPreservesRecovery8534()
        => WithRoundJournal((path, journal) =>
        {
            // Include the Apply reservation in the 64 KiB budget. A small
            // status observation must still fit when the large command does not.
            for (int i = 0; i < 7; i++)
            {
                var original = RoundCustody();
                var open = original.Original with { Open = original.Original.Open! with
                    { Intent = original.Original.Open.Intent with { Concept = new string('x', 4800) } } };
                original = original with { Original = open, LastCommand = open };
                RoundAssert(journal.BeginRound(original), "SETUP padded history failed.");
                var paid = RoundDispatch(journal, original);
                RoundAssert(journal.RetireRound(CompletionRoundSettlement.Observe(paid, RoundOwner, RoundSettled(paid))!,
                    RoundOwner, CompletionRoundDisposition.Discarded), "SETUP padded retirement failed.");
            }
            var selection = QualityChoice8532(Enumerable.Range(0, 30).Select(i => new string('q', 220) + i).ToArray());
            var row = SeedQuality8534(journal, selection);
            byte[] before = File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName));
            var command = QualityCommand8534(row);
            RoundAssert(JsonSerializer.SerializeToUtf8Bytes(command, RoundTestJson).Length <= 8192,
                "Capacity fixture exceeded the independent transport bound.");
            RoundAssert(!journal.BeginQualityCommand(row, RoundOwner, command, out _)
                && journal.IsAvailable && before.SequenceEqual(File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName)))
                && journal.ReadRounds().Length == 8,
                "Full journal erased history, admitted an oversized write or disabled read-only recovery.");
            RoundAssert(journal.ObserveQualityRound(row, RoundOwner, QualityCustodyReply8534(row, 0, selection: selection), out _),
                "Full journal could not observe its unchanged quote.");
            Console.WriteLine("PASS 64-KiB Quality capacity refusal preserves all history and read-only recovery");
        });

    private static void QualityCustodyWriteFailurePreservesPending8534()
    {
        bool fail = false;
        WithRoundJournal((path, journal) =>
        {
            var row = SeedQuality8534(journal);
            var command = QualityCommand8534(row);
            fail = true;
            bool threw = false;
            try { journal.BeginQualityCommand(row, RoundOwner, command, out _); }
            catch (IOException) { threw = true; }
            RoundAssert(threw && !journal.IsAvailable, "Failed Quality sync was acknowledged as durable dispatch permission.");
            var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            var stored = cold.ReadActiveRounds().Single();
            RoundAssert(stored.Quality!.PendingCommand!.Quality!.OperationId == command.Quality!.OperationId
                && stored.LastCommand == row.LastCommand && !cold.BeginQualityCommand(stored, RoundOwner, command, out _),
                "Cold recovery erased or replaced the uncertain flushed command.");
            Console.WriteLine("PASS failed Quality sync latches closed and cold recovery preserves the original pending command");
        }, _ => { if (fail) throw new IOException("Synthetic Quality directory sync failure."); });
    }

    private static void QualityCustodyCorruptionIsNotNewWork8534()
        => WithRoundJournal((path, journal) =>
        {
            var row = SeedQuality8534(journal);
            RoundAssert(journal.BeginQualityCommand(row, RoundOwner, QualityCommand8534(row), out _), "SETUP pending failed.");
            string file = Path.Combine(path, CreationCompletionCustodyJournal.FileName);
            File.AppendAllText(file, "corrupt");
            var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            RoundAssert(!cold.IsAvailable && File.ReadAllText(file).EndsWith("corrupt", StringComparison.Ordinal),
                "Corrupt Quality custody was silently replaced or treated as first use.");
            Console.WriteLine("PASS corrupt Quality custody remains preserved and unavailable");
        });
}
