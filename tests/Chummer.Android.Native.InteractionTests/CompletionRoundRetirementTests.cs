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
        RoundCareerLinkPreservesHistoricalJson();
        RoundCareerLinkRejectsMismatchedSettlements();
        RoundCareerLinkRejectsMalformedLinks();
        RoundCareerApplyRetiresAtomically(coldRestart: false);
        RoundCareerApplyRetiresAtomically(coldRestart: true);
        RoundCareerLinkRequiresExactCurrentCustody();
        RoundCareerRetirementRechecksApplyIdentity();
        RoundCareerRetirementChecksExistingDisposition();
        RoundCareerLegacyRowsRemainConservative();
        RoundCareerLinkHonorsCapacity();
        RoundCareerRetirementPreservesAtomicityOnFailure();
        RoundCareerLinkRejectsTamperedDisk();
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

    private static CompletionCustody RoundCareerApplyIdentity(CompletionRoundCustody paid, OwnerContextStamp owner)
        => new(Guid.NewGuid(), owner.Owner.Value, owner.Owner.IsLocalSingleUser,
            owner.AuthorityInstanceId, owner.TransitionRevision, CharacterCreationFinalizationDigest.Compute(owner),
            paid.Workspace, paid.ContentRevision, paid.SavedRevision, false, Guid.NewGuid().ToString("N"),
            CharacterCreationFinalizationDigest.Compute("career-command"),
            CharacterCreationFinalizationDigest.Compute("career-review"),
            CharacterCreationFinalizationDigest.Compute("career-plan"),
            CharacterCreationFinalizationDigest.Compute("career-receipt"));

    private static (CompletionRoundCustody Paid, CompletionRoundSettlement Settled,
        CompletionCustody Apply, AndroidCompletionRoundResult Result)
        RoundCareerFixture(CreationCompletionCustodyJournal journal, OwnerContextStamp? observedOwner = null)
    {
        var original = RoundCustody();
        RoundAssert(journal.BeginRound(original), "SETUP Career paid admission failed.");
        var paid = RoundDispatch(journal, original);
        var owner = observedOwner ?? RoundOwner;
        var result = RoundSettled(paid);
        var settled = CompletionRoundSettlement.Observe(paid, owner, result);
        RoundAssert(settled is not null, "SETUP Career settlement was not freshly witnessed.");
        var apply = RoundCareerApplyIdentity(paid, owner).WithCareerRound(settled);
        RoundAssert(apply.CareerRound is not null, "Matching new Career Apply omitted its exact round link.");
        return (paid, settled!, apply, result);
    }

    private static void RoundCareerRefusesWithoutWrite(string path, Func<bool> attempt, string message)
    {
        string file = Path.Combine(path, CreationCompletionCustodyJournal.FileName);
        byte[] before = File.ReadAllBytes(file);
        bool refused;
        try { refused = !attempt(); }
        catch (IOException) { refused = true; }
        RoundAssert(refused && before.SequenceEqual(File.ReadAllBytes(file))
            && !File.Exists(file + ".pending"), message);
        RoundAssert(CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path).IsAvailable,
            "A refused Career operation damaged otherwise valid custody.");
    }

    private static void RoundCareerLinkPreservesHistoricalJson()
        => WithRoundJournal((path, journal) =>
        {
            var observed = new OwnerContextStamp(RoundOwner.Owner, "apply-before-restart", 0);
            var fixture = RoundCareerFixture(journal, observed);
            var legacy = fixture.Apply with { CareerRound = null };
            var historical = new
            {
                legacy.Id, legacy.Owner, legacy.LocalOwner, legacy.Authority, legacy.Transition,
                legacy.OwnerStampDigest, legacy.Workspace, legacy.ContentRevision, legacy.SavedRevision,
                legacy.Draft, legacy.Key, legacy.CommandDigest, legacy.ReviewDigest, legacy.PlanDigest,
                legacy.ExpectedReceiptDigest
            };
            byte[] oldBytes = JsonSerializer.SerializeToUtf8Bytes(historical);
            RoundAssert(oldBytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(legacy))
                && oldBytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(legacy.WithCareerRound(null)))
                && CharacterCreationFinalizationDigest.Compute(historical) == CharacterCreationFinalizationDigest.Compute(legacy),
                "Null CareerRound changed historical Apply bytes or digest.");
            var link = JsonSerializer.SerializeToElement(fixture.Apply.CareerRound);
            var fields = link.EnumerateObject().ToArray();
            RoundAssert(fields.All(field => field.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number),
                "Career link persisted a payload or nested authority.");
            foreach (string value in new[] { fixture.Paid.Original.OpenId,
                CharacterCreationFinalizationDigest.Compute(fixture.Paid),
                CharacterCreationFinalizationDigest.Compute(observed), fixture.Settled.ResponseDigest })
                RoundAssert(fields.Any(field => field.Value.ValueKind == JsonValueKind.String && field.Value.GetString() == value),
                    "Career link omitted an exact settlement comparison digest or OpenId.");
            RoundAssert(fields.Any(field => field.Value.ValueKind == JsonValueKind.Number
                    && field.Value.TryGetInt64(out long value) && value == fixture.Settled.Version)
                && fields.Any(field => field.Value.ValueKind == JsonValueKind.Number
                    && field.Value.TryGetInt32(out int value) && value == fixture.Settled.NextRound),
                "Career link omitted settlement version or next round.");
            byte[] linkedBytes = JsonSerializer.SerializeToUtf8Bytes(fixture.Apply);
            RoundAssert(JsonSerializer.Deserialize<CompletionCustody>(linkedBytes) == fixture.Apply,
                "Linked Apply did not round-trip through real JSON contracts.");
            RoundAssert(journal.Add(legacy, 0), "SETUP historical Apply admission failed.");
            byte[] envelope = File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName));
            var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            RoundAssert(cold.IsAvailable && cold.Read().Single() == legacy && cold.ReadActiveRounds().Single() == fixture.Paid
                && envelope.SequenceEqual(File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName))),
                "Historical Apply read adopted or rewrote an optional link.");
            Console.WriteLine("PASS optional Career link JSON and unchanged historical Apply bytes/digest");
        });

    private static void RoundCareerLinkRejectsMismatchedSettlements()
        => WithRoundJournal((path, journal) =>
        {
            var fixture = RoundCareerFixture(journal);
            var row = fixture.Apply with { CareerRound = null };
            var foreign = new OwnerContextStamp(new OwnerScope("foreign-career-owner"), "foreign-process", 0);
            var aba = new OwnerContextStamp(RoundOwner.Owner, RoundOwner.AuthorityInstanceId, RoundOwner.TransitionRevision + 2);
            CompletionCustody[] mismatches =
            [
                RoundCareerApplyIdentity(fixture.Paid, foreign),
                RoundCareerApplyIdentity(fixture.Paid, aba),
                RoundCareerApplyIdentity(fixture.Paid, new(RoundOwner.Owner, "unobserved-process", 0)),
                RoundCareerApplyIdentity(fixture.Paid, new(OwnerScope.LocalSingleUser, "local-process", 0)),
                row with { Workspace = "different-runner" },
                row with { ContentRevision = row.ContentRevision + 1 },
                row with { SavedRevision = row.SavedRevision - 1 },
                row with { Draft = true }
            ];
            byte[] before = File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName));
            foreach (var mismatch in mismatches) AssertRefused(mismatch, fixture.Settled);
            var valid = fixture.Result;
            var canceled = CompletionRoundSettlement.ObserveCancellation(fixture.Paid, RoundOwner,
                valid with { Response = valid.Response! with { State = "canceled", CandidateAdvice = null,
                    CancellationRequested = true, Version = fixture.Paid.LastCommand.ExpectedVersion!.Value + 3,
                    NextRound = fixture.Paid.LastCommand.Round!.Value + 1 } });
            RoundAssert(canceled is { Canceled: true }, "SETUP canceled Career witness failed.");
            AssertRefused(row, canceled!);
            var invalid = CompletionRoundSettlement.Observe(fixture.Paid, RoundOwner,
                valid with { Response = valid.Response! with { Version = valid.Response!.Version + 1 } });
            RoundAssert(invalid is null && row.WithCareerRound(invalid) == row
                && before.SequenceEqual(File.ReadAllBytes(Path.Combine(path, CreationCompletionCustodyJournal.FileName))),
                "Invalid settlement created a Career link or changed custody.");
            Console.WriteLine("PASS Career link refuses cancellation, owner ABA, runner/revision and Draft mismatches");

            static void AssertRefused(CompletionCustody candidate, CompletionRoundSettlement settled)
            {
                CompletionCustody? result = null;
                bool refused = false;
                try { result = candidate.WithCareerRound(settled); }
                catch (ArgumentException) { refused = true; }
                catch (InvalidOperationException) { refused = true; }
                catch (IOException) { refused = true; }
                RoundAssert(refused || result == candidate && result?.CareerRound is null,
                    "Mismatched settlement minted a Career link.");
            }
        });

    private static void RoundCareerLinkRejectsMalformedLinks()
        => WithRoundJournal((path, journal) =>
        {
            var fixture = RoundCareerFixture(journal);
            var link = fixture.Apply.CareerRound!;
            CompletionCustody[] tampered =
            [
                fixture.Apply with { CareerRound = link with { OpenId = Guid.NewGuid().ToString("N") } },
                fixture.Apply with { CareerRound = link with { CustodyDigest = CharacterCreationFinalizationDigest.Compute("other-custody") } },
                fixture.Apply with { CareerRound = link with { ObservedOwnerDigest = CharacterCreationFinalizationDigest.Compute("other-owner") } },
                fixture.Apply with { CareerRound = link with { Version = link.Version + 1 } },
                fixture.Apply with { CareerRound = link with { NextRound = link.NextRound + 1 } },
                fixture.Apply with { CareerRound = link with { ResponseDigest = "invalid-response-digest" } },
                fixture.Apply with { Draft = true },
                fixture.Apply with { Workspace = "different-linked-runner" },
                fixture.Apply with { SavedRevision = fixture.Apply.SavedRevision - 1 }
            ];
            foreach (var row in tampered)
            {
                var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
                RoundCareerRefusesWithoutWrite(path, () => cold.Add(row, 0),
                    "Malformed or mismatched Career link was durably admitted.");
            }
            var final = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            RoundAssert(final.Read().Length == 0 && final.ReadActiveRounds().Single() == fixture.Paid,
                "Malformed Career admission partially changed the paid fence.");
            Console.WriteLine("PASS malformed Career link, version/round, owner digest, Draft and revision refusal");
        });

    // These are journal-boundary tests: receipt, reopen and navigation are
    // assumed confirmed by the caller. No Core Apply or provider is executed.
    private static void RoundCareerApplyRetiresAtomically(bool coldRestart)
    {
        int syncs = 0;
        WithRoundJournal((path, journal) =>
        {
            var history = RoundCareerFixture(journal);
            RoundAssert(journal.RetireRound(history.Settled, history.Settled.Owner, CompletionRoundDisposition.Discarded),
                "SETUP historical paid fence failed.");
            var historical = journal.ReadRounds().Single();
            var observed = new OwnerContextStamp(RoundOwner.Owner, "apply-process-before-death", 0);
            var fixture = RoundCareerFixture(journal, observed);
            var unrelated = fixture.Apply with { Id = Guid.NewGuid(), Workspace = "unrelated-runner", CareerRound = null };
            RoundAssert(journal.Add(unrelated, 0) && journal.Add(fixture.Apply, 0), "SETUP linked Apply admission failed.");
            var current = coldRestart
                ? CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path, _ => syncs++) : journal;
            RoundAssert(current.ReadActiveRounds().Single() == fixture.Paid,
                "Restart or Add prematurely retired a paid round.");
            var confirmed = current.Read().Single(row => row.Id == fixture.Apply.Id);
            RoundAssert(confirmed == fixture.Apply, "Restart changed the witnessed Apply link.");
            int before = syncs;
            if (coldRestart)
            {
                // Both rows survived process death. Receipt, reopen and navigation
                // have now been verified by the caller.
                current.RetireCareerAfterNavigation(confirmed);
                RoundAssert(syncs == before + 1, "Cold Career completion did not use one durable replacement.");
            }
            else
            {
                // Warm completion settles the paid round during verified reopen,
                // retaining Apply until the user actually reaches Career.
                RoundAssert(current.RetireRound(fixture.Settled, observed, CompletionRoundDisposition.AppliedCareer)
                    && current.ReadActiveRounds().Length == 0 && current.Read().Contains(confirmed),
                    "Warm reopen did not retain Apply until navigation.");
                current.Retire(confirmed);
                RoundAssert(syncs == before + 2, "Warm completion lost a durable transition.");
            }
            var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            var paid = cold.ReadRounds().Single(row => row.Original.OpenId == fixture.Paid.Original.OpenId);
            var expected = new CompletionRoundRetirement(CompletionRoundDisposition.AppliedCareer,
                fixture.Settled.Version, fixture.Settled.NextRound, fixture.Settled.ResponseDigest,
                CharacterCreationFinalizationDigest.Compute(observed));
            RoundAssert(cold.IsAvailable && cold.Read().SequenceEqual(new[] { unrelated })
                && cold.ReadActiveRounds().Length == 0 && paid.Retirement == expected
                && CharacterCreationFinalizationDigest.Compute(paid with { Retirement = null })
                    == CharacterCreationFinalizationDigest.Compute(fixture.Paid)
                && cold.ReadRounds().Single(row => row.Original.OpenId == historical.Original.OpenId) == historical,
                "Confirmed Career retirement lost its exact paid fence, witness or unrelated history.");
            var successor = RoundCustody();
            RoundAssert(!cold.BeginRound(fixture.Paid with { LastCommand = fixture.Paid.Original })
                && cold.BeginRound(successor), "Retirement replayed an old OpenId or blocked an explicit fresh successor.");
            RoundCareerRefusesWithoutWrite(path, () => cold.Add(confirmed, 0),
                "Superseded Career link was re-admitted against an active successor.");
            RoundAssert(CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path)
                .ReadActiveRounds().Single() == successor, "Old Apply adopted or retired the successor by workspace.");
            Console.WriteLine(coldRestart ? "PASS single atomic Career Apply retirement, cold restart"
                : "PASS warm Career round settlement before Apply retirement");
        }, _ => syncs++);
    }

    private static void RoundCareerLinkRequiresExactCurrentCustody()
    {
        foreach (bool competing in new[] { false, true })
            WithRoundJournal((_, source) =>
            {
                var foreign = RoundCareerFixture(source);
                WithRoundJournal((path, target) =>
                {
                    if (competing) RoundCareerFixture(target);
                    RoundCareerRefusesWithoutWrite(path, () => target.Add(foreign.Apply, 0),
                        "Missing/foreign link was adopted by matching owner and workspace.");
                });
            });
        WithRoundJournal((path, journal) =>
        {
            var fixture = RoundCareerFixture(journal);
            var advanced = journal.AdvanceRound(fixture.Paid,
                fixture.Paid.Original with { Open = null, Round = 3, ExpectedVersion = 5 });
            RoundCareerRefusesWithoutWrite(path, () => journal.Add(fixture.Apply, 0),
                "Stale Career link was admitted after a later paid dispatch.");
            RoundAssert(CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path).ReadActiveRounds().Single() == advanced,
                "Stale link refusal rewound the newer dispatch fence.");
        });
        WithRoundJournal((path, target) =>
        {
            var current = RoundCareerFixture(target);
            WithRoundJournal((_, source) =>
            {
                var other = current.Paid with { LastCommand = current.Paid.Original,
                    InputsDigest = CharacterCreationFinalizationDigest.Compute("different-inputs") };
                RoundAssert(source.BeginRound(other), "SETUP same-OpenId foreign custody failed.");
                var paid = RoundDispatch(source, other);
                var settled = CompletionRoundSettlement.Observe(paid, RoundOwner, RoundSettled(paid));
                RoundAssert(settled is not null, "SETUP same-OpenId settlement failed.");
                var linked = RoundCareerApplyIdentity(paid, RoundOwner).WithCareerRound(settled);
                RoundCareerRefusesWithoutWrite(path, () => target.Add(linked, 0),
                    "OpenId-only validation accepted a different full paid custody digest.");
            });
        });
        WithRoundJournal((path, journal) =>
        {
            var fixture = RoundCareerFixture(journal);
            RoundAssert(journal.Add(fixture.Apply, 0), "SETUP stale retirement Apply failed.");
            var advanced = journal.AdvanceRound(fixture.Paid,
                fixture.Paid.Original with { Open = null, Round = 3, ExpectedVersion = 5 });
            var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            RoundCareerRefusesWithoutWrite(path, () => { cold.RetireCareerAfterNavigation(fixture.Apply); return true; },
                "Career retirement trusted Add's earlier witness after the paid fence changed.");
            var final = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            RoundAssert(final.Read().Single() == fixture.Apply && final.ReadActiveRounds().Single() == advanced,
                "Stale Career retirement partially removed Apply or the newer paid dispatch.");
        });
        Console.WriteLine("PASS Career Add/Retire bind exact current custody, not workspace, OpenId alone or stale dispatch");
    }

    private static void RoundCareerRetirementRechecksApplyIdentity()
        => WithRoundJournal((path, journal) =>
        {
            var fixture = RoundCareerFixture(journal);
            RoundAssert(journal.Add(fixture.Apply, 0), "SETUP exact Apply admission failed.");
            CompletionCustody[] mismatches =
            [
                fixture.Apply with { Id = Guid.NewGuid() },
                fixture.Apply with { ContentRevision = fixture.Apply.ContentRevision + 1 },
                fixture.Apply with { CommandDigest = CharacterCreationFinalizationDigest.Compute("other-command") },
                fixture.Apply with { ExpectedReceiptDigest = CharacterCreationFinalizationDigest.Compute("other-receipt") },
                fixture.Apply with { CareerRound = null }
            ];
            foreach (var mismatch in mismatches)
            {
                var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
                RoundCareerRefusesWithoutWrite(path, () => { cold.RetireCareerAfterNavigation(mismatch); return true; },
                    "Retire accepted a changed Apply identity or stripped exact round link.");
            }
            var final = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            RoundAssert(final.Read().Single() == fixture.Apply && final.ReadActiveRounds().Single() == fixture.Paid,
                "Failed exact-Apply checks partially retired linked custody.");
            final.RetireCareerAfterNavigation(final.Read().Single());
            RoundAssert(final.Read().Length == 0 && final.ReadActiveRounds().Length == 0,
                "Exact Apply could not retire after refused substitutes.");
            Console.WriteLine("PASS retirement requires the exact persisted Apply row and link");
        });

    private static void RoundCareerRetirementChecksExistingDisposition()
    {
        foreach (string scenario in new[] { "career", "discarded", "draft", "response", "owner", "canceled" })
            WithRoundJournal((path, journal) =>
            {
                var fixture = RoundCareerFixture(journal);
                RoundAssert(journal.Add(fixture.Apply, 0), "SETUP historical disposition Apply failed.");
                var settled = fixture.Settled;
                var disposition = scenario is "discarded" or "canceled" ? CompletionRoundDisposition.Discarded
                    : scenario == "draft" ? CompletionRoundDisposition.AppliedDraft : CompletionRoundDisposition.AppliedCareer;
                if (scenario == "response")
                {
                    var result = fixture.Result;
                    settled = CompletionRoundSettlement.Observe(fixture.Paid, RoundOwner,
                        result with { Response = result.Response! with
                            { CandidateAdvice = new("other", "{\"candidateId\":\"other\"}") } })!;
                }
                if (scenario == "owner")
                    settled = CompletionRoundSettlement.Observe(fixture.Paid,
                        new(RoundOwner.Owner, "different-observing-process", 0), fixture.Result)!;
                if (scenario == "canceled")
                {
                    var result = fixture.Result;
                    settled = CompletionRoundSettlement.ObserveCancellation(fixture.Paid, RoundOwner,
                        result with { Response = result.Response! with { State = "canceled", CandidateAdvice = null,
                            CancellationRequested = true, Version = fixture.Paid.LastCommand.ExpectedVersion!.Value + 3,
                            NextRound = fixture.Paid.LastCommand.Round!.Value + 1 } })!;
                }
                RoundAssert(settled is not null && journal.RetireRound(settled, settled.Owner, disposition),
                    "SETUP existing disposition failed: " + scenario);
                var historical = journal.ReadRounds().Single();
                var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
                if (scenario == "career")
                {
                    cold.RetireCareerAfterNavigation(cold.Read().Single());
                    RoundAssert(cold.Read().Length == 0 && cold.ReadRounds().Single() == historical,
                        "Exactly warm-retired AppliedCareer was not idempotent on cold restart.");
                }
                else
                    RoundCareerRefusesWithoutWrite(path, () => { cold.RetireCareerAfterNavigation(fixture.Apply); return true; },
                        "Wrong historical disposition or witness partially removed Apply: " + scenario);
            });
        Console.WriteLine("PASS exact warm AppliedCareer restart and wrong disposition/response/owner/cancellation refusal");
    }

    private static void RoundCareerLegacyRowsRemainConservative()
    {
        foreach (bool draft in new[] { false, true })
            WithRoundJournal((path, journal) =>
            {
                var fixture = RoundCareerFixture(journal);
                var legacy = fixture.Apply with { CareerRound = null, Draft = draft };
                RoundAssert(journal.Add(legacy, 0), "SETUP conservative legacy Apply failed.");
                var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
                RoundAssert(cold.Read().Single().CareerRound is null, "Restart upgraded an old Apply by workspace.");
                if (draft) cold.Retire(cold.Read().Single());
                else cold.RetireCareerAfterNavigation(cold.Read().Single());
                RoundAssert(cold.Read().Length == 0 && cold.ReadRounds().Single() == fixture.Paid
                    && cold.ReadActiveRounds().Length == 1 && !cold.BeginRound(RoundCustody()),
                    "Legacy or Draft completion guessed a paid settlement or admitted automatic replay.");
            });
        Console.WriteLine("PASS old Career and Draft rows remain conservative without an exact link");
    }

    private static void RoundCareerLinkHonorsCapacity()
        => WithRoundJournal((path, journal) =>
        {
            for (int i = 1; i < RunnerSessionCoordinator.PendingCreationCompletionCapacity; i++)
            {
                var historical = RoundCareerFixture(journal);
                RoundAssert(journal.RetireRound(historical.Settled, historical.Settled.Owner,
                    CompletionRoundDisposition.Discarded), "SETUP Career capacity history failed.");
            }
            var fixture = RoundCareerFixture(journal);
            var history = journal.ReadRounds();
            RoundCareerRefusesWithoutWrite(path, () => journal.Add(fixture.Apply, 0),
                "Career link bypassed capacity or evicted a historical paid fence.");
            var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            RoundAssert(cold.Read().Length == 0 && cold.ReadRounds().SequenceEqual(history)
                && cold.ReadActiveRounds().Single() == fixture.Paid,
                "Saturated Career admission changed retained history.");
            Console.WriteLine("PASS linked Career admission preserves capacity and all paid history");
        });

    private static void RoundCareerRetirementPreservesAtomicityOnFailure()
    {
        bool fail = false;
        WithRoundJournal((path, journal) =>
        {
            var fixture = RoundCareerFixture(journal);
            RoundAssert(journal.Add(fixture.Apply, 0), "SETUP failing Career retirement failed.");
            fail = true;
            bool threw = false;
            try { journal.RetireCareerAfterNavigation(fixture.Apply); }
            catch (IOException) { threw = true; }
            RoundAssert(threw && !journal.IsAvailable, "Failed Career directory sync was acknowledged.");
            var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            RoundAssert(cold.IsAvailable && cold.Read().Length == 0
                && cold.ReadRounds().Single().Retirement?.Disposition == CompletionRoundDisposition.AppliedCareer
                && cold.ReadActiveRounds().Length == 0,
                "Post-rename failure exposed only half of Career retirement.");
            RoundAssert(!cold.BeginRound(fixture.Paid with { LastCommand = fixture.Paid.Original }),
                "Uncertain acknowledgement erased the paid dispatch fence.");
            Console.WriteLine("PASS Career post-rename sync failure is atomic and latches unavailable");
        }, _ => { if (fail) throw new IOException("Synthetic Career retirement sync failure."); });
    }

    private static void RoundCareerLinkRejectsTamperedDisk()
        => WithRoundJournal((path, journal) =>
        {
            var fixture = RoundCareerFixture(journal);
            RoundAssert(journal.Add(fixture.Apply, 0), "SETUP tampered Career link failed.");
            string file = Path.Combine(path, CreationCompletionCustodyJournal.FileName);
            string valid = File.ReadAllText(file);
            string tampered = valid.Replace(fixture.Settled.ResponseDigest,
                CharacterCreationFinalizationDigest.Compute("tampered-career-response"), StringComparison.Ordinal);
            RoundAssert(tampered != valid, "SETUP serialized link did not contain its settlement digest.");
            File.WriteAllText(file, tampered);
            var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            RoundAssert(!cold.IsAvailable && File.ReadAllText(file) == tampered,
                "Tampered Career link was accepted, repaired or discarded on restart.");
            Console.WriteLine("PASS tampered persisted Career settlement fails closed without rewriting evidence");
        });

    private static void RoundAssert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
