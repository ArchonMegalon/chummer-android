using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;

internal static partial class AfterRunAuthorityHarness
{
    // Synthetic authenticated-settlement inputs exercise the real private
    // journal. Core receipt/reopen/navigation are covered by the cold runtime cases.
    public static void RunCompletionDraftCustodyCases()
    {
        foreach (bool warmRetired in new[] { false, true })
            DraftCustodyLinkedRestart(warmRetired);
        DraftCustodyRejectsAmbiguousLinks();
        DraftCustodyRetirementRechecksOriginal();
        DraftCustodyRetirementSyncFailure();
    }

    private static void DraftCustodyLinkedRestart(bool warmRetired)
    {
        int syncs = 0;
        WithRoundJournal((path, journal) =>
        {
            var fixture = RoundCareerFixture(journal);
            var legacy = fixture.Apply with { Draft = true, CareerRound = null };
            var apply = legacy.WithDraftRound(fixture.Settled);
            RoundAssert(apply.DraftRound is not null && apply.CareerRound is null
                && JsonSerializer.SerializeToUtf8Bytes(legacy).SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(legacy.WithDraftRound(null)))
                && !JsonSerializer.Serialize(legacy).Contains("DraftRound", StringComparison.Ordinal),
                "Optional Draft settlement changed historical bytes or failed to capture its witness.");
            RoundAssert(journal.Add(apply, 0), "Linked draft could not retain its exact paid settlement.");
            journal.ValidateDraftDispatch(apply);
            if (warmRetired)
                RoundAssert(journal.RetireRound(fixture.Settled, fixture.Settled.Owner, CompletionRoundDisposition.AppliedDraft),
                    "SETUP warm draft retirement failed.");
            var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path, _ => syncs++);
            var retained = cold.Read().Single();
            RoundAssert(retained == apply && !cold.BeginRound(RoundCustody()),
                "Restart changed the witness or allowed new work before navigation.");
            int before = syncs;
            cold.RetireDraftAfterNavigation(retained);
            RoundAssert(syncs == before + 1, "Draft Apply and paid fence did not share one durable replacement.");
            var again = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            var retired = again.ReadRounds().Single();
            var link = apply.DraftRound!;
            RoundAssert(again.Read().Length == 0 && again.ReadActiveRounds().Length == 0
                && retired.Original == fixture.Paid.Original && retired.LastCommand == fixture.Paid.LastCommand
                && retired.Retirement == new CompletionRoundRetirement(CompletionRoundDisposition.AppliedDraft,
                    link.Version, link.NextRound, link.ResponseDigest, link.ObservedOwnerDigest)
                && !again.BeginRound(fixture.Paid with { LastCommand = fixture.Paid.Original })
                && again.BeginRound(RoundCustody()), "Draft restart lost exact settlement history or its no-replay fence.");
            Console.WriteLine("PASS linked Draft cold atomic retirement (warm-retired=" + warmRetired + ")");
        }, _ => syncs++);
    }

    private static void DraftCustodyRejectsAmbiguousLinks()
        => WithRoundJournal((path, journal) =>
        {
            var fixture = RoundCareerFixture(journal);
            var draft = fixture.Apply with { Draft = true, CareerRound = null };
            foreach (var invalid in new[]
            {
                draft with { Draft = false }, draft with { Workspace = "other-runner" },
                draft with { ContentRevision = draft.ContentRevision + 1 },
                draft with { SavedRevision = draft.SavedRevision - 1 },
                RoundCareerApplyIdentity(fixture.Paid, new(new OwnerScope("other-draft-owner"), "foreign", 0)) with { Draft = true },
                RoundCareerApplyIdentity(fixture.Paid, new(RoundOwner.Owner, RoundOwner.AuthorityInstanceId,
                    RoundOwner.TransitionRevision + 1)) with { Draft = true },
                RoundCareerApplyIdentity(fixture.Paid, new(RoundOwner.Owner, "unobserved-process", 0)) with { Draft = true }
            })
            {
                bool refused = false;
                try { invalid.WithDraftRound(fixture.Settled); }
                catch (IOException) { refused = true; }
                RoundAssert(refused, "Draft settlement link accepted a different owner, revision or workspace.");
            }
            var apply = draft.WithDraftRound(fixture.Settled);
            var link = apply.DraftRound!;
            foreach (var invalid in new[]
            {
                apply with { DraftRound = link with { OpenId = Guid.NewGuid().ToString("N") } },
                apply with { DraftRound = link with { CustodyDigest = CharacterCreationFinalizationDigest.Compute("other-dispatch") } },
                apply with { DraftRound = link with { ObservedOwnerDigest = CharacterCreationFinalizationDigest.Compute("other-owner") } },
                apply with { DraftRound = link with { Version = link.Version + 1 } },
                apply with { DraftRound = link with { NextRound = link.NextRound + 1 } },
                apply with { DraftRound = link with { ResponseDigest = "not-a-digest" } }
            })
            {
                var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
                RoundCareerRefusesWithoutWrite(path, () => cold.Add(invalid, 0), "Ambiguous Draft link was admitted.");
            }
            RoundAssert(journal.Add(draft, 0), "SETUP historical draft could not be retained.");
            var legacy = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            legacy.RetireDraftAfterNavigation(legacy.Read().Single());
            RoundAssert(legacy.Read().Length == 0 && legacy.ReadActiveRounds().Single() == fixture.Paid
                && !legacy.BeginRound(RoundCustody()), "Historical draft guessed settlement from a shared workspace.");
            Console.WriteLine("PASS Draft exact owner/dispatch/revision links and conservative legacy restart");
        });

    private static void DraftCustodyRetirementRechecksOriginal()
    {
        foreach (string scenario in new[] { "apply", "command", "discarded", "response", "owner" })
            WithRoundJournal((path, journal) =>
            {
                var fixture = RoundCareerFixture(journal);
                var apply = (fixture.Apply with { Draft = true, CareerRound = null }).WithDraftRound(fixture.Settled);
                RoundAssert(journal.Add(apply, 0), "SETUP draft Apply retention failed.");
                if (scenario == "command")
                    journal.AdvanceRound(fixture.Paid, fixture.Paid.Original with { Open = null, Round = 3, ExpectedVersion = 5 });
                if (scenario is "discarded" or "response" or "owner")
                {
                    var result = scenario == "response" ? fixture.Result with { Response = fixture.Result.Response! with
                        { Progress = "different-observation" } } : fixture.Result;
                    var owner = scenario == "owner" ? new OwnerContextStamp(RoundOwner.Owner, "other-observer", 0) : RoundOwner;
                    var settled = CompletionRoundSettlement.Observe(fixture.Paid, owner, result)!;
                    RoundAssert(journal.RetireRound(settled, owner, scenario == "discarded"
                        ? CompletionRoundDisposition.Discarded : CompletionRoundDisposition.AppliedDraft), "SETUP mismatched retirement failed.");
                }
                var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
                RoundCareerRefusesWithoutWrite(path, () =>
                {
                    cold.RetireDraftAfterNavigation(scenario == "apply" ? apply with { Key = "other-command" } : apply);
                    return true;
                }, "Cold Draft retirement ignored changed original evidence.");
                RoundAssert(CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path).Read().Single() == apply,
                    "Refused Draft retirement removed the Apply row.");
            });
        Console.WriteLine("PASS Draft restart rechecks Apply identity, dispatch and existing disposition");
    }

    private static void DraftCustodyRetirementSyncFailure()
    {
        bool fail = false;
        WithRoundJournal((path, journal) =>
        {
            var fixture = RoundCareerFixture(journal);
            var apply = (fixture.Apply with { Draft = true, CareerRound = null }).WithDraftRound(fixture.Settled);
            RoundAssert(journal.Add(apply, 0), "SETUP linked Draft retention failed.");
            fail = true;
            bool refused = false;
            try { journal.RetireDraftAfterNavigation(apply); }
            catch (IOException) { refused = true; }
            RoundAssert(refused && !journal.IsAvailable, "Failed Draft sync was acknowledged as durable.");
            var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            RoundAssert(cold.Read().Length == 0 && cold.ReadActiveRounds().Length == 0
                && cold.ReadRounds().Single().Retirement?.Disposition == CompletionRoundDisposition.AppliedDraft,
                "Post-rename failure exposed only half of linked Draft retirement.");
            Console.WriteLine("PASS Draft linked retirement remains atomic after a failed durability acknowledgement");
        }, _ => { if (fail) throw new IOException("Synthetic Draft retirement sync failure."); });
    }
}
