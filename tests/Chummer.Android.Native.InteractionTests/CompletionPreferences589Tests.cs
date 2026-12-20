using System.Reflection;
using System.Text.Json;
using Chummer.Android.Platform;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;
using Chummer.Run.Contracts.Completion;

internal static partial class AfterRunAuthorityHarness
{
    // Called by the existing HTTP interaction runner. All HTTP is synthetic;
    // signatures, request validation, shared review binding and serialization are real.
    private static async Task CompletionPreferences589Async()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "preferences589");
        var owner = fixture.Owner.Capture();
        var original = CompletionOpen(fixture);
        var plain = original.Open!.Intent;
        CompletionRoundIntent[] preferences =
        [
            plain with { NativeLanguageSourceId = "Language-589" },
            plain with { PreferredTradition = new(CharacterCreationMagicResonanceKinds.Tradition, "Tradition-589") },
            plain with { PreferredStream = new(CharacterCreationMagicResonanceKinds.Stream, "Stream-589") },
            plain with { StartingLifestyleId = Guid.Parse("58900000-0000-0000-0000-000000000001") }
        ];
        foreach (var preference in preferences)
        {
            var request = original with { Open = original.Open with { Intent = preference } };
            string originalBytes = JsonSerializer.Serialize(request, RoundTestJson);
            fixture.CompletionResponse = (path, body) =>
            {
                var received = body.Deserialize<CompletionRoundRequest>(RoundTestJson)!;
                if (path.EndsWith("/open", StringComparison.Ordinal))
                    Require(received == request, "An explicit preference changed on the signed Android wire.");
                else
                {
                    Require(path == CompletionOperationPath(request)
                        && received == (request with { Open = null, Round = null, ExpectedVersion = null }),
                        "Status changed the original uncertain operation identity.");
                    return CompletedOperationReply(request, CompletionObservation(request));
                }
                return CompletionReply(CompletionObservation(request));
            };
            Require((await fixture.Account.OpenCompletionRoundAsync(owner, request, true)).Outcome
                == AndroidCompletionRoundOutcome.Response, "Explicit typed preference was rejected before HTTP.");
            Require((await fixture.Account.ReadCompletionRoundStatusAsync(owner, request)).Outcome
                == AndroidCompletionRoundOutcome.Response, "Preference-bearing status reconciliation failed.");
            Require(originalBytes == JsonSerializer.Serialize(request, RoundTestJson),
                "Reconciliation rewrote the retained request.");
            PreferenceAdviceEquality589(request, owner);
        }
        int sent = fixture.CompletionRequests;
        CompletionRoundIntent[] malformed =
        [
            plain with { NativeLanguageSourceId = "" },
            plain with { NativeLanguageSourceId = " " },
            plain with { NativeLanguageSourceId = "a\nb" },
            plain with { NativeLanguageSourceId = new string('x', 257) },
            plain with { PreferredTradition = new(CharacterCreationMagicResonanceKinds.Stream, "a") },
            plain with { PreferredTradition = new(CharacterCreationMagicResonanceKinds.Tradition, null!) },
            plain with { PreferredTradition = new(CharacterCreationMagicResonanceKinds.Tradition, new string('x', 257)) },
            plain with { PreferredStream = new(CharacterCreationMagicResonanceKinds.Tradition, "a") },
            plain with { PreferredStream = new(CharacterCreationMagicResonanceKinds.Stream, "a\rb") },
            plain with { PreferredStream = new(CharacterCreationMagicResonanceKinds.Stream, new string('x', 257)) },
            plain with { StartingLifestyleId = Guid.Empty }
        ];
        foreach (var preference in malformed)
        {
            var request = original with { Open = original.Open with { Intent = preference } };
            Require((await fixture.Account.OpenCompletionRoundAsync(owner, request, true)).Outcome
                == AndroidCompletionRoundOutcome.InvalidRequest, "Malformed preference reached HTTP.");
        }
        Require(fixture.CompletionRequests == sent, "Malformed preferences dispatched HTTP.");
        Require(sent == preferences.Length * 2, "Preference reconciliation retried or dispatched a paid round.");
    }

    private static void PreferenceAdviceEquality589(CompletionRoundRequest request,
        Chummer.Application.Owners.OwnerContextStamp owner)
    {
        var wire = request.Open!.Intent;
        var intent = new CompletionAssistantIntent(owner, "scope-unit-test", wire.ArchetypeId, new([], []),
            new(Karma: wire.KarmaReserve, Nuyen: wire.NuyenReserve))
        {
            Concept = wire.Concept, SecondaryRole = wire.SecondaryRole, PlayStyle = wire.PlayStyle,
            MaximumAdditionalPurchaseSpend = wire.MaximumAdditionalPurchaseSpend,
            MaximumAdditionalPowerPointKarmaSpend = wire.MaximumAdditionalPowerPointKarmaSpend,
            NativeLanguageSourceId = wire.NativeLanguageSourceId, PreferredTradition = wire.PreferredTradition,
            PreferredStream = wire.PreferredStream, StartingLifestyleId = wire.StartingLifestyleId
        };
        // Isolate ValidOpen's comparison gate; this intentionally incomplete DTO
        // never enters Core or creates a review/Apply authority.
        var baseline = new CharacterCreationCompletionPlanRequest("scope-unit-test", null!, null!, null!, [], [], 0, [])
        { PolicyRequirement = CharacterCreationPolicyRequirement.Complete };
        var gate = typeof(CompletionOodaAdviceReview).GetMethod("ValidOpen", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Shared advice binding gate was not found.");
        bool Matches(CompletionRoundIntent proposed) => (bool)gate.Invoke(null,
            [request with { Open = request.Open with { Intent = proposed } }, intent, baseline])!;
        Require(Matches(wire), "Shared advice binding rejected an equal explicit preference.");
        var omitted = wire with
        { NativeLanguageSourceId = null, PreferredTradition = null, PreferredStream = null, StartingLifestyleId = null };
        Require(!Matches(omitted), "Shared advice binding accepted a silently omitted preference.");
        var changed = wire.NativeLanguageSourceId is not null ? wire with { NativeLanguageSourceId = "different" }
            : wire.PreferredTradition is not null ? wire with { PreferredTradition = wire.PreferredTradition with { SourceId = "different" } }
            : wire.PreferredStream is not null ? wire with { PreferredStream = wire.PreferredStream with { SourceId = "different" } }
            : wire with { StartingLifestyleId = Guid.Parse("58900000-0000-0000-0000-000000000002") };
        Require(!Matches(changed), "Shared advice binding accepted a changed explicit preference.");
        var roundtrip = JsonSerializer.Deserialize<CompletionRoundIntent>(JsonSerializer.Serialize(wire, RoundTestJson),
            RoundTestJson)!;
        Require(Matches(roundtrip), "Shared advice binding used reference equality for a typed preference.");
    }
}
